using System.Text.Json;
using System.Text.Json.Serialization;
using AgentOrchestrator.Logging;
using AgentOrchestrator.Tools;
using Microsoft.Extensions.AI;

namespace AgentOrchestrator.Agents;

/// <summary>
/// When the orchestrator needs an agent whose role is not yet known,
/// this class asks the LLM to design one: name, system prompt, and required tool categories.
/// It then triggers DynamicToolGeneration for any missing categories and
/// persists the new agent definition to AgentDefinitionStore.
/// </summary>
public class AgentGeneratorAgent
{
    private const int MaxRetries = 3;

    private readonly IChatClient _chatClient;
    private readonly AgentDefinitionStore _store;
    private readonly ToolGeneratorAgent _toolGenerator;

    private static readonly JsonSerializerOptions JsonOpts = new()
    { PropertyNameCaseInsensitive = true, AllowTrailingCommas = true };

    public AgentGeneratorAgent(
        IChatClient chatClient,
        AgentDefinitionStore store,
        ToolGeneratorAgent toolGenerator)
    {
        _chatClient    = chatClient;
        _store         = store;
        _toolGenerator = toolGenerator;
    }

    /// <summary>
    /// Generates and persists a new agent definition for the given role.
    /// Also triggers tool generation for any required categories not yet registered.
    /// Returns the stored definition, or null on failure.
    /// </summary>
    public async Task<AgentStoredDef?> GenerateAgentAsync(
        string role,
        string taskDescription,
        ToolRegistry toolRegistry,
        CancellationToken ct = default)
    {
        OrchestratorLogger.Phase($"Dynamic Agent Generation — '{role}'");
        OrchestratorLogger.Info("AgentGen", $"No definition found for '{role}'. Designing new agent...");
        OrchestratorLogger.Debug("AgentGen", $"Task context: {taskDescription}");

        // List of existing agents as context so LLM doesn't duplicate them
        var existingSummary = string.Join("\n", _store.GetAll().Select(d =>
            $"  - {d.Role}: {d.SystemPrompt[..Math.Min(80, d.SystemPrompt.Length)]}..."));

        // List of currently available tool categories
        var availableCategories = string.Join(", ", toolRegistry.Categories);

        var conversation = new List<ChatMessage>
        {
            new(ChatRole.System, BuildSystemPrompt()),
            new(ChatRole.User,   BuildUserPrompt(role, taskDescription, existingSummary, availableCategories)),
        };

        for (int attempt = 1; attempt <= MaxRetries; attempt++)
        {
            OrchestratorLogger.Info("AgentGen", $"LLM design attempt {attempt}/{MaxRetries}...");

            var response = await _chatClient.GetResponseAsync(conversation, cancellationToken: ct);
            var raw = response.Text?.Trim() ?? "";

            OrchestratorLogger.Debug("AgentGen", $"LLM raw response:\n{raw}");

            var def = TryParseDefinition(raw, role);
            if (def is null)
            {
                conversation.Add(new ChatMessage(ChatRole.Assistant, raw));
                conversation.Add(new ChatMessage(ChatRole.User,
                    "Your response was not valid JSON. Respond with ONLY the JSON object, no markdown."));
                continue;
            }

            OrchestratorLogger.Info("AgentGen",
                $"Agent design accepted: name='{def.Name}', categories=[{string.Join(", ", def.ToolCategories)}]");

            // Generate tools for any missing categories
            foreach (var cat in def.ToolCategories)
            {
                if (cat == "Human") continue; // always available
                if (!toolRegistry.HasToolsForRole($"{cat}Agent"))
                {
                    OrchestratorLogger.Info("AgentGen", $"Category '{cat}' not found — requesting tool generation...");
                    var ok = await _toolGenerator.GenerateAndRegisterAsync($"{cat}Agent", taskDescription, ct);
                    if (!ok)
                        OrchestratorLogger.Warn("AgentGen", $"Tool generation for '{cat}' failed — skipping category.");
                }
                else
                {
                    OrchestratorLogger.Debug("AgentGen", $"Category '{cat}' already available.");
                }
            }

            // Persist to disk
            await _store.SaveAsync(def, ct);
            OrchestratorLogger.Success("AgentGen", $"✔ New agent '{def.Name}' saved and ready.");
            return def;
        }

        OrchestratorLogger.Error("AgentGen", $"✘ Could not design a valid agent for '{role}' after {MaxRetries} attempts.");
        return null;
    }

    // ── Prompts ───────────────────────────────────────────────────────────────

    private static string BuildSystemPrompt() =>
        "You are an AI agent architect. When asked to design a new agent, respond with a " +
        "single JSON object — nothing else, no markdown fences, no explanations. " +
        "The JSON must match this schema exactly:\n" +
        "{\n" +
        "  \"role\": \"<RoleNameAgent>\",\n" +
        "  \"name\": \"<Display Name>\",\n" +
        "  \"systemPrompt\": \"<detailed system prompt for this agent>\",\n" +
        "  \"toolCategories\": [\"<Category1>\", \"<Category2>\"]\n" +
        "}\n\n" +
        "Rules for toolCategories:\n" +
        "- Use existing categories where possible (avoid duplicating)\n" +
        "- 'Human' is always available (lets agent ask the user questions)\n" +
        "- Only create new category names when truly needed\n" +
        "- Prefer BCL-implementable tools (System.IO, System.Net, System.Security.Cryptography etc.)\n" +
        "- Each category becomes a C# class compiled by Roslyn — keep names short, PascalCase, no spaces";

    private static string BuildUserPrompt(
        string role, string task, string existing, string availableCats) =>
        $"Design a new agent for role: '{role}'\n" +
        $"Task it must handle: \"{task}\"\n\n" +
        $"Existing agents (do NOT duplicate):\n{existing}\n\n" +
        $"Already available tool categories (reuse these!): {availableCats}\n\n" +
        $"Return only the JSON object.";

    // ── Parsing ───────────────────────────────────────────────────────────────

    private static AgentStoredDef? TryParseDefinition(string raw, string fallbackRole)
    {
        // Strip any accidental markdown fences
        raw = raw.Trim().TrimStart('`');
        if (raw.StartsWith("json", StringComparison.OrdinalIgnoreCase))
            raw = raw[4..];
        raw = raw.TrimStart().TrimEnd('`').Trim();

        try
        {
            var parsed = JsonSerializer.Deserialize<ParsedAgentDef>(raw, JsonOpts);
            if (parsed is null) return null;

            var role = string.IsNullOrWhiteSpace(parsed.Role) ? fallbackRole : parsed.Role;
            var name = string.IsNullOrWhiteSpace(parsed.Name) ? role : parsed.Name;
            var prompt = string.IsNullOrWhiteSpace(parsed.SystemPrompt)
                ? $"You are a helpful specialist agent with role: {role}. Use your tools to complete tasks."
                : parsed.SystemPrompt;
            var cats = (parsed.ToolCategories is { Count: > 0 } ? parsed.ToolCategories : ["Human"]);
            if (!cats.Contains("Human", StringComparer.OrdinalIgnoreCase))
                cats = [..cats, "Human"];

            return new AgentStoredDef(role, name, prompt, cats, DateTime.UtcNow.ToString("O"));
        }
        catch
        {
            return null;
        }
    }

    // JSON shape returned by LLM
    private record ParsedAgentDef(
        [property: JsonPropertyName("role")]           string? Role,
        [property: JsonPropertyName("name")]           string? Name,
        [property: JsonPropertyName("systemPrompt")]   string? SystemPrompt,
        [property: JsonPropertyName("toolCategories")] List<string>? ToolCategories
    );
}
