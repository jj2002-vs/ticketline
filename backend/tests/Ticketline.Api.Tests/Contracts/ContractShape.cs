using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Ticketline.Api.Tests.Contracts;

/// <summary>
/// Compares the structure of a live API response with a committed sample: property names, nesting and the kind of
/// each value (string, number, boolean, object, array). Values themselves don't matter, and null matches anything,
/// because a nullable field is null in some responses and set in others.
/// </summary>
public static class ContractShape
{
    /// <summary>Objects whose keys are data rather than field names (ProblemDetails' errors, keyed by request field).</summary>
    private static readonly HashSet<string> MapProperties = ["errors"];

    public static List<string> Compare(JsonNode? sample, JsonNode? live)
    {
        var shape = new Shape();
        shape.Learn(sample);
        var problems = new List<string>();
        Check("$", live, shape, problems);
        return problems.Distinct().ToList();
    }

    private static void Check(string path, JsonNode? live, Shape shape, List<string> problems)
    {
        var kind = KindOf(live);
        var expected = shape.Kinds.Where(k => k != Kind.Null).ToHashSet();
        if (kind == Kind.Null || expected.Count == 0)
        {
            return;
        }

        if (!expected.Contains(kind))
        {
            problems.Add($"{path}: the contract has {Describe(expected)}, the API returned {Describe([kind])}");
            return;
        }

        switch (live)
        {
            case JsonObject obj when shape.IsMap:
                foreach (var (_, value) in obj)
                {
                    Check($"{path}.*", value, shape.MapValues!, problems);
                }

                break;

            case JsonObject obj:
                foreach (var (name, value) in obj)
                {
                    if (shape.Properties.TryGetValue(name, out var property))
                    {
                        Check($"{path}.{name}", value, property, problems);
                    }
                    else
                    {
                        problems.Add($"{path}.{name}: the API returned it but it isn't in the contract");
                    }
                }

                foreach (var name in shape.RequiredProperties().Where(name => !obj.ContainsKey(name)))
                {
                    problems.Add($"{path}.{name}: in the contract but missing from the API's response");
                }

                break;

            case JsonArray array when shape.Items is not null:
                foreach (var item in array)
                {
                    Check($"{path}[]", item, shape.Items, problems);
                }

                break;
        }
    }

    private static Kind KindOf(JsonNode? node) => node?.GetValueKind() switch
    {
        null or JsonValueKind.Null => Kind.Null,
        JsonValueKind.String => Kind.String,
        JsonValueKind.Number => Kind.Number,
        JsonValueKind.True or JsonValueKind.False => Kind.Boolean,
        JsonValueKind.Object => Kind.Object,
        JsonValueKind.Array => Kind.Array,
        var other => throw new InvalidOperationException($"Unexpected JSON value kind {other}."),
    };

    private static string Describe(IEnumerable<Kind> kinds) =>
        string.Join(" or ", kinds.Order().Select(k => k.ToString().ToLowerInvariant()));

    private enum Kind
    {
        Null,
        String,
        Number,
        Boolean,
        Object,
        Array,
    }

    /// <summary>Everything one or more sample values say about a position in the JSON.</summary>
    private sealed class Shape
    {
        private readonly Dictionary<string, int> _seen = [];
        private int _objects;

        public HashSet<Kind> Kinds { get; } = [];

        public Dictionary<string, Shape> Properties { get; } = [];

        public Shape? Items { get; private set; }

        public bool IsMap { get; private set; }

        public Shape? MapValues { get; private set; }

        /// <summary>Properties every sample object had. Ones only some had are allowed but not required.</summary>
        public IEnumerable<string> RequiredProperties() => _seen.Where(p => p.Value == _objects).Select(p => p.Key);

