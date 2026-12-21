using PxMCP.DeploymentTests.Support;

namespace PxMCP.DeploymentTests.SupportTests;

/// <summary>
/// Verifies safe tool error classification without contacting external services.
/// </summary>
[TestFixture]
[Category("T1b-Support")]
public class ToolErrorAssertTests
{
    /// <summary>Verifies that tool errors are classified without exposing their original content.</summary>
    [TestCase("PX API returned 429 Too Many Requests", "PX API returned 429")]
    [TestCase("PX API returned 503 Service Unavailable", "PX API returned 503")]
    [TestCase("PX API returned 404 Not Found", "PX API returned 404")]
    [TestCase("PX API request timed out; retry later", "PX API request timed out")]
    [TestCase("unrecognized failure with private details", "unknown error, content omitted")]
    public void Classify_ToolError_ReturnsSafeDescription(string text, string expected)
    {
        Assert.That(ToolErrorAssert.Classify(text), Is.EqualTo(expected));
    }
}
