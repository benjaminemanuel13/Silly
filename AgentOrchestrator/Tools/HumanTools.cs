using System.ComponentModel;
using AgentOrchestrator.Logging;

namespace AgentOrchestrator.Tools;

/// <summary>
/// Tools that pause the agent loop and ask the human user for information.
/// Every agent has access to these — they are added to all tool sets automatically.
/// </summary>
[AgentToolClass("Human")]
public static class HumanTools
{
    [Description(
        "Asks the human user a specific question and waits for their typed response. " +
        "Call this ONLY when you need domain-specific information that cannot be derived " +
        "from any other tool — for example: file paths, company names, API endpoints, " +
        "passwords, business rules, or any private/proprietary data. " +
        "The 'question' argument must be a single, clear, complete question.")]
    public static string AskUser(string question)
    {
        return OrchestratorLogger.AskUser("HumanTools", question);
    }

    [Description(
        "Presents a numbered list of options to the human user and returns their chosen option text. " +
        "Use when the user needs to make a selection from discrete choices. " +
        "Pass options as a comma-separated string, e.g. 'Option A,Option B,Option C'.")]
    public static string AskUserChoice(string question, string commaSeparatedOptions)
    {
        var options = commaSeparatedOptions
            .Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);

        Console.WriteLine();
        Console.ForegroundColor = ConsoleColor.Yellow;
        Console.WriteLine($"  ❓ [HumanTools] {question}");
        for (int i = 0; i < options.Length; i++)
        {
            Console.ForegroundColor = ConsoleColor.DarkCyan;
            Console.WriteLine($"     {i + 1}. {options[i]}");
        }
        Console.ForegroundColor = ConsoleColor.Yellow;
        Console.Write("     Enter number > ");
        Console.ForegroundColor = ConsoleColor.Cyan;
        var input = Console.ReadLine()?.Trim() ?? "";
        Console.ResetColor();
        Console.WriteLine();

        if (int.TryParse(input, out int choice) && choice >= 1 && choice <= options.Length)
            return options[choice - 1];

        return options.Length > 0 ? options[0] : input;
    }

    [Description(
        "Confirms a yes/no question with the human user. Returns 'yes' or 'no'. " +
        "Use before performing destructive, irreversible, or high-risk operations.")]
    public static string ConfirmWithUser(string question)
    {
        Console.WriteLine();
        Console.ForegroundColor = ConsoleColor.Yellow;
        Console.Write($"  ❓ [HumanTools] {question} (yes/no) > ");
        Console.ForegroundColor = ConsoleColor.Cyan;
        var answer = Console.ReadLine()?.Trim().ToLowerInvariant() ?? "no";
        Console.ResetColor();
        Console.WriteLine();
        return answer.StartsWith('y') ? "yes" : "no";
    }
}