        public void Learn(JsonNode? node, string? name = null)
        {
            Kinds.Add(KindOf(node));
            switch (node)
            {
                case JsonObject obj when name is not null && MapProperties.Contains(name):
                    IsMap = true;
                    MapValues ??= new Shape();
                    foreach (var (_, value) in obj)
                    {
                        MapValues.Learn(value);
                    }

                    break;

                case JsonObject obj:
                    _objects++;
                    foreach (var (key, value) in obj)
                    {
                        _seen[key] = _seen.GetValueOrDefault(key) + 1;
                        if (!Properties.TryGetValue(key, out var property))
                        {
                            Properties[key] = property = new Shape();
                        }

                        property.Learn(value, key);
                    }

                    break;

                case JsonArray array:
                    foreach (var item in array)
                    {
                        Items ??= new Shape();
                        Items.Learn(item);
                    }

                    break;
            }
        }
    }
}

/// <summary>Where the samples live and how they're written, so a rerun on the same data gives the same files.</summary>
public static partial class ContractFiles
{
    /// <summary>Set UPDATE_CONTRACTS=1 to rewrite the samples from the live API instead of checking against them.</summary>
    public static bool Updating => Environment.GetEnvironmentVariable("UPDATE_CONTRACTS") is "1" or "true";

    private static readonly JsonSerializerOptions WriteOptions = new()
    {
        WriteIndented = true,
        IndentSize = 2,
        NewLine = "\n",
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    /// <summary>The repository's contracts/ folder (the repository root has backend/ and frontend/ in it).</summary>
    public static DirectoryInfo Directory()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            if (dir.GetDirectories("backend").Length == 1 && dir.GetDirectories("frontend").Length == 1)
            {
                return new DirectoryInfo(Path.Combine(dir.FullName, "contracts"));
            }
        }

        throw new InvalidOperationException("Couldn't find the repository root (a folder with backend/ and frontend/).");
    }

    public static string Serialize(JsonNode node) => node.ToJsonString(WriteOptions) + "\n";

    /// <summary>
    /// Makes a captured response repeatable: generated IDs become fixed ones (the same person keeps the same ID
    /// across every sample), and per-request or per-database values become constants.
    /// </summary>
    public sealed partial class Normaliser(IReadOnlyDictionary<Guid, string> knownIds)
    {
        private readonly Dictionary<Guid, Guid> _ids = [];

        public JsonNode Apply(JsonNode node)
        {
            var copy = node.DeepClone();
            Walk(copy);
            return copy;
        }

        private void Walk(JsonNode? node)
        {
            switch (node)
            {
                case JsonObject obj:
                    foreach (var (name, value) in obj.ToList())
                    {
                        if (name == "traceId" && value is not null)
                        {
                            obj[name] = "00-00000000000000000000000000000000-0000000000000000-00";
                        }
                        else if (name == "version" && value?.GetValueKind() == JsonValueKind.Number)
                        {
                            obj[name] = 8741; // PostgreSQL's xmin: depends on the server's transaction counter
                        }
                        else if (value is JsonValue && value.GetValueKind() == JsonValueKind.String)
                        {
                            obj[name] = Replace(value.GetValue<string>());
                        }
                        else
                        {
                            Walk(value);
                        }
                    }

                    break;

                case JsonArray array:
                    for (var i = 0; i < array.Count; i++)
                    {
                        if (array[i] is JsonValue value && value.GetValueKind() == JsonValueKind.String)
                        {
                            array[i] = Replace(value.GetValue<string>());
                        }
                        else
                        {
                            Walk(array[i]);
                        }
                    }

                    break;
            }
        }

        private string Replace(string text) => GuidPattern().Replace(text, match => Stable(Guid.Parse(match.Value)).ToString());

        private Guid Stable(Guid id)
        {
            if (id == Ticketline.Api.Sla.SystemUser.Id)
            {
                return id; // already fixed
            }

            if (!_ids.TryGetValue(id, out var stable))
            {
                var key = knownIds.TryGetValue(id, out var name) ? name : $"id-{_ids.Count + 1}";
                _ids[id] = stable = new Guid(MD5.HashData(Encoding.UTF8.GetBytes($"ticketline-contract:{key}")));
            }

            return stable;
        }

        [GeneratedRegex("[0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12}")]
        private static partial Regex GuidPattern();
    }
}
