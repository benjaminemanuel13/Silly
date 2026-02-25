using System.Text.Json;
using AgentOrchestrator.Logging;
using Microsoft.Extensions.AI;

namespace AgentOrchestrator.Tools;

/// <summary>
/// Asks the LLM whether a given set of tools is sufficient to complete a task.
/// Returns the names of any additional tool categories that must be generated.
/// </summary>
public class ToolAdequacyChecker
{
    private readonly IChatClient _chatClient;

    private static readonly JsonSerializerOptions JsonOpts = new()
    { PropertyNameCaseInsensitive = true, AllowTrailingCommas = true };

    public ToolAdequacyChecker(IChatClient chatClient)
    {
        _chatClient = chatClient;
    }

    /// <summary>
    /// Determines whether <paramref name="currentToolNames"/> are sufficient
    /// to accomplish <paramref name="taskDescription"/>.
    /// Returns a (possibly empty) list of NEW PascalCase category names that
    /// must be generated. Categories already in <paramref name="availableCategories"/>
    /// are never returned.
    /// </summary>
    public async Task<List<string>> GetMissingCategoriesAsync(
        string taskDescription,
        IEnumerable<string> currentToolNames,
        IEnumerable<string> availableCategories,
        CancellationToken ct = default)
    {
        var toolList = string.Join(", ", currentToolNames);
        var catList  = string.Join(", ", availableCategories);

        OrchestratorLogger.Debug("ToolCheck",
            $"Checking adequacy for task: {Truncate(taskDescription, 120)}");
        OrchestratorLogger.Debug("ToolCheck",
            $"Current tools: {(string.IsNullOrEmpty(toolList) ? "(none)" : toolList)}");

        var messages = new List<ChatMessage>
        {
            new(ChatRole.System,
                "You are a tool-adequacy evaluator for an AI agent system. " +
                "Given a task and the tools an agent currently has, decide whether the tools are sufficient. " +
                "If they are sufficient, respond with exactly: []\n" +
                "If they are NOT sufficient, respond with a JSON array of NEW PascalCase category names " +
                "(e.g. [\"File\", \"Crypto\"]) that represent the missing capabilities. " +
                "Rules:\n" +
                "- Only name categories that are genuinely required — do not pad.\n" +
                "- Each name becomes a C# class (PascalCase, no spaces, no 'Tools' suffix).\n" +
                "- Prefer BCL-implementable categories (System.IO, System.Net, System.Security.Cryptography…).\n" +
                "- Do NOT name categories that already exist in the 'already available' list.\n" +
                "- Raw JSON array only. No markdown, no explanation."),
            new(ChatRole.User,
                $"Task: \"{taskDescription}\"\n\n" +
                $"Agent's current tools: {(string.IsNullOrEmpty(toolList) ? "(none)" : toolList)}\n\n" +
                $"Already-available tool categories (do NOT re-list these): {(string.IsNullOrEmpty(catList) ? "(none)" : catList)}\n\n" +
                "Are the current tools sufficient? If not, return the missing category names as a JSON array."),
        };

        var response = await _chatClient.GetResponseAsync(messages, cancellationToken: ct);
        var raw = StripMarkdown(response.Text?.Trim() ?? "[]");

        OrchestratorLogger.Debug("ToolCheck", $"LLM response: {raw}");

        try
        {
            var parsed = JsonSerializer.Deserialize<List<string>>(raw, JsonOpts) ?? [];

            // Filter out any category already registered (belt-and-braces)
            var registered = new HashSet<string>(availableCategories, StringComparer.OrdinalIgnoreCase);
            var missing = parsed
                .Where(c => !string.IsNullOrWhiteSpace(c) && !registered.Contains(c))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();

            if (missing.Count == 0)
                OrchestratorLogger.Debug("ToolCheck", "Tools are sufficient — no generation needed.");
            else
                OrchestratorLogger.Info("ToolCheck",
                    $"Missing categories detected: [{string.Join(", ", missing)}]");

            return missing;
        }
        catch (JsonException ex)
        {
            OrchestratorLogger.Warn("ToolCheck",
                $"Could not parse adequacy response ({ex.Message}) — assuming tools are sufficient.");
            return [];
        }
    }

    private static string StripMarkdown(string raw)
    {
        raw = raw.TrimStart('`');
        if (raw.StartsWith("json", StringComparison.OrdinalIgnoreCase))
            raw = raw[4..].TrimStart();
        return raw.TrimEnd('`').Trim();
    }

    private static string Truncate(string s, int max)
        => s.Length <= max ? s : s[..max] + "…";
}
