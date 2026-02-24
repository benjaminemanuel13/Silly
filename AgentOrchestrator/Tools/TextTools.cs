using System.ComponentModel;
using System.Text.RegularExpressions;

namespace AgentOrchestrator.Tools;

/// <summary>
/// Text manipulation tools available to the TextAgent.
/// </summary>
[AgentToolClass("Text")]
public static class TextTools
{
    [Description("Counts the number of words in the given text.")]
    public static int CountWords(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return 0;
        return Regex.Matches(text.Trim(), @"\S+").Count;
    }

    [Description("Reverses the characters in the given text and returns the reversed string.")]
    public static string ReverseText(string text)
    {
        if (string.IsNullOrEmpty(text)) return text;
        return new string(text.Reverse().ToArray());
    }

    [Description("Converts the given text to upper case.")]
    public static string ToUpperCase(string text) => text?.ToUpper() ?? string.Empty;

    [Description("Converts the given text to lower case.")]
    public static string ToLowerCase(string text) => text?.ToLower() ?? string.Empty;

    [Description("Counts the number of characters in the given text (including spaces).")]
    public static int CountCharacters(string text) => text?.Length ?? 0;

    [Description("Truncates the text to the specified maximum number of words, appending '...' if truncated.")]
    public static string Summarize(string text, int maxWords)
    {
        if (string.IsNullOrWhiteSpace(text)) return text ?? string.Empty;
        var words = text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (words.Length <= maxWords) return text;
        return string.Join(' ', words.Take(maxWords)) + "...";
    }

    [Description("Checks whether the given text is a palindrome (reads the same forwards and backwards, ignoring case and spaces).")]
    public static bool IsPalindrome(string text)
    {
        if (string.IsNullOrEmpty(text)) return true;
        var cleaned = Regex.Replace(text.ToLower(), @"[^a-z0-9]", "");
        return cleaned == new string(cleaned.Reverse().ToArray());
    }

    [Description("Replaces all occurrences of 'oldValue' with 'newValue' in the text (case-sensitive).")]
    public static string ReplaceText(string text, string oldValue, string newValue)
    {
        if (string.IsNullOrEmpty(text)) return text ?? string.Empty;
        return text.Replace(oldValue, newValue);
    }

    [Description("Counts the number of lines in the text.")]
    public static int CountLines(string text)
    {
        if (string.IsNullOrEmpty(text)) return 0;
        return text.Split('\n').Length;
    }
}
