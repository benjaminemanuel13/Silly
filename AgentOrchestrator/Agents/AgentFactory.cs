using AgentOrchestrator.Logging;
using AgentOrchestrator.Tools;
using Microsoft.Extensions.AI;

namespace AgentOrchestrator.Agents;

/// <summary>
/// Creates sub-agent instances from AgentDefinitionStore (JSON-persisted, LLM-generated).
/// No hardcoded role descriptors — all definitions come from agents_cache/*.json.
/// When an unknown role is encountered, delegates to AgentGeneratorAgent to design one.
/// </summary>
public class AgentFactory
{
    private readonly ToolRegistry _toolRegistry;
    private readonly IChatClient _chatClient;
    private readonly AgentDefinitionStore _store;
    private readonly AgentGeneratorAgent _agentGenerator;

    public AgentFactory(
        ToolRegistry toolRegistry,
        IChatClient chatClient,
        AgentDefinitionStore store,
        AgentGeneratorAgent agentGenerator)
    {
        _toolRegistry   = toolRegistry;
        _chatClient     = chatClient;
        _store          = store;
        _agentGenerator = agentGenerator;
    }

    /// <summary>
    /// Creates a SubAgent for the given role.
    /// If the role is not in the store, triggers dynamic agent generation first.
    /// </summary>
    public async Task<SubAgent> CreateAgentAsync(
        string role,
        string taskDescription,
        CancellationToken ct = default)
    {
        if (!_store.TryGet(role, out var def))
        {
            OrchestratorLogger.Info("AgentFactory",
                $"No definition for '{role}' — requesting AgentGeneratorAgent...");
            def = await _agentGenerator.GenerateAgentAsync(role, taskDescription, _toolRegistry, ct);

            if (def is null)
            {
                OrchestratorLogger.Warn("AgentFactory",
                    $"Agent generation failed for '{role}' — falling back to GeneralAgent.");
                _store.TryGet("GeneralAgent", out def);
                def ??= new AgentStoredDef(role, role,
                    $"You are a helpful assistant for the role: {role}. Use available tools.",
                    ["Human"], DateTime.UtcNow.ToString("O"));
            }
        }
        else
        {
            OrchestratorLogger.Debug("AgentFactory",
                $"Found cached definition for '{role}': categories=[{string.Join(", ", def.ToolCategories)}]");
        }

        // Gather tools from all the agent's required categories
        var tools = def.ToolCategories
            .SelectMany(cat => _toolRegistry.GetToolsForCategory(cat))
            .DistinctBy(t => t.Name)
            .ToList();

        // Always add Human tools if not already included
        var humanTools = _toolRegistry.GetToolsForCategory("Human");
        foreach (var ht in humanTools)
            if (tools.All(t => t.Name != ht.Name))
                tools.Add(ht);

        OrchestratorLogger.Info("AgentFactory",
            $"Created '{def.Name}' with {tools.Count} tool(s): {string.Join(", ", tools.Select(t => t.Name))}");

        var definition = new AgentDefinition(
            Name: def.Name,
            Role: role,
            SystemPrompt: def.SystemPrompt,
            Tools: tools
        );

        return new SubAgent(definition, _chatClient);
    }

    // Keep a synchronous convenience overload for the orchestrator's simple fallback path
    public SubAgent CreateFallbackAgent(string role)
    {
        _store.TryGet("GeneralAgent", out var def);
        def ??= new AgentStoredDef(role, role,
            "You are a versatile assistant. Use all available tools to complete the task.",
            ["Human"], DateTime.UtcNow.ToString("O"));

        var tools = _toolRegistry.GetAllTools().ToList();
        return new SubAgent(new AgentDefinition(def.Name, role, def.SystemPrompt, tools), _chatClient);
    }

    public IEnumerable<string> KnownRoles => _store.KnownRoles;
}
