namespace AgentOrchestrator.Logging;

/// <summary>
/// Structured, timestamped, colour-coded console logger.
/// All agent classes use this instead of raw Console.WriteLine.
/// </summary>
public static class OrchestratorLogger
{
    // Global verbose flag — set to true to see DEBUG entries
    public static bool Verbose { get; set; } = true;

    // ── Log methods ───────────────────────────────────────────────────────────

    public static void Info(string component, string message)
        => Write("INFO ", component, message, ConsoleColor.White, ComponentColor(component));

    public static void Debug(string component, string message)
    {
        if (!Verbose) return;
        Write("DEBUG", component, message, ConsoleColor.DarkGray, ComponentColor(component));
    }

    public static void Warn(string component, string message)
        => Write("WARN ", component, message, ConsoleColor.DarkYellow, ComponentColor(component));

    public static void Error(string component, string message)
        => Write("ERROR", component, message, ConsoleColor.Red, ComponentColor(component));

    public static void Success(string component, string message)
        => Write("INFO ", component, message, ConsoleColor.Green, ComponentColor(component));

    public static void Step(string component, string message)
        => Write("STEP ", component, message, ConsoleColor.Cyan, ComponentColor(component));

    /// <summary>Prints a highlighted separator line for major pipeline phases.</summary>
    public static void Phase(string phase)
    {
        Console.ForegroundColor = ConsoleColor.DarkCyan;
        Console.WriteLine($"\n  ┌─ {phase} {new string('─', Math.Max(0, 55 - phase.Length))}");
        Console.ResetColor();
    }

    /// <summary>
    /// Asks the user a question and returns their typed answer.
    /// Used for domain knowledge collection.
    /// </summary>
    public static string AskUser(string component, string question)
    {
        Console.WriteLine();
        Console.ForegroundColor = ConsoleColor.Yellow;
        Console.Write($"  ❓ [{component}] ");
        Console.ForegroundColor = ConsoleColor.White;
        Console.WriteLine(question);
        Console.ForegroundColor = ConsoleColor.Yellow;
        Console.Write("     Your answer > ");
        Console.ForegroundColor = ConsoleColor.Cyan;
        var answer = Console.ReadLine()?.Trim() ?? string.Empty;
        Console.ResetColor();
        Console.WriteLine();
        return answer;
    }

    // ── Internal ──────────────────────────────────────────────────────────────

    private static readonly object _lock = new();

    private static void Write(
        string level,
        string component,
        string message,
        ConsoleColor levelColor,
        ConsoleColor componentColor)
    {
        lock (_lock)
        {
            var ts = DateTime.Now.ToString("HH:mm:ss.fff");

            Console.ForegroundColor = ConsoleColor.DarkGray;
            Console.Write($"  [{ts}] ");

            Console.ForegroundColor = levelColor;
            Console.Write($"[{level}] ");

            Console.ForegroundColor = componentColor;
            Console.Write($"[{component,-14}] ");

            Console.ForegroundColor = level == "ERROR" ? ConsoleColor.Red
                                    : level == "WARN " ? ConsoleColor.DarkYellow
                                    : level == "DEBUG" ? ConsoleColor.DarkGray
                                    : level == "STEP " ? ConsoleColor.Cyan
                                    : ConsoleColor.Gray;
            Console.WriteLine(message);
            Console.ResetColor();
        }
    }

    private static ConsoleColor ComponentColor(string component) => component switch
    {
        var c when c.StartsWith("Orchestrator") => ConsoleColor.Cyan,
        var c when c.StartsWith("AgentGen")     => ConsoleColor.Magenta,
        var c when c.StartsWith("ToolGen")      => ConsoleColor.Magenta,
        var c when c.StartsWith("ToolReg")      => ConsoleColor.DarkGray,
        var c when c.StartsWith("ToolStore")    => ConsoleColor.DarkGray,
        var c when c.StartsWith("AgentStore")   => ConsoleColor.DarkGray,
        var c when c.EndsWith("Agent")          => ConsoleColor.Yellow,
        _                                        => ConsoleColor.White,
    };
}
