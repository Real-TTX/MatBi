using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Web;

namespace MatBi.Tests.Support;

/// <summary>A MatDrive with the drive of one account, as its apps speak to it (MatDrive <c>AppApiContract.cs</c>). Hang it into <see cref="TestApp.Web"/>.</summary>
internal sealed class FakeDrive
{
    public const string Address = "https://drive.example";
    private long _next = 100;

    internal sealed class Item
    {
        public long Id { get; init; }
        public long? Parent { get; init; }
        public string Name { get; set; } = "";
        public byte[]? Bytes { get; set; }
        public int Version { get; set; } = 1;
        public bool Trashed { get; set; }
    }

    public Dictionary<long, Item> Items { get; } = [];

    public string? Password { get; set; }

    /// <summary>pending, done, refused or expired.</summary>
    public string Approval { get; set; } = "pending";

    /// <summary>What the last sign-in said about itself.</summary>
    public JsonNode? Said { get; private set; }

    /// <summary>What was asked for.</summary>
    public List<string> Asked { get; } = [];

    public bool Full { get; set; }

    public long Folder(string name, long? parent = null) => Add(name, null, parent);

    public long File(string name, string text, long? parent = null) => Add(name, Encoding.UTF8.GetBytes(text), parent);

    public void Change(long id, string text)
    {
        Items[id].Bytes = Encoding.UTF8.GetBytes(text);
        Items[id].Version++;
    }

    public Item Named(string name) => Items.Values.Single(x => x.Name == name);

    public HttpResponseMessage? Answer(HttpRequestMessage request)
    {
        if (request.RequestUri is not { Host: "drive.example" } url)
        {
            return null;
        }

        var path = url.AbsolutePath["/api/v1/drive".Length..];
        Asked.Add(request.Method + " " + path);
        var body = request.Content?.ReadAsByteArrayAsync().GetAwaiter().GetResult();
        switch (path)
        {
            case "/info":
                return Say(200, new JsonObject { ["product"] = "MatDrive", ["version"] = "1.0", ["deviceSignIn"] = true });
            case "/device/start":
                Said = JsonNode.Parse(body!);
                return Say(200, new JsonObject { ["deviceCode"] = "secret-device-code", ["userCode"] = "DRIV-1234", ["verificationUrl"] = "https://drive.example/Account/Apps/Link?code=DRIV-1234", ["interval"] = 3, ["expiresIn"] = 600 });
            case "/device/poll":
                return Approval switch
                {
                    "done" => Say(200, new JsonObject { ["status"] = "done", ["email"] = "ada@drive.example", ["name"] = "Ada Drive", ["appPassword"] = Password = "pw-" + ++_next }),
                    "refused" => Say(403, new JsonObject { ["status"] = "refused" }),
                    "expired" => Say(410, new JsonObject { ["status"] = "expired" }),
                    _ => Say(202, new JsonObject { ["status"] = "pending" }),
                };
        }

        if (Password is null || request.Headers.Authorization?.Parameter != Convert.ToBase64String(Encoding.UTF8.GetBytes("ada@drive.example:" + Password)))
        {
            return Say(401, new JsonObject { ["message"] = "Sign in." });
        }

        var query = HttpUtility.ParseQueryString(url.Query);
        long? parent = query["parentId"] is { } text ? long.Parse(text, CultureInfo.InvariantCulture) : null;
        if (path == "/items")
        {
            return parent is { } id && !Items.ContainsKey(id) ? Missing() : Say(200, new JsonObject
            {
                ["folder"] = parent is { } known ? Json(Items[known]) : null,
                ["ancestors"] = Above(parent is { } below ? Items[below].Parent : null),
                ["items"] = new JsonArray([.. Items.Values.Where(x => x.Parent == parent && !x.Trashed).OrderBy(x => x.Bytes is not null).ThenBy(x => x.Name, StringComparer.Ordinal).Select(Json)]),
                ["total"] = Items.Values.Count(x => x.Parent == parent && !x.Trashed), ["offset"] = 0, ["limit"] = 500,
            });
        }

        if (path == "/files")
        {
            if (Full)
            {
                return Say(507, new JsonObject { ["message"] = "Full." });
            }

            var name = query["name"]!;
            if (parent is { } into && !Items.ContainsKey(into))
            {
                return Missing();
            }

            for (var i = 2; Items.Values.Any(x => x.Parent == parent && x.Name == name); i++)
            {
                name = $"{Path.GetFileNameWithoutExtension(query["name"])} ({i}){Path.GetExtension(name)}";
            }

            return Say(201, Json(Items[Add(name, body, parent)]));
        }

        var parts = path.Split('/');
        return !Items.TryGetValue(long.Parse(parts[2], CultureInfo.InvariantCulture), out var item) ? Missing()
            : parts.Length == 4 ? item.Bytes is null || item.Trashed ? Missing() : new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(item.Bytes) } : Say(200, Json(item));
    }

    private long Add(string name, byte[]? bytes, long? parent)
    {
        Items[++_next] = new Item { Id = _next, Name = name, Bytes = bytes, Parent = parent };
        return _next;
    }

    private JsonObject Json(Item item) => new()
    {
        ["id"] = item.Id, ["parentId"] = item.Parent, ["kind"] = item.Bytes is null ? "Folder" : "File", ["name"] = item.Name, ["size"] = item.Bytes?.Length ?? 0, ["eTag"] = item.Bytes is null ? null : $"\"{item.Id * 1000 + item.Version}\"",
        ["createdAt"] = "2026-01-01T00:00:00+00:00", ["modifiedAt"] = "2026-01-02T00:00:00+00:00", ["location"] = "/" + string.Join('/', Way(item.Parent).Select(x => x.Name)), ["isTrashed"] = item.Trashed, ["ancestors"] = Above(item.Parent),
    };

    private JsonArray Above(long? folder) => new([.. Way(folder).Select(x => new JsonObject { ["id"] = x.Id, ["name"] = x.Name })]);

    private List<Item> Way(long? folder)
    {
        var way = new List<Item>();
        for (; folder is { } id; folder = Items[id].Parent)
        {
            way.Insert(0, Items[id]);
        }

        return way;
    }

    private static HttpResponseMessage Missing() => Say(404, new JsonObject { ["message"] = "Not found." });

    private static HttpResponseMessage Say(int status, JsonObject body) => new((HttpStatusCode)status) { Content = new StringContent(body.ToJsonString(new JsonSerializerOptions { DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull }), Encoding.UTF8, "application/json") };
}
