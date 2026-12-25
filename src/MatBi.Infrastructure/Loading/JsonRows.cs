using System.Text.Json;
using MatBi.Core;
using MatBi.Core.Data;

namespace MatBi.Infrastructure.Loading;

/// <summary>A list in a JSON file. An object inside a row becomes columns such as <c>address.city</c>, a list inside a row stays text.</summary>
internal sealed class JsonRows(string path, ReadSettings read) : RowSource
{
    private const int Deepest = 4;
    private (long Start, long Length)? _list;
    private List<string>? _keys;

    public override async Task<RowReader> OpenAsync(CancellationToken cancel)
    {
        try
        {
            _list ??= await FindAsync(path, read.Path, cancel);
            if (_keys is null)
            {
                var keys = new Dictionary<string, int>(StringComparer.Ordinal);
                await foreach (var row in ReadAsync(cancel))
                {
                    Flatten(row, null, 0, (key, _) =>
                    {
                        if (keys.TryAdd(key, keys.Count) && keys.Count > Limits.Columns)
                        {
                            throw new RuleException("Load.TooManyColumns", null, Limits.Columns);
                        }
                    });
                }

                _keys = [.. keys.OrderBy(x => x.Value).Select(x => x.Key)];
            }

            return new ListReader(_keys, ReadAsync(cancel).GetAsyncEnumerator(cancel));
        }
        catch (JsonException)
        {
            throw new RuleException("Load.NoJson");
        }
    }

    private async IAsyncEnumerable<JsonElement> ReadAsync([System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancel)
    {
        await using var file = File.OpenRead(path);
        file.Position = _list!.Value.Start;
        await using var part = new Part(file, _list.Value.Length);
        await foreach (var row in JsonSerializer.DeserializeAsyncEnumerable<JsonElement>(part, cancellationToken: cancel))
        {
            yield return row;
        }
    }

    private static void Flatten(JsonElement element, string? name, int depth, Action<string, object?> add)
    {
        if (element.ValueKind == JsonValueKind.Object && depth < Deepest)
        {
            foreach (var property in element.EnumerateObject())
            {
                Flatten(property.Value, name is null ? property.Name : name + "." + property.Name, depth + 1, add);
            }

            return;
        }

        if (element.ValueKind == JsonValueKind.Array && name is null)
        {
            var at = 0;
            foreach (var item in element.EnumerateArray())
            {
                Flatten(item, "#" + ++at, depth + 1, add);
            }

            return;
        }

        add(name ?? "#1", element.ValueKind switch
        {
            JsonValueKind.Null or JsonValueKind.Undefined => null,
            JsonValueKind.String => element.GetString(),
            JsonValueKind.True => true,
            JsonValueKind.False => false,
            JsonValueKind.Number => element.TryGetInt64(out var whole) ? whole : element.TryGetDecimal(out var exact) ? exact : element.GetDouble(),
            _ => element.GetRawText(),
        });
    }

    /// <summary>Where the list lies in the file. Without a way it is the document itself or the first list right inside it.</summary>
    private static async Task<(long Start, long Length)> FindAsync(string path, string? way, CancellationToken cancel)
    {
        var steps = (way ?? "").Split('.', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        await using var file = File.OpenRead(path);
        var buffer = new byte[1 << 16];
        var (state, offset, held, search) = (new JsonReaderState(), 0L, 0, new Search(steps));
        while (true)
        {
            var read = await file.ReadAsync(buffer.AsMemory(held), cancel);
            held += read;
            if (offset == 0 && held >= 3 && buffer is [0xEF, 0xBB, 0xBF, ..])
            {
                (offset, held) = (3, held - 3);
                buffer.AsSpan(3, held).CopyTo(buffer);
            }

            var used = search.Go(buffer.AsSpan(0, held), offset, read == 0, ref state);
            if (search.Length > 0)
            {
                return (search.Start, search.Length);
            }

            if (read == 0)
            {
                throw new RuleException("Load.NoList");
            }

            buffer.AsSpan(used, held - used).CopyTo(buffer);
            (offset, held) = (offset + used, held - used);
            if (held == buffer.Length)
            {
                Array.Resize(ref buffer, buffer.Length < 1 << 26 ? buffer.Length * 2 : throw new RuleException("Load.NoJson"));
            }
        }
    }

    private sealed class Search(string[] steps)
    {
        private int _matched, _depth;
        private bool _next;

        public long Start { get; private set; } = -1;

        public long Length { get; private set; }

        public int Go(ReadOnlySpan<byte> bytes, long offset, bool last, ref JsonReaderState state)
        {
            var reader = new Utf8JsonReader(bytes, last, state);
            while (Length == 0 && reader.Read())
            {
                if (Start >= 0)
                {
                    if (reader.TokenType == JsonTokenType.EndArray && reader.CurrentDepth == _depth)
                    {
                        Length = offset + reader.BytesConsumed - Start;
                    }

                    continue;
                }

                if (reader.TokenType == JsonTokenType.StartArray && (steps.Length == 0 ? reader.CurrentDepth <= 1 : _next && _matched == steps.Length))
                {
                    (Start, _depth) = (offset + reader.TokenStartIndex, reader.CurrentDepth);
                    continue;
                }

                if (_next && reader.TokenType != JsonTokenType.StartObject)
                {
                    throw new RuleException("Load.NoList");
                }

                _next = false;
                if (reader.TokenType == JsonTokenType.PropertyName && _matched < steps.Length && reader.CurrentDepth == _matched + 1 && reader.ValueTextEquals(steps[_matched]))
                {
                    (_matched, _next) = (_matched + 1, true);
                }
            }

            state = reader.CurrentState;
            return (int)reader.BytesConsumed;
        }
    }

    private sealed class ListReader : RowReader
    {
        private readonly IAsyncEnumerator<JsonElement> _rows;
        private readonly Dictionary<string, int> _places;
        private readonly object?[] _values;

        public ListReader(List<string> keys, IAsyncEnumerator<JsonElement> rows)
        {
            _rows = rows;
            _places = keys.Select((key, i) => (key, i)).ToDictionary(x => x.key, x => x.i, StringComparer.Ordinal);
            _values = new object?[keys.Count];
            Columns = [.. Names(keys.Select(x => x.StartsWith('#') ? null : x)).Select(x => new ReadColumn(x, null))];
        }

        public override async ValueTask<bool> NextAsync(CancellationToken cancel)
        {
            if (!await _rows.MoveNextAsync())
            {
                return false;
            }

            Row++;
            Array.Clear(_values);
            Flatten(_rows.Current, null, 0, (key, value) => _values[_places[key]] = value);
            return true;
        }

        public override object? Value(int column) => _values[column];

        public override ValueTask DisposeAsync() => _rows.DisposeAsync();
    }

    /// <summary>A piece of a file.</summary>
    private sealed class Part(Stream file, long length) : Stream
    {
        private long _left = length;

        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }

        public override int Read(byte[] buffer, int offset, int count)
        {
            var read = file.Read(buffer, offset, (int)Math.Min(count, _left));
            _left -= read;
            return read;
        }

        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            var read = await file.ReadAsync(buffer[..(int)Math.Min(buffer.Length, _left)], cancellationToken);
            _left -= read;
            return read;
        }

        public override void Flush()
        {
        }

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}
