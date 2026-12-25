using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Web;

namespace MatBi.Tests.Support;

/// <summary>Another Mat app that offers its tables (docs/DATA-CONTRACT.md): customers and invoices, in small pages. Hang it into <see cref="TestApp.Web"/>.</summary>
internal sealed class FakeMatApp
{
    public const string Address = "http://bills.example";
    private long _moment;

    /// <summary>Every row with the moment it changed. The number of the row never changes.</summary>
    public Dictionary<string, SortedDictionary<long, (long Moment, object?[] Row)>> Tables { get; } = new() { ["customers"] = [], ["invoices"] = [] };

    public Dictionary<string, List<(long Moment, long Id)>> Gone { get; } = new() { ["customers"] = [], ["invoices"] = [] };

    public int[] Versions { get; set; } = [1];
    public string? Token { get; set; }
    public string Approval { get; set; } = "authorization_pending";
    public int PageSize { get; set; } = 3;

    /// <summary>What happens between two pages.</summary>
    public Action? Between { get; set; }

    /// <summary>Changes an answer before it goes out.</summary>
    public Action<string, JsonObject>? Bend { get; set; }

    /// <summary>What was asked for, without the address.</summary>
    public List<string> Asked { get; } = [];

    public List<string?> Tokens { get; } = [];

    /// <summary>The approvals that were given back.</summary>
    public List<string?> Left { get; } = [];

    public void Set(string table, long id, params object?[] rest) => Tables[table][id] = (++_moment, [id, .. rest]);

    public void Drop(string table, long id)
    {
        Tables[table].Remove(id);
        Gone[table].Add((++_moment, id));
    }

    public HttpResponseMessage? Answer(HttpRequestMessage request)
    {
        if (request.RequestUri is not { Host: "bills.example" } url)
        {
            return null;
        }

        var path = url.AbsolutePath["/api/provides/data.tables".Length..];
        Asked.Add(request.Method + " " + path + url.Query);
        Tokens.Add(request.Headers.Authorization?.Parameter);
        if (path == "/info")
        {
            return Say(200, new JsonObject { ["contract"] = "data.tables", ["versions"] = new JsonArray([.. Versions.Select(x => JsonValue.Create(x))]), ["app"] = new JsonObject { ["id"] = "bills", ["name"] = "Bills" } });
        }

        if (path == "/device/start")
        {
            return Say(200, new JsonObject { ["deviceCode"] = "secret-device-code", ["userCode"] = "ABCD-EFGH", ["verificationUrl"] = "https://bills.example/link?code=ABCD-EFGH", ["interval"] = 5, ["expiresIn"] = 600 });
        }

        if (path == "/device/poll")
        {
            return Approval == "ok" ? Say(200, new JsonObject { ["token"] = Token = "tok-" + ++_moment, ["accountName"] = "Ada" }) : Say(Approval == "authorization_pending" ? 428 : 400, new JsonObject { ["error"] = Approval });
        }

        if (request.Method == HttpMethod.Delete)
        {
            Left.Add(request.Headers.Authorization?.Parameter);
        }

        if (Token is null || request.Headers.Authorization?.Parameter != Token)
        {
            return Say(401, new JsonObject { ["error"] = "unauthorized" });
        }

        if (path == "/v1/access")
        {
            Token = null;
            return Say(200, []);
        }

        var answer = path == "/v1/schema" ? Schema(request.Headers.AcceptLanguage.ToString()) : Rows(path.Split('/')[3], HttpUtility.ParseQueryString(url.Query));
        Bend?.Invoke(path, answer);
        return Say(200, answer);
    }

