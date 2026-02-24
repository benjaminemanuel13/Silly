using AgentOrchestrator.Logging;
using Microsoft.Extensions.AI;

namespace AgentOrchestrator.Agents;

/// <summary>
/// A sub-agent that wraps an IChatClient and runs a full tool-calling loop
/// until the LLM produces a final text response with no pending tool calls.
/// Injects optional domain knowledge as an extra System message.
/// </summary>
public class SubAgent
{
    private const int MaxToolRounds = 20; // safety cap

    private readonly AgentDefinition _definition;
    private readonly IChatClient _chatClient;

    public string Name => _definition.Name;
    public string Role => _definition.Role;

    public SubAgent(AgentDefinition definition, IChatClient chatClient)
    {
        _definition = definition;
        _chatClient = chatClient;
    }

    /// <summary>
    /// Executes the given task description and returns the final response text.
    /// <paramref name="domainKnowledge"/> is injected into the system context
    /// when the orchestrator has collected answers from the user upfront.
    /// </summary>
    public async Task<string> ExecuteAsync(
        string taskDescription,
        string? domainKnowledge = null,
        CancellationToken ct = default)
    {
        OrchestratorLogger.Phase($"{_definition.Name} — Execution");
        OrchestratorLogger.Info(_definition.Name, $"▶ Task: {taskDescription}");
        OrchestratorLogger.Debug(_definition.Name, $"Tools available: {string.Join(", ", _definition.Tools.Select(t => t.Name))}");

        var messages = new List<ChatMessage>
        {
            new(ChatRole.System, _definition.SystemPrompt),
        };

        // Inject domain knowledge as a second system message if provided
        if (!string.IsNullOrWhiteSpace(domainKnowledge))
        {
            messages.Add(new ChatMessage(ChatRole.System,
                $"[Domain Knowledge provided by user]\n{domainKnowledge}"));
            OrchestratorLogger.Info(_definition.Name, "Domain knowledge injected into context.");
            OrchestratorLogger.Debug(_definition.Name, $"Domain knowledge:\n{domainKnowledge}");
        }

        messages.Add(new ChatMessage(ChatRole.User, taskDescription));

        var options = new ChatOptions
        {
            Tools    = [.. _definition.Tools],
            ToolMode = ChatToolMode.Auto,
        };

        int round = 0;
        int totalToolCalls = 0;

        while (round < MaxToolRounds)
        {
            ct.ThrowIfCancellationRequested();
            round++;

            OrchestratorLogger.Debug(_definition.Name, $"LLM call #{round} (history: {messages.Count} msg(s))");

            var response = await _chatClient.GetResponseAsync(messages, options, ct);
            messages.AddMessages(response);

            // Extract tool calls from this response
            var toolCalls = response.Messages
                .SelectMany(m => m.Contents)
                .OfType<FunctionCallContent>()
                .ToList();

            if (toolCalls.Count == 0)
            {
                // No tool calls — LLM has produced its final answer
                var finalText = response.Text ?? string.Empty;
                OrchestratorLogger.Success(_definition.Name,
                    $"✔ Done after {round} LLM call(s) and {totalToolCalls} tool call(s).");
                OrchestratorLogger.Debug(_definition.Name,
                    $"Final response ({finalText.Length} chars): {Truncate(finalText, 200)}");
                return finalText;
            }

            OrchestratorLogger.Debug(_definition.Name, $"LLM requested {toolCalls.Count} tool call(s).");

            // Execute each tool call and append results
            foreach (var toolCall in toolCalls)
            {
                totalToolCalls++;
                OrchestratorLogger.Info(_definition.Name,
                    $"  🔧 [{totalToolCalls}] {toolCall.Name}({FormatArgs(toolCall.Arguments)})");

                FunctionResultContent result;
                try
                {
                    var func = _definition.Tools.FirstOrDefault(t => t.Name == toolCall.Name);
                    if (func is null)
                    {
                        var err = $"Error: Tool '{toolCall.Name}' not found.";
                        OrchestratorLogger.Warn(_definition.Name, $"  ⚠ {err}");
                        result = new FunctionResultContent(toolCall.CallId, err);
                    }
                    else
                    {
                        var args = new AIFunctionArguments(
                            toolCall.Arguments ?? new Dictionary<string, object?>());
                        var invocationResult = await func.InvokeAsync(args, ct);
                        var resultStr = invocationResult?.ToString() ?? "(null)";
                        OrchestratorLogger.Info(_definition.Name, $"  📤 Result: {Truncate(resultStr, 300)}");
                        result = new FunctionResultContent(toolCall.CallId, resultStr);
                    }
                }
                catch (Exception ex)
                {
                    var err = $"Error executing '{toolCall.Name}': {ex.Message}";
                    OrchestratorLogger.Error(_definition.Name, $"  ✘ {err}");
                    result = new FunctionResultContent(toolCall.CallId, err);
                }

                messages.Add(new ChatMessage(ChatRole.Tool, [result]));
            }
        }

        OrchestratorLogger.Warn(_definition.Name, $"Reached max tool rounds ({MaxToolRounds}). Returning partial answer.");
        var lastResponse = await _chatClient.GetResponseAsync(messages, options, ct);
        return lastResponse.Text ?? "Max tool rounds reached without a final answer.";
    }

    // ── Helpers ───────────────────────────────────────────────────────────────

    private static string FormatArgs(IDictionary<string, object?>? args)
    {
        if (args is null || args.Count == 0) return "";
        return string.Join(", ", args.Select(kv => $"{kv.Key}={kv.Value}"));
    }

    private static string Truncate(string s, int maxLen)
        => s.Length <= maxLen ? s : s[..maxLen] + "…";
}
