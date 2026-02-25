using AgentOrchestrator.Agents;
using AgentOrchestrator.Logging;
using AgentOrchestrator.Tools;
using Azure.AI.OpenAI;
using Microsoft.Extensions.AI;
using System.ClientModel;

// ── Banner ──────────────────────────────────────────────────────────────────
Console.ForegroundColor = ConsoleColor.Magenta;
Console.WriteLine("""

  ╔══════════════════════════════════════════════════════════════════════╗
  ║   🤖  Agent Orchestrator                                            ║
  ║       Dynamic Agents · Roslyn Tools · Human-in-the-Loop            ║
  ╚══════════════════════════════════════════════════════════════════════╝

  """);
Console.ResetColor();

// ── Logging level ───────────────────────────────────────────────────────────
// Pass --quiet to suppress DEBUG entries
OrchestratorLogger.Verbose = !args.Contains("--quiet");

// ── Azure OpenAI config from environment variables ──────────────────────────
OrchestratorLogger.Phase("Configuration");
var endpoint   = Environment.GetEnvironmentVariable("AZUREOPENAIENDPOINT")
    ?? throw new InvalidOperationException("Env var 'AZUREOPENAIENDPOINT' is not set.");
var apiKey     = Environment.GetEnvironmentVariable("AZUREOPENAIKEY")
    ?? throw new InvalidOperationException("Env var 'AZUREOPENAIKEY' is not set.");
var deployment = Environment.GetEnvironmentVariable("AZUREOPENAIDEPLOYMENT")
    ?? throw new InvalidOperationException("Env var 'AZUREOPENAIDEPLOYMENT' is not set.");

OrchestratorLogger.Info("Config", $"Endpoint: {endpoint}");
OrchestratorLogger.Info("Config", $"Deployment: {deployment}");
OrchestratorLogger.Info("Config", $"Verbose logging: {OrchestratorLogger.Verbose}");

// ── Build IChatClient ────────────────────────────────────────────────────────
var azureClient = new AzureOpenAIClient(new Uri(endpoint), new ApiKeyCredential(apiKey));
IChatClient chatClient = azureClient.GetChatClient(deployment).AsIChatClient();
OrchestratorLogger.Info("Config", "Azure OpenAI client initialised.");

// ── Cache directories ────────────────────────────────────────────────────────
var toolsCacheDir  = Path.Combine(AppContext.BaseDirectory, "tools_cache");
var agentsCacheDir = Path.Combine(AppContext.BaseDirectory, "agents_cache");
OrchestratorLogger.Info("Config", $"Tools cache : {toolsCacheDir}");
OrchestratorLogger.Info("Config", $"Agents cache: {agentsCacheDir}");

// ── Build infrastructure ─────────────────────────────────────────────────────
OrchestratorLogger.Phase("Infrastructure Startup");

// 1. ToolRegistry — scans built-in assemblies via reflection
var toolRegistry = new ToolRegistry();

// 2. DynamicToolStore + DynamicToolCompiler
var toolStore    = new DynamicToolStore(toolsCacheDir);
var toolCompiler = new DynamicToolCompiler();

// 3. Load previously generated tool assemblies from cache
OrchestratorLogger.Info("ToolStore", "Loading cached tool assemblies...");
int toolsLoaded = 0;
foreach (var (name, asm) in toolStore.LoadAll())
{
    toolRegistry.LoadAssembly(asm);
    toolsLoaded++;
}
OrchestratorLogger.Info("ToolStore",
    toolsLoaded == 0 ? "No cached tool assemblies found." : $"Loaded {toolsLoaded} cached assembly/assemblies.");

// 4. ToolGeneratorAgent — LLM → C# → Roslyn compile + retry
var toolGenerator = new ToolGeneratorAgent(chatClient, toolCompiler, toolStore, toolRegistry);

// 5. AgentDefinitionStore — seeds built-ins, loads all .json definitions
var agentStore = new AgentDefinitionStore(agentsCacheDir);

// 6. AgentGeneratorAgent — LLM designs new agents when role is unknown
var agentGenerator = new AgentGeneratorAgent(chatClient, agentStore, toolGenerator);

// 7. ToolAdequacyChecker — LLM-based check that an agent's tools cover the task
var adequacyChecker = new ToolAdequacyChecker(chatClient);

// 8. AgentFactory + OrchestratorAgent
var agentFactory = new AgentFactory(toolRegistry, chatClient, agentStore, agentGenerator,
                                    adequacyChecker, toolGenerator);
var orchestrator = new OrchestratorAgent(chatClient, agentFactory, toolRegistry);