    private static HttpResponseMessage Say(int status, JsonObject body) => new((HttpStatusCode)status) { Content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json") };

    private JsonObject Rows(string table, System.Collections.Specialized.NameValueCollection ask)
    {
        // cursor: since,until,last moment,last id
        var cursor = ask["cursor"]?.Split(',').Select(x => long.Parse(x, CultureInfo.InvariantCulture)).ToArray();
        if (cursor is not null)
        {
            Between?.Invoke();
        }

        var since = cursor?[0] ?? (ask["since"] is { } text ? long.Parse(text, CultureInfo.InvariantCulture) : -1);
        var until = cursor?[1] ?? _moment;
        var (moment, id) = (cursor?[2] ?? -1, cursor?[3] ?? -1);
        var rows = since < 0 ? Tables[table].Where(x => x.Key > id).ToList()
            : [.. Tables[table].Where(x => x.Value.Moment > since && x.Value.Moment <= until && (x.Value.Moment, x.Key).CompareTo((moment, id)) > 0).OrderBy(x => x.Value.Moment)];
        var page = rows.Take(PageSize).ToList();
        var last = page.Count == rows.Count;
        var answer = new JsonObject
        {
            ["columns"] = JsonSerializer.SerializeToNode(table == "customers" ? ["id", "name", "active"] : new[] { "id", "customerId", "date", "net", "issued" }),
            ["rows"] = JsonSerializer.SerializeToNode(page.Select(x => x.Value.Row)),
        };
        if (cursor is null)
        {
            answer["state"] = until.ToString(CultureInfo.InvariantCulture);
            answer["gone"] = JsonSerializer.SerializeToNode(since < 0 ? [] : Gone[table].Where(x => x.Moment > since && x.Moment <= until).Select(x => x.Id));
        }

        if (last)
        {
            answer["total"] = Tables[table].Count;
        }
        else
        {
            answer["next"] = FormattableString.Invariant($"{since},{until},{page[^1].Value.Moment},{page[^1].Key}");
        }

        return answer;
    }

    private static JsonObject Schema(string language)
    {
        var german = language.StartsWith("de", StringComparison.Ordinal);
        return JsonNode.Parse($$"""
            {
              "version": 1, "app": { "id": "bills", "name": "Bills", "version": "9.9" }, "account": "Ada",
              "tables": [
                { "name": "customers", "label": "{{(german ? "Kunden" : "Customers")}}", "description": "One row per customer", "key": "id", "columns": [
                  { "name": "id", "label": "Id", "type": "whole", "hidden": true }, { "name": "name", "label": "Name", "type": "text" }, { "name": "active", "label": "Active", "type": "yesno" } ] },
                { "name": "invoices", "label": "{{(german ? "Rechnungen" : "Invoices")}}", "key": "id", "columns": [
                  { "name": "id", "label": "Id", "type": "whole", "hidden": true }, { "name": "customerId", "label": "Customer id", "type": "whole", "hidden": true },
                  { "name": "date", "label": "Date", "type": "date" }, { "name": "net", "label": "Net", "type": "decimal" }, { "name": "issued", "label": "Issued", "type": "yesno" } ] }
              ],
              "relationships": [ { "from": "invoices.customerId", "to": "customers.id" } ],
              "measures": [
                { "id": "revenue", "name": "Revenue", "description": "Net of issued invoices", "kind": "sum", "table": "invoices", "column": "net", "only": { "column": "issued", "values": ["true"] }, "format": "money", "currency": "EUR" },
                { "id": "issued", "name": "Issued invoices", "kind": "count", "table": "invoices", "only": { "column": "issued", "values": ["true"] } },
                { "id": "each", "name": "Per invoice", "kind": "ratio", "of": "revenue", "to": "issued", "format": "money" }
              ],
              "dashboards": [ { "id": "revenue", "name": "Turnover", "filters": ["invoices.date", "customers.name"], "tiles": [
                { "kind": "number", "title": "This year", "measures": ["revenue"], "period": "thisYear", "periodColumn": "invoices.date", "compare": "previousYear", "trend": "invoices.date" },
                { "kind": "bar", "measures": ["revenue"], "rows": [ { "column": "invoices.date", "step": "month" } ] },
                { "kind": "bar", "measures": ["revenue"], "rows": [ { "column": "customers.name" } ], "top": 10, "lying": true },
                { "kind": "table", "measures": ["revenue", "each"], "rows": [ { "column": "customers.name" } ] } ] } ]
            }
            """)!.AsObject();
    }
}
