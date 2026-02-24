using System.Reflection;

namespace AgentOrchestrator.Tools;

/// <summary>
/// Manages the tools_cache/ directory where dynamically generated tool assemblies
/// and their source code are persisted between application runs.
///
/// Layout:
///   tools_cache/
///     FileTools.cs       ← generated C# source (human-readable)
///     FileTools.dll      ← compiled assembly
///     NetworkTools.cs
///     NetworkTools.dll
///     ...
/// </summary>
public class DynamicToolStore
{
    private readonly string _cacheDir;

    public DynamicToolStore(string cacheDirectory)
    {
        _cacheDir = cacheDirectory;
        Directory.CreateDirectory(_cacheDir);
    }

    /// <summary>Absolute path to the output DLL for a given tool class name.</summary>
    public string GetDllPath(string toolClassName)
        => Path.Combine(_cacheDir, $"{toolClassName}.dll");

    /// <summary>Absolute path to the C# source file for a given tool class name.</summary>
    public string GetSourcePath(string toolClassName)
        => Path.Combine(_cacheDir, $"{toolClassName}.cs");

    /// <summary>True if a compiled .dll exists for this tool class name.</summary>
    public bool HasCachedAssembly(string toolClassName)
        => File.Exists(GetDllPath(toolClassName));

    /// <summary>
    /// Persists the C# source alongside the already-compiled DLL.
    /// (The DLL itself is written by DynamicToolCompiler; this just writes the .cs).
    /// </summary>
    public async Task SaveSourceAsync(string toolClassName, string sourceCode, CancellationToken ct = default)
    {
        await File.WriteAllTextAsync(GetSourcePath(toolClassName), sourceCode, ct);
    }

    /// <summary>
    /// Loads all .dll files from the cache directory.
    /// Returns (assemblyName, Assembly) pairs for each successfully loaded assembly.
    /// </summary>
    public IEnumerable<(string Name, Assembly Assembly)> LoadAll()
    {
        var loaded = new List<(string Name, Assembly Assembly)>();

        foreach (var dllPath in Directory.GetFiles(_cacheDir, "*.dll"))
        {
            var name = Path.GetFileNameWithoutExtension(dllPath);
            try
            {
                var asm = Assembly.LoadFrom(dllPath);
                loaded.Add((name, asm));
            }
            catch (Exception ex)
            {
                PrintWarning($"Could not load cached assembly '{dllPath}': {ex.Message}");
            }
        }

        return loaded;
    }

    /// <summary>Returns all cached tool class names (based on .dll file names).</summary>
    public IEnumerable<string> GetCachedNames()
        => Directory.GetFiles(_cacheDir, "*.dll")
                    .Select(Path.GetFileNameWithoutExtension)
                    .Where(n => n is not null)!;

    /// <summary>Reads and returns the saved C# source for a tool class (for debugging/display).</summary>
    public async Task<string?> ReadSourceAsync(string toolClassName, CancellationToken ct = default)
    {
        var path = GetSourcePath(toolClassName);
        return File.Exists(path) ? await File.ReadAllTextAsync(path, ct) : null;
    }

    private static void PrintWarning(string msg)
    {
        Console.ForegroundColor = ConsoleColor.DarkYellow;
        Console.WriteLine($"[DynamicToolStore] ⚠ {msg}");
        Console.ResetColor();
    }
}
