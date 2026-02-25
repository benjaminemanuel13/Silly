using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using AgentOrchestrator.Logging;
using AgentOrchestrator.Tools;
using Microsoft.Extensions.AI;

namespace AgentOrchestrator.Agents;

/// <summary>
/// Main orchestration pipeline:
/// 1. Plan  — LLM decides which agents are needed
/// 2. Knowledge gap — LLM identifies what the user must provide; asks them
/// 3. Generate — any missing agent/tool definitions are created dynamically
/// 4. Execute — each sub-agent runs its task with domain knowledge injected
/// 5. Synthesise — all results combined into a final answer
/// </summary>
public class OrchestratorAgent
{
    private readonly IChatClient _chatClient;
    private readonly AgentFactory _agentFactory;
    private readonly ToolRegistry _toolRegistry;

    public OrchestratorAgent(
        IChatClient chatClient,
        AgentFactory agentFactory,
        ToolRegistry toolRegistry)
    {
        _chatClient   = chatClient;
        _agentFactory = agentFactory;
        _toolRegistry = toolRegistry;
    }

    public async Task<string> ProcessAsync(string userRequest, CancellationToken ct = default)
    {
        OrchestratorLogger.Phase("Orchestration Start");
        OrchestratorLogger.Info("Orchestrator", $"User request: {userRequest}");

        // ── 1. Planning ────────────────────────────────────────────────────
        OrchestratorLogger.Phase("Planning");
        var plan = await PlanAsync(userRequest, ct);

        if (plan.Count == 0)
        {
            // The planner couldn't pick a known agent — derive a specific new
            // role and let AgentFactory+AgentGeneratorAgent build it on demand.
            OrchestratorLogger.Info("Orchestrator",
                "Planner returned empty plan — deriving a bespoke agent role...");
            var newRole = await DeriveRoleAsync(userRequest, ct);
            OrchestratorLogger.Info("Orchestrator",
                $"Derived role: '{newRole}' — will be generated if not already known.");
            plan = [new AgentPlanStep(newRole, userRequest)];
        }

        OrchestratorLogger.Info("Orchestrator", $"Plan: {plan.Count} step(s):");
        foreach (var (step, i) in plan.Select((s, i) => (s, i + 1)))
            OrchestratorLogger.Step("Orchestrator",
                $"  Step {i}: [{step.AgentRole}] {step.Task}");

        // ── 2. Domain Knowledge Gap Detection ─────────────────────────────
        OrchestratorLogger.Phase("Domain Knowledge Check");
        var domainKnowledge = await CollectDomainKnowledgeAsync(userRequest, plan, ct);

        if (!string.IsNullOrWhiteSpace(domainKnowledge))
        {
            OrchestratorLogger.Info("Orchestrator",
                $"Domain knowledge collected ({domainKnowledge.Length} chars) — will inject into all agents.");
        }
        else
        {
            OrchestratorLogger.Info("Orchestrator", "No domain knowledge required.");
        }

        // ── 3. Agent/Tool Generation ───────────────────────────────────────
        OrchestratorLogger.Phase("Agent & Tool Provisioning");
        var agents = new List<(AgentPlanStep Step, SubAgent Agent)>();

        foreach (var step in plan)
        {
            ct.ThrowIfCancellationRequested();
            OrchestratorLogger.Info("Orchestrator",
                $"Provisioning agent for role '{step.AgentRole}'...");
            var agent = await _agentFactory.CreateAgentAsync(step.AgentRole, step.Task, ct);
            agents.Add((step, agent));
        }

        // ── 4. Execution ───────────────────────────────────────────────────
        OrchestratorLogger.Phase("Sub-Agent Execution");
        var results = new List<SubAgentResult>();

        foreach (var (step, agent) in agents)
        {
            ct.ThrowIfCancellationRequested();
            OrchestratorLogger.Info("Orchestrator",
                $"Running '{agent.Name}' for task: {step.Task}");
            var result = await agent.ExecuteAsync(step.Task, domainKnowledge, ct);
            results.Add(new SubAgentResult(agent.Name, step.Task, result));
        }

        // ── 5. Synthesis ───────────────────────────────────────────────────
        OrchestratorLogger.Phase("Synthesis");
        OrchestratorLogger.Info("Orchestrator",
            $"Synthesising {results.Count} result(s) into final answer...");
        return await SynthesiseAsync(userRequest, results, ct);
    }