// ── Main console loop ────────────────────────────────────────────────────────
Console.WriteLine();
Console.ForegroundColor = ConsoleColor.White;
Console.WriteLine("  Type your request and press Enter.");
Console.WriteLine("  Commands: exit · quit · help · tools · agents · verbose · quiet");
Console.WriteLine();
Console.ResetColor();

using var cts = new CancellationTokenSource();
Console.CancelKeyPress += (_, e) =>
{
    e.Cancel = true;
    cts.Cancel();
    Console.WriteLine("\n[App] Cancellation requested...");
};


while (!cts.IsCancellationRequested)
{
    Console.ForegroundColor = ConsoleColor.White;
    Console.Write("\n  You > ");
    Console.ResetColor();

    var input = Console.ReadLine()?.Trim();
    if (string.IsNullOrEmpty(input)) continue;

    switch (input.ToLowerInvariant())
    {
        case "exit":
        case "quit":
            Console.ForegroundColor = ConsoleColor.Magenta;
            Console.WriteLine("\n  Goodbye! 👋\n");
            Console.ResetColor();
            goto done;

        case "help":
            PrintHelp();
            continue;

        case "tools":
            PrintCachedTools(toolStore, toolRegistry);
            continue;

        case "agents":
            PrintCachedAgents(agentStore);
            continue;

        case "verbose":
            OrchestratorLogger.Verbose = true;
            Console.ForegroundColor = ConsoleColor.DarkGray;
            Console.WriteLine("  Verbose (DEBUG) logging enabled.");
            Console.ResetColor();
            continue;

        case "quiet":
            OrchestratorLogger.Verbose = false;
            Console.ForegroundColor = ConsoleColor.DarkGray;
            Console.WriteLine("  Quiet mode: DEBUG logs suppressed.");
            Console.ResetColor();
            continue;
    }

    Console.WriteLine();

    try
    {
        var answer = await orchestrator.ProcessAsync(input, cts.Token);

        Console.WriteLine();
        Console.ForegroundColor = ConsoleColor.Green;
        Console.WriteLine("  ┌─ Final Answer " + new string('─', 50));
        foreach (var line in answer.Split('\n'))
            Console.WriteLine($"  │ {line}");
        Console.WriteLine("  └" + new string('─', 65));
        Console.ResetColor();
    }
    catch (OperationCanceledException)
    {
        Console.ForegroundColor = ConsoleColor.Yellow;
        Console.WriteLine("  [Cancelled]");
        Console.ResetColor();
    }
    catch (Exception ex)
    {
        OrchestratorLogger.Error("App", $"{ex.Message}");
        if (ex.InnerException is not null)
            OrchestratorLogger.Error("App", $"  Inner: {ex.InnerException.Message}");
    }
}

done:;

// ── Helpers ─────────────────────────────────────────────────────────────────

static void PrintHelp()
{
    Console.ForegroundColor = ConsoleColor.DarkCyan;
    Console.WriteLine("""

    Built-in examples:
      "What is 128 * 37?"
      "Is 'racecar' a palindrome? How many characters?"
      "How many days until 2027-01-01?"

    Dynamic agent generation examples:
      "Compute the SHA256 hash of 'Hello Agent'"
      "Generate 3 new GUIDs"
      "Read the file C:\temp\notes.txt"
      "Encode this string as Base64: Hello World"

    Domain knowledge prompting:
      "Summarise the contents of my proprietary report"
        → Orchestrator will ask for the file path / contents

    Commands: exit · quit · help · tools · agents · verbose · quiet
    """);
    Console.ResetColor();
}

static void PrintCachedTools(DynamicToolStore store, ToolRegistry registry)
{
    Console.ForegroundColor = ConsoleColor.DarkCyan;
    Console.WriteLine();
    var cached = store.GetCachedNames().ToList();
    Console.WriteLine(cached.Count == 0
        ? "  No dynamically generated tools yet."
        : $"  Cached tool assemblies ({cached.Count}):");
    foreach (var n in cached) Console.WriteLine($"    🗂  {n}.dll");
    Console.WriteLine($"  Registered categories: {string.Join(", ", registry.Categories)}");
    Console.WriteLine();
    Console.ResetColor();
}

static void PrintCachedAgents(AgentDefinitionStore store)
{
    Console.ForegroundColor = ConsoleColor.DarkCyan;
    Console.WriteLine();
    var agents = store.GetAll().ToList();
    Console.WriteLine($"  Known agents ({agents.Count}):");
    foreach (var a in agents)
        Console.WriteLine($"    🤖  {a.Role,-20} categories=[{string.Join(", ", a.ToolCategories)}]");
    Console.WriteLine();
    Console.ResetColor();
}
