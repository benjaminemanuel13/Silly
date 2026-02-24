using System.ComponentModel;
using System.Reflection;
using Microsoft.Extensions.AI;

namespace AgentOrchestrator.Tools;

/// <summary>
/// Discovers all tool classes tagged with [AgentToolClass] via reflection,
/// wraps their public static methods as AIFunction objects using AIFunctionFactory,
/// and provides lookup by category or agent role.
///
/// Supports dynamic loading of additional assemblies at runtime
/// (used by ToolGeneratorAgent after Roslyn compilation).
/// </summary>
public class ToolRegistry
{
    // All discovered tools keyed by category name (case-insensitive)
    private readonly Dictionary<string, List<AIFunction>> _byCategory
        = new(StringComparer.OrdinalIgnoreCase);

    // Dynamic role → category mappings discovered from loaded assemblies
    // (in addition to the static built-ins below)
    private readonly Dictionary<string, string[]> _dynamicRoleToCategories
        = new(StringComparer.OrdinalIgnoreCase);

    // Built-in role → category mappings for the pre-compiled tool classes
    private static readonly Dictionary<string, string[]> BuiltInRoleToCategories
        = new(StringComparer.OrdinalIgnoreCase)
    {
        ["MathAgent"]     = ["Math"],
        ["TextAgent"]     = ["Text"],
        ["DateTimeAgent"] = ["DateTime"],
        ["WebAgent"]      = ["Web"],
        ["GeneralAgent"]  = ["Math", "Text", "DateTime", "Web"],
    };

    public ToolRegistry()
    {
        // Scan the executing assembly for all static tool classes
        ScanAssembly(Assembly.GetExecutingAssembly(), announce: true);
    }

    // ── Public API ────────────────────────────────────────────────────────────

    /// <summary>
    /// Loads an external/dynamically compiled assembly, scans it for
    /// [AgentToolClass]-decorated types, and registers any tools found.
    /// Returns the number of new AIFunctions registered.
    /// </summary>
    public int LoadAssembly(Assembly assembly)
    {
        int before = _byCategory.Values.Sum(l => l.Count);
        ScanAssembly(assembly, announce: false);
        int added = _byCategory.Values.Sum(l => l.Count) - before;

        if (added > 0)
        {
            Console.ForegroundColor = ConsoleColor.DarkGray;
            Console.WriteLine(
                $"[ToolRegistry] +{added} tool(s) loaded from '{assembly.GetName().Name}'. " +
                $"Total: {_byCategory.Values.Sum(l => l.Count)} across {_byCategory.Count} category/categories.");
            Console.ResetColor();
        }
        return added;
    }

    /// <summary>
    /// Returns true if there is at least one tool registered for the given role.
    /// </summary>
    public bool HasToolsForRole(string role)
        => GetToolsForRole(role).Count > 0;

    /// <summary>Returns all tools registered under a given category name.</summary>
    public IReadOnlyList<AIFunction> GetToolsForCategory(string category)
        => _byCategory.TryGetValue(category, out var list) ? list : [];

    /// <summary>
    /// Returns all tools relevant to the given agent role.
    /// Checks built-in mappings first, then dynamic mappings, then falls back
    /// to searching by category name derived from the role name.
    /// </summary>
    public IReadOnlyList<AIFunction> GetToolsForRole(string role)
    {
        // 1. Built-in mapping
        if (BuiltInRoleToCategories.TryGetValue(role, out var builtinCats))
            return builtinCats.SelectMany(GetToolsForCategory).ToList();

        // 2. Dynamic mapping registered from a dynamically-loaded assembly
        if (_dynamicRoleToCategories.TryGetValue(role, out var dynCats))
            return dynCats.SelectMany(GetToolsForCategory).ToList();

        // 3. Try to find a category matching the role name heuristically
        //    e.g. "FileAgent" → look for "File" category
        var heuristic = role.Replace("Agent", "", StringComparison.OrdinalIgnoreCase).Trim();
        if (_byCategory.TryGetValue(heuristic, out var heuristicList) && heuristicList.Count > 0)
            return heuristicList;

        return [];
    }

    /// <summary>Returns every registered AIFunction.</summary>
    public IReadOnlyList<AIFunction> GetAllTools()
        => _byCategory.Values.SelectMany(l => l).ToList();

    /// <summary>Returns all known role names (built-in + dynamic).</summary>
    public IEnumerable<string> KnownRoles
        => BuiltInRoleToCategories.Keys.Concat(_dynamicRoleToCategories.Keys).Distinct();

    /// <summary>Returns all registered category names.</summary>
    public IEnumerable<string> Categories => _byCategory.Keys;

    // ── Private helpers ───────────────────────────────────────────────────────

    /// <summary>
    /// Core reflection scan: finds every [AgentToolClass]-decorated type in the
    /// assembly, then wraps each [Description]-annotated public static method
    /// as an AIFunction via AIFunctionFactory.
    /// </summary>
    private void ScanAssembly(Assembly assembly, bool announce)
    {
        int newTools = 0;

        foreach (var type in assembly.GetTypes())
        {
            var classAttr = type.GetCustomAttribute<AgentToolClassAttribute>();
            if (classAttr is null) continue;

            var category = classAttr.Category;
            var tools = new List<AIFunction>();

            foreach (var method in type.GetMethods(BindingFlags.Public | BindingFlags.Static))
            {
                var descAttr = method.GetCustomAttribute<DescriptionAttribute>();
                if (descAttr is null) continue;

                var aiFunc = AIFunctionFactory.Create(method, target: null, new AIFunctionFactoryOptions
                {
                    Name        = method.Name,
                    Description = descAttr.Description,
                });

                tools.Add(aiFunc);
            }

            if (tools.Count > 0)
            {
                if (!_byCategory.TryAdd(category, tools))
                    _byCategory[category].AddRange(tools);
                else
                {
                    // Register a dynamic role mapping: "{Category}Agent" → ["{Category}"]
                    var dynRole = $"{category}Agent";
                    _dynamicRoleToCategories.TryAdd(dynRole, [category]);
                }

                newTools += tools.Count;
            }
        }

        if (announce)
        {
            Console.ForegroundColor = ConsoleColor.DarkGray;
            Console.WriteLine(
                $"[ToolRegistry] Discovered {_byCategory.Values.Sum(l => l.Count)} tool(s) " +
                $"across {_byCategory.Count} category/categories: {string.Join(", ", _byCategory.Keys)}");
            Console.ResetColor();
        }
    }
}
