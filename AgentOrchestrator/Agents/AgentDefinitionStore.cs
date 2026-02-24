using System.Text.Json;
using System.Text.Json.Serialization;
using AgentOrchestrator.Logging;

namespace AgentOrchestrator.Agents;

/// <summary>
/// The on-disk representation of an agent definition.
/// Persisted as agents_cache/{role}.json
/// </summary>
public record AgentStoredDef(
    [property: JsonPropertyName("role")]           string Role,
    [property: JsonPropertyName("name")]           string Name,
    [property: JsonPropertyName("systemPrompt")]   string SystemPrompt,
    [property: JsonPropertyName("toolCategories")] List<string> ToolCategories,
    [property: JsonPropertyName("createdAt")]      string CreatedAt
);

/// <summary>
/// Loads, saves, and looks up agent definitions from the agents_cache/ directory.
/// Built-in agents (Math, Text, DateTime etc.) are seeded on first run.
/// </summary>
public class AgentDefinitionStore
{
    private readonly string _cacheDir;
    private readonly Dictionary<string, AgentStoredDef> _defs = new(StringComparer.OrdinalIgnoreCase);

    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true,
    };

    // ── Built-in seed definitions ─────────────────────────────────────────────
    private static readonly AgentStoredDef[] BuiltIns =
    [
        new("MathAgent", "MathAgent",
            "You are a precise mathematical assistant. Use the provided calculator tools to perform " +
            "arithmetic, algebra, and numerical computations accurately. Always call the appropriate " +
            "tool rather than computing mentally. Show your working.",
            ["Math", "Human"], DateTime.UtcNow.ToString("O")),

        new("TextAgent", "TextAgent",
            "You are an expert text processing assistant. Use the provided text tools to analyse, " +
            "transform, and manipulate text as requested. Always use the tools rather than processing " +
            "text yourself.",
            ["Text", "Human"], DateTime.UtcNow.ToString("O")),

        new("DateTimeAgent", "DateTimeAgent",
            "You are a calendar and time specialist. Use the provided date/time tools to answer " +
            "questions about dates, times, durations, and calendar calculations precisely.",
            ["DateTime", "Human"], DateTime.UtcNow.ToString("O")),

        new("WebAgent", "WebAgent",
            "You are a web research assistant. Use the available web tools to fetch information from " +
            "URLs and answer research questions grounded in retrieved content.",
            ["Web", "Human"], DateTime.UtcNow.ToString("O")),

        new("GeneralAgent", "GeneralAgent",
            "You are a versatile general-purpose assistant with access to math, text, date/time, " +
            "and web tools. Choose the most appropriate tool for each part of the task.",
            ["Math", "Text", "DateTime", "Web", "Human"], DateTime.UtcNow.ToString("O")),
    ];

    public AgentDefinitionStore(string cacheDirectory)
    {
        _cacheDir = cacheDirectory;
        Directory.CreateDirectory(_cacheDir);
        SeedBuiltIns();
        LoadAll();
    }

    // ── Public API ────────────────────────────────────────────────────────────

    public bool TryGet(string role, out AgentStoredDef def)
        => _defs.TryGetValue(role, out def!);

    public IEnumerable<AgentStoredDef> GetAll() => _defs.Values;

    public async Task SaveAsync(AgentStoredDef def, CancellationToken ct = default)
    {
        _defs[def.Role] = def;
        var path = Path.Combine(_cacheDir, $"{def.Role}.json");
        var json = JsonSerializer.Serialize(def, JsonOpts);
        await File.WriteAllTextAsync(path, json, ct);
        OrchestratorLogger.Info("AgentStore", $"Saved definition for '{def.Role}' → {path}");
    }

    public IEnumerable<string> KnownRoles => _defs.Keys;

    // ── Private ───────────────────────────────────────────────────────────────

    private void SeedBuiltIns()
    {
        foreach (var def in BuiltIns)
        {
            var path = Path.Combine(_cacheDir, $"{def.Role}.json");
            if (!File.Exists(path))
            {
                var json = JsonSerializer.Serialize(def, JsonOpts);
                File.WriteAllText(path, json);
                OrchestratorLogger.Debug("AgentStore", $"Seeded built-in: {def.Role}");
            }
        }
    }

    private void LoadAll()
    {
        int count = 0;
        foreach (var file in Directory.GetFiles(_cacheDir, "*.json"))
        {
            try
            {
                var json = File.ReadAllText(file);
                var def = JsonSerializer.Deserialize<AgentStoredDef>(json, JsonOpts);
                if (def is not null)
                {
                    _defs[def.Role] = def;
                    count++;
                }
            }
            catch (Exception ex)
            {
                OrchestratorLogger.Warn("AgentStore", $"Could not load {file}: {ex.Message}");
            }
        }
        OrchestratorLogger.Info("AgentStore",
            $"Loaded {count} agent definition(s): {string.Join(", ", _defs.Keys)}");
    }
}
