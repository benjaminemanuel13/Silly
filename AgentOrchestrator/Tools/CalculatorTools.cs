using System.ComponentModel;

namespace AgentOrchestrator.Tools;

/// <summary>
/// Math and arithmetic tools available to the MathAgent.
/// </summary>
[AgentToolClass("Math")]
public static class CalculatorTools
{
    [Description("Adds two numbers together and returns the sum.")]
    public static double Add(double a, double b) => a + b;

    [Description("Subtracts the second number from the first and returns the result.")]
    public static double Subtract(double a, double b) => a - b;

    [Description("Multiplies two numbers together and returns the product.")]
    public static double Multiply(double a, double b) => a * b;

    [Description("Divides the first number by the second. Returns an error message if dividing by zero.")]
    public static string Divide(double a, double b)
    {
        if (b == 0) return "Error: Division by zero is not allowed.";
        return (a / b).ToString("G");
    }

    [Description("Raises a base number to the power of an exponent.")]
    public static double Power(double baseValue, double exponent) => Math.Pow(baseValue, exponent);

    [Description("Returns the square root of a non-negative number.")]
    public static string SquareRoot(double value)
    {
        if (value < 0) return "Error: Square root of a negative number is not real.";
        return Math.Sqrt(value).ToString("G");
    }

    [Description("Returns the remainder (modulo) of dividing the first number by the second.")]
    public static string Modulo(double a, double b)
    {
        if (b == 0) return "Error: Division by zero is not allowed.";
        return (a % b).ToString("G");
    }
}
