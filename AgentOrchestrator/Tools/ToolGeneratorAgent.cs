using AgentOrchestrator.Logging;
using Microsoft.Extensions.AI;

namespace AgentOrchestrator.Tools;

/// <summary>
/// Generates, compiles, caches, and registers a new tool class via LLM + Roslyn.
/// Up to MaxRetries compile-fix attempts: Roslyn errors are fed back to the LLM.
/// </summary>
public class ToolGeneratorAgent
{
    private const int MaxRetries = 3;

    private readonly IChatClient _chatClient;
    private readonly DynamicToolCompiler _compiler;
    private readonly DynamicToolStore _store;
    private readonly ToolRegistry _registry;

    public ToolGeneratorAgent(
        IChatClient chatClient,
        DynamicToolCompiler compiler,
        DynamicToolStore store,
        ToolRegistry registry)
    {
        _chatClient = chatClient;
        _compiler   = compiler;
        _store      = store;
        _registry   = registry;
    }

    /// <summary>
    /// Generates, compiles, caches, and registers tools for the given agent role.
    /// Returns true on success.
    /// </summary>
    public async Task<bool> GenerateAndRegisterAsync(
        string agentRole,
        string taskDescription,
        CancellationToken ct = default)
    {
        var className = ToToolClassName(agentRole);
        var category  = ToCategory(agentRole);

        OrchestratorLogger.Info("ToolGen", $"Generating tools: role='{agentRole}', class='{className}'");

        // Load from cache if already compiled
        if (_store.HasCachedAssembly(className))
        {
            OrchestratorLogger.Info("ToolGen", $"Found cached assembly '{className}.dll' — loading.");
            try
            {
                var cached = System.Reflection.Assembly.LoadFrom(_store.GetDllPath(className));
                _registry.LoadAssembly(cached);
                return true;
            }
            catch (Exception ex)
            {
                OrchestratorLogger.Warn("ToolGen",
                    $"Failed to load cached assembly: {ex.Message}. Will regenerate.");
            }
        }

        var conversation = new List<ChatMessage>
        {
            new(ChatRole.System, BuildSystemPrompt()),
            new(ChatRole.User,   BuildUserPrompt(agentRole, className, category, taskDescription)),
        };

        for (int attempt = 1; attempt <= MaxRetries; attempt++)
        {
            OrchestratorLogger.Info("ToolGen", $"LLM source generation attempt {attempt}/{MaxRetries}...");

            var response = await _chatClient.GetResponseAsync(conversation, cancellationToken: ct);
            var source   = ExtractCSharpSource(response.Text ?? string.Empty);

            if (string.IsNullOrWhiteSpace(source))
            {
                OrchestratorLogger.Warn("ToolGen", "LLM returned no C# source — retrying.");
                conversation.Add(new ChatMessage(ChatRole.Assistant, response.Text ?? ""));
                conversation.Add(new ChatMessage(ChatRole.User,
                    "Your response contained no C# source. Provide ONLY the raw C# class, no markdown."));
                continue;
            }

            OrchestratorLogger.Debug("ToolGen", $"Source preview: {source[..Math.Min(200, source.Length)]}...");
            OrchestratorLogger.Info("ToolGen", "Compiling with Roslyn...");

            var dllPath = _store.GetDllPath(className);
            var result  = await _compiler.CompileAsync(className, source, dllPath, ct);

            if (result.Success)
            {
                await _store.SaveSourceAsync(className, source, ct);
                _registry.LoadAssembly(result.Assembly!);
                OrchestratorLogger.Success("ToolGen",
                    $"✔ Compiled and cached → tools_cache/{className}.dll ({result.Assembly!.GetTypes().Length} type(s))");
                return true;
            }

            var errorSummary = string.Join("\n", result.Errors.Take(10));
            OrchestratorLogger.Warn("ToolGen",
                $"Roslyn compile failed ({result.Errors.Count} error(s)):\n{errorSummary}");

            conversation.Add(new ChatMessage(ChatRole.Assistant, source));
            conversation.Add(new ChatMessage(ChatRole.User,
                $"Fix ALL compile errors below and return the corrected COMPLETE C# class (no markdown):\n\n{errorSummary}"));
        }

        OrchestratorLogger.Error("ToolGen",
            $"✘ Failed to generate compilable tools for '{agentRole}' after {MaxRetries} attempts.");
        return false;
    }

    // ── Prompt builders ───────────────────────────────────────────────────────

    private static string BuildSystemPrompt() =>
        "You are an expert C# developer. Respond with ONLY the complete, compilable C# source code. " +
        "No markdown fences, no explanation, no imports beyond standard 'using' directives. " +
        ".NET 10, BCL only (no NuGet packages, no unsafe code). " +
        "Every public static method MUST have [System.ComponentModel.Description(\"...\")]. " +
        "Handle errors gracefully — return error strings, never throw.";

    private static string BuildUserPrompt(
        string agentRole, string className, string category, string taskDescription) =>
        $"Create a C# static tool class for an AI agent with role: '{agentRole}'.\n" +
        $"Task: \"{taskDescription}\"\n\n" +
        $"Requirements:\n" +
        $"1. Class name: '{className}', namespace: 'AgentOrchestrator.Tools'\n" +
        $"2. Decorate class: [AgentOrchestrator.Tools.AgentToolClass(\"{category}\")]\n" +
        $"3. Each public static method: [System.ComponentModel.Description(\"...\")]\n" +
        $"4. Only System.* namespaces (no external packages)\n" +
        $"5. Return types: string, int, double, bool, or DateTime only\n" +
        $"6. Catch all exceptions; return error strings instead of throwing\n" +
        $"7. At least 4 useful methods\n\n" +
        $"Respond with ONLY the raw C# source code.";

    // ── Helpers ───────────────────────────────────────────────────────────────

    private static string ExtractCSharpSource(string raw)
    {
        raw = raw.Trim();
        var start = raw.IndexOf("```", StringComparison.Ordinal);
        if (start >= 0)
        {
            var after = start + 3;
            var nl = raw.IndexOf('\n', after);
            if (nl >= 0) after = nl + 1;
            var end = raw.IndexOf("```", after, StringComparison.Ordinal);
            if (end > after) return raw[after..end].Trim();
        }
        return raw;
    }

    private static string ToToolClassName(string role)
    {
        var name = role.Replace("Agent", "", StringComparison.OrdinalIgnoreCase).Trim();
        if (string.IsNullOrEmpty(name)) name = role;
        return char.ToUpper(name[0]) + name[1..] + "Tools";
    }

    private static string ToCategory(string role)
        => role.Replace("Agent", "", StringComparison.OrdinalIgnoreCase).Trim();
}
