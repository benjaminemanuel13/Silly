namespace AgentOrchestrator.Tools;

/// <summary>
/// Mark a static class as a source of agent tools.
/// The ToolRegistry will discover all public static methods
/// decorated with [System.ComponentModel.DescriptionAttribute]
/// inside classes with this attribute and register them as AIFunctions.
/// </summary>
[AttributeUsage(AttributeTargets.Class, Inherited = false)]
public sealed class AgentToolClassAttribute : Attribute
{
    /// <summary>
    /// The category of tools in this class (e.g. "Math", "Text", "DateTime", "Web").
    /// Used to assign tools to sub-agents by role.
    /// </summary>
    public string Category { get; }

    public AgentToolClassAttribute(string category)
    {
        Category = category;
    }
}