    // ── Private pipeline steps ────────────────────────────────────────────────

    private async Task<List<AgentPlanStep>> PlanAsync(string userRequest, CancellationToken ct)
    {
        var knownRoles = string.Join(", ", _agentFactory.KnownRoles);
        OrchestratorLogger.Debug("Orchestrator", $"Known roles: {knownRoles}");

        var messages = new List<ChatMessage>
        {
            new(ChatRole.System,
                $"You are an orchestration planner. Decide which specialised sub-agents are needed.\n\n" +
                $"Known agents: {knownRoles}\n\n" +
                "You may invent NEW role names (e.g. 'FileAgent', 'CryptoAgent') — they will be created " +
                "automatically. Prefer new specific roles over the generic GeneralAgent when the task has " +
                "a clear domain (crypto, file system, email, etc.).\n\n" +
                "IMPORTANT: You MUST always include at least one agent for any genuine user request. " +
                "Only return [] for completely empty input or for meta-questions about the orchestrator itself.\n\n" +
                "Respond with ONLY a valid JSON array where each element has:\n" +
                "  { \"agentRole\": \"<role>\", \"task\": \"<specific task>\" }\n\n" +
                "No markdown, raw JSON only."),
            new(ChatRole.User, userRequest),
        };

        var response = await _chatClient.GetResponseAsync(messages, cancellationToken: ct);
        var json = StripMarkdown(response.Text?.Trim() ?? "[]");

        OrchestratorLogger.Debug("Orchestrator", $"Plan JSON: {json}");

        try
        {
            return JsonSerializer.Deserialize<List<AgentPlanStep>>(json, PlanJsonOpts) ?? [];
        }
        catch (JsonException ex)
        {
            OrchestratorLogger.Warn("Orchestrator",
                $"Could not parse planning JSON ({ex.Message}). Falling back to GeneralAgent.");
            return [new AgentPlanStep("GeneralAgent", userRequest)];
        }
    }

    /// <summary>
    /// Asks the LLM whether any domain knowledge must come from the user.
    /// If yes, collects answers interactively and returns them as a block of text.
    /// </summary>
    private async Task<string?> CollectDomainKnowledgeAsync(
        string userRequest,
        List<AgentPlanStep> plan,
        CancellationToken ct)
    {
        var planSummary = string.Join("\n", plan.Select(s => $"  - [{s.AgentRole}]: {s.Task}"));

        var messages = new List<ChatMessage>
        {
            new(ChatRole.System,
                "You are evaluating whether a multi-agent plan requires domain-specific knowledge " +
                "from the human user that no tool can provide. Examples: file paths, company names, " +
                "API keys, passwords, proprietary business rules, specific configuration values.\n\n" +
                "Respond with a JSON array of question strings — one question per piece of needed info. " +
                "Return [] if no information is needed. Raw JSON only, no markdown."),
            new(ChatRole.User,
                $"User request: \"{userRequest}\"\n\nPlan:\n{planSummary}\n\n" +
                "What (if anything) must the user provide?"),
        };

        var response = await _chatClient.GetResponseAsync(messages, cancellationToken: ct);
        var json = StripMarkdown(response.Text?.Trim() ?? "[]");

        OrchestratorLogger.Debug("Orchestrator", $"Domain gap questions JSON: {json}");

        List<string> questions;
        try
        {
            questions = JsonSerializer.Deserialize<List<string>>(json) ?? [];
        }
        catch
        {
            questions = [];
        }

        if (questions.Count == 0) return null;

        OrchestratorLogger.Info("Orchestrator",
            $"{questions.Count} domain knowledge question(s) to collect from the user.");

        var sb = new StringBuilder();
        foreach (var question in questions)
        {
            var answer = OrchestratorLogger.AskUser("Orchestrator", question);
            if (!string.IsNullOrWhiteSpace(answer))
            {
                sb.AppendLine($"{question}");
                sb.AppendLine($"Answer: {answer}");
                sb.AppendLine();
            }
        }

        return sb.Length > 0 ? sb.ToString() : null;
    }

