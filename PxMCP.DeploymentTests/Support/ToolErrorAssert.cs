using System.Net;
using System.Text.RegularExpressions;
using ModelContextProtocol.Protocol;

namespace PxMCP.DeploymentTests.Support;

/// <summary>
/// Checks tool errors and describes them without exposing their contents.
/// </summary>
internal static class ToolErrorAssert
{
    private const string TimeoutMessage = "PX API request timed out";
    private const string UnknownError = "unknown error, content omitted";
    private static readonly Regex StatusPattern = new(@"PX API returned ([1-5][0-9]{2})(?![0-9])");

    /// <summary>
    /// Verifies an expected tool error and returns its text for value-free keyword checks.
    /// </summary>
    /// <param name="result">The tool result to check.</param>
    /// <returns>The original error text, which must not be printed.</returns>
    public static string GetExpectedErrorText(CallToolResult result)
    {
        Assert.That(result.IsError, Is.True, "The tool must return an error.");
        string text = GetText(result);
        Assert.That(string.IsNullOrWhiteSpace(text), Is.False, "Tool error text must not be empty.");

        string description = Classify(text);
        bool unacceptable = description == "PX API returned 429"
            || description.StartsWith("PX API returned 5", StringComparison.Ordinal)
            || description == TimeoutMessage;
        Assert.That(unacceptable, Is.False, $"The tool returned an unexpected upstream failure: {description}.");
        return text;
    }

    /// <summary>
    /// Verifies an expected PX API status and returns its text for value-free keyword checks.
    /// </summary>
    /// <param name="result">The tool result to check.</param>
    /// <param name="expectedStatusCode">The expected upstream HTTP status code.</param>
    /// <returns>The original error text, which must not be printed.</returns>
    public static string GetExpectedErrorText(CallToolResult result, HttpStatusCode expectedStatusCode)
    {
        string text = GetExpectedErrorText(result);
        string description = Classify(text);
        string expectedDescription = $"PX API returned {(int)expectedStatusCode}";
        Assert.That(HasExpectedStatus(text, expectedStatusCode), Is.True,
            $"Expected {expectedDescription}, received {description}.");
        return text;
    }

    /// <summary>
    /// Describes a tool error without returning untrusted response text.
    /// </summary>
    /// <param name="result">The tool result to describe.</param>
    /// <returns>A safe error classification.</returns>
    public static string Describe(CallToolResult result) => Classify(GetText(result));

    /// <summary>
    /// Classifies upstream HTTP errors and timeouts without exposing the original text.
    /// </summary>
    /// <param name="text">The untrusted error text.</param>
    /// <returns>A safe error classification.</returns>
    internal static string Classify(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return UnknownError;

        string? status = null;
        foreach (Match match in StatusPattern.Matches(text))
        {
            string code = match.Groups[1].Value;
            if (code == "429" || code[0] == '5')
                return $"PX API returned {code}";

            status ??= code;
        }

        if (text.Contains(TimeoutMessage, StringComparison.Ordinal))
            return TimeoutMessage;

        return status is null ? UnknownError : $"PX API returned {status}";
    }

    internal static bool HasExpectedStatus(string? text, HttpStatusCode expectedStatusCode)
    {
        return Classify(text) == $"PX API returned {(int)expectedStatusCode}";
    }

    private static string GetText(CallToolResult result)
    {
        return string.Join("\n", result.Content.OfType<TextContentBlock>().Select(block => block.Text));
    }
}
