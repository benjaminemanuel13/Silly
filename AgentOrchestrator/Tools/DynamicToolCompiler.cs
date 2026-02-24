using System.Reflection;
using System.Runtime.InteropServices;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace AgentOrchestrator.Tools;

/// <summary>
/// Compiles raw C# source code into an assembly using Roslyn.
/// Returns the loaded Assembly on success, or reports diagnostics on failure.
/// </summary>
public class DynamicToolCompiler
{
    // References available to every dynamically compiled tool
    private readonly IReadOnlyList<MetadataReference> _baseReferences;

    public DynamicToolCompiler()
    {
        _baseReferences = BuildBaseReferences();
    }

    /// <summary>
    /// Compiles the given C# source into an assembly and (optionally) writes the DLL to disk.
    /// </summary>
    /// <param name="assemblyName">Short name for the assembly / DLL file (no extension).</param>
    /// <param name="sourceCode">Full C# source code to compile.</param>
    /// <param name="outputPath">
    ///   If non-null, the compiled DLL is written to this path.
    ///   If null, the assembly is kept purely in memory.
    /// </param>
    /// <returns>
    ///   Success=true + Assembly on success.
    ///   Success=false + list of error strings on failure.
    /// </returns>
    public async Task<CompileResult> CompileAsync(
        string assemblyName,
        string sourceCode,
        string? outputPath = null,
        CancellationToken ct = default)
    {
        await Task.Yield(); // keep caller non-blocking

        var syntaxTree = CSharpSyntaxTree.ParseText(
            sourceCode,
            new CSharpParseOptions(LanguageVersion.Latest),
            cancellationToken: ct);

        var compilation = CSharpCompilation.Create(
            assemblyName,
            syntaxTrees: [syntaxTree],
            references: _baseReferences,
            options: new CSharpCompilationOptions(
                OutputKind.DynamicallyLinkedLibrary,
                optimizationLevel: OptimizationLevel.Release,
                nullableContextOptions: NullableContextOptions.Enable,
                allowUnsafe: false));

        Assembly? assembly = null;
        List<string> errors = [];

        if (outputPath is not null)
        {
            // ── Emit to disk ──────────────────────────────────────────────────
            Directory.CreateDirectory(Path.GetDirectoryName(outputPath)!);
            var emitResult = compilation.Emit(outputPath, cancellationToken: ct);

            if (emitResult.Success)
            {
                assembly = Assembly.LoadFrom(outputPath);
            }
            else
            {
                errors = emitResult.Diagnostics
                    .Where(d => d.Severity == DiagnosticSeverity.Error)
                    .Select(d => $"[{d.Id}] {d.GetMessage()} (line {d.Location.GetLineSpan().StartLinePosition.Line + 1})")
                    .ToList();
            }
        }
        else
        {
            // ── Emit to memory stream ─────────────────────────────────────────
            using var ms = new MemoryStream();
            var emitResult = compilation.Emit(ms, cancellationToken: ct);

            if (emitResult.Success)
            {
                ms.Seek(0, SeekOrigin.Begin);
                assembly = Assembly.Load(ms.ToArray());
            }
            else
            {
                errors = emitResult.Diagnostics
                    .Where(d => d.Severity == DiagnosticSeverity.Error)
                    .Select(d => $"[{d.Id}] {d.GetMessage()} (line {d.Location.GetLineSpan().StartLinePosition.Line + 1})")
                    .ToList();
            }
        }

        return new CompileResult(assembly is not null, assembly, errors);
    }

    // ── Reference resolution ──────────────────────────────────────────────────

    private static IReadOnlyList<MetadataReference> BuildBaseReferences()
    {
        var refs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var result = new List<MetadataReference>();

        // Add the runtime directory assemblies (mscorlib, System.*, etc.)
        var runtimeDir = RuntimeEnvironment.GetRuntimeDirectory();
        foreach (var dll in Directory.GetFiles(runtimeDir, "*.dll"))
        {
            try
            {
                refs.Add(dll);
                result.Add(MetadataReference.CreateFromFile(dll));
            }
            catch { /* skip unreadable */ }
        }

        // Add currently loaded assemblies that have physical locations (covers our own types)
        foreach (var asm in AppDomain.CurrentDomain.GetAssemblies())
        {
            try
            {
                var loc = asm.Location;
                if (!string.IsNullOrEmpty(loc) && refs.Add(loc))
                    result.Add(MetadataReference.CreateFromFile(loc));
            }
            catch { /* skip dynamic assemblies */ }
        }

        return result;
    }
}

/// <summary>Result of a Roslyn compilation attempt.</summary>
public record CompileResult(
    bool Success,
    Assembly? Assembly,
    IReadOnlyList<string> Errors
);
