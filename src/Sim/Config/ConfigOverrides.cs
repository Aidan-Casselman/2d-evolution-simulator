using System.Text.Json;
using System.Text.Json.Nodes;

namespace EvolutionSim.Sim.Config;

/// <summary>
/// Command-line overrides like <c>food.spawnRate=2</c> or <c>genes.hawkishnessInit=Binary</c>, applied to the
/// config JSON before it is deserialised, so they get the same validation as values written in the file.
/// </summary>
public static class ConfigOverrides
{
    public static SimConfig LoadWithOverrides(string path, IEnumerable<string> assignments)
    {
        var root = JsonNode.Parse(File.ReadAllText(path), documentOptions: new JsonDocumentOptions
        {
            CommentHandling = JsonCommentHandling.Skip,
            AllowTrailingCommas = true,
        }) as JsonObject ?? throw new InvalidDataException($"{path}: top level must be a JSON object.");

        foreach (string assignment in assignments)
            Apply(root, assignment);

        return SimConfig.FromJson(root.ToJsonString());
    }

    /// <summary>Applies one <c>dotted.path=value</c>. Values are parsed as JSON, falling back to a plain string.</summary>
    public static void Apply(JsonObject root, string assignment)
    {
        int eq = assignment.IndexOf('=');
        if (eq <= 0)
            throw new ArgumentException($"Override '{assignment}' must look like section.key=value.");

        string[] keys = assignment[..eq].Trim().Split('.');
        string raw = assignment[(eq + 1)..].Trim();

        var node = root;
        for (int i = 0; i < keys.Length - 1; i++)
        {
            string key = FindKey(node, keys[i]);
            if (node[key] is JsonObject child)
            {
                node = child;
            }
            else if (node[key] is null)
            {
                child = new JsonObject();
                node[key] = child;
                node = child;
            }
            else
            {
                throw new ArgumentException($"Override '{assignment}': '{keys[i]}' is not a section.");
            }
        }
        node[FindKey(node, keys[^1])] = ParseValue(raw);
    }

    private static JsonNode? ParseValue(string raw)
    {
        try
        {
            return JsonNode.Parse(raw);
        }
        catch (JsonException)
        {
            return JsonValue.Create(raw); // e.g. enum names: Binary, BruteForce
        }
    }

    /// <summary>Reuse an existing key that differs only in case, so we never end up with both.</summary>
    private static string FindKey(JsonObject node, string key)
    {
        foreach (var pair in node)
            if (string.Equals(pair.Key, key, StringComparison.OrdinalIgnoreCase))
                return pair.Key;
        return key;
    }
}
