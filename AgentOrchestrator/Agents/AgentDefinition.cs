using Microsoft.Extensions.AI;

namespace AgentOrchestrator.Agents;

/// <summary>
/// Describes a sub-agent: who it is, what it does, and which tools it has.
/// </summary>
/// <param name="Name">Display name (e.g. "MathAgent").</param>
/// <param name="Role">Role identifier matching ToolRegistry keys.</param>
/// <param name="SystemPrompt">Instructions given to the LLM for this agent's persona.</param>
/// <param name="Tools">The AIFunctions this agent may call.</param>
public record AgentDefinition(
    string Name,
    string Role,
    string SystemPrompt,
    IReadOnlyList<AIFunction> Tools
);