    private async Task<string> AnswerDirectlyAsync(string userRequest, CancellationToken ct)
    {
        OrchestratorLogger.Debug("Orchestrator", "Using direct LLM answer (no sub-agents).");
        var messages = new List<ChatMessage>
        {
            new(ChatRole.System, "You are a helpful assistant. Answer clearly and concisely."),
            new(ChatRole.User, userRequest),
        };
        var response = await _chatClient.GetResponseAsync(messages, cancellationToken: ct);
        return response.Text ?? string.Empty;
    }

    /// <summary>
    /// When the planner returns an empty plan, ask the LLM to name a suitable
    /// new PascalCase agent role for this request. The returned role will be
    /// unknown to the factory, which will trigger AgentGeneratorAgent to build
    /// a bespoke agent.
    /// </summary>
    private async Task<string> DeriveRoleAsync(string userRequest, CancellationToken ct)
    {
        var messages = new List<ChatMessage>
        {
            new(ChatRole.System,
                "You name AI agent roles. Given a user request, return a single PascalCase role name " +
                "ending in 'Agent' that describes the specialist needed (e.g. 'CryptoAgent', 'FileAgent', " +
                "'EmailAgent', 'WeatherAgent'). " +
                "Return ONLY the role name — no explanation, no punctuation."),
            new(ChatRole.User, userRequest),
        };

        var response = await _chatClient.GetResponseAsync(messages, cancellationToken: ct);
        var role = response.Text?.Trim().Trim('"', '\'', '`') ?? string.Empty;

        // Ensure it ends in Agent and has no spaces
        if (string.IsNullOrWhiteSpace(role) || role.Contains(' '))
            role = "SpecialistAgent";
        if (!role.EndsWith("Agent", StringComparison.OrdinalIgnoreCase))
            role += "Agent";

        // Capitalise first letter
        return char.ToUpper(role[0]) + role[1..];
    }

    private async Task<string> SynthesiseAsync(
        string originalRequest,
        List<SubAgentResult> results,
        CancellationToken ct)
    {
        var sb = new StringBuilder();
        sb.AppendLine("Results from sub-agents:");
        sb.AppendLine();
        foreach (var r in results)
        {
            sb.AppendLine($"## {r.AgentName} — Task: \"{r.Task}\"");
            sb.AppendLine(r.Result);
            sb.AppendLine();
        }
        sb.AppendLine("---");
        sb.AppendLine($"Original user request: \"{originalRequest}\"");
        sb.AppendLine("Synthesise all results into a single clear, well-structured final answer.");

        var messages = new List<ChatMessage>
        {
            new(ChatRole.System,
                "You are a senior assistant synthesising multiple sub-agent outputs into a single " +
                "clear, accurate final response. Do not mention internal agent architecture unless asked."),
            new(ChatRole.User, sb.ToString()),
        };

        var response = await _chatClient.GetResponseAsync(messages, cancellationToken: ct);
        OrchestratorLogger.Info("Orchestrator", "Synthesis complete.");
        return response.Text ?? string.Empty;
    }

    private static string StripMarkdown(string raw)
    {
        raw = raw.TrimStart('`');
        if (raw.StartsWith("json", StringComparison.OrdinalIgnoreCase))
            raw = raw[4..].TrimStart();
        return raw.TrimEnd('`').Trim();
    }

    // ── DTOs ──────────────────────────────────────────────────────────────────

    private record SubAgentResult(string AgentName, string Task, string Result);

    private static readonly JsonSerializerOptions PlanJsonOpts = new()
    {
        PropertyNameCaseInsensitive = true,
        AllowTrailingCommas = true,
    };
}

public record AgentPlanStep(
    [property: JsonPropertyName("agentRole")] string AgentRole,
    [property: JsonPropertyName("task")]      string Task
);
