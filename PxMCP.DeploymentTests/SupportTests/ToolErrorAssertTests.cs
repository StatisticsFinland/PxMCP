using System.Net;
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

    /// <summary>Verifies that expected PX API statuses are distinguished from transport failures.</summary>
    [TestCase("PX API returned 400 Bad Request", HttpStatusCode.BadRequest, true)]
    [TestCase("PX API returned 404 Not Found", HttpStatusCode.NotFound, true)]
    [TestCase("PX API returned 400 Bad Request", HttpStatusCode.NotFound, false)]
    [TestCase("PX API returned 429 Too Many Requests", HttpStatusCode.BadRequest, false)]
    [TestCase("PX API returned 503 Service Unavailable", HttpStatusCode.BadRequest, false)]
    [TestCase("PX API request timed out; retry later", HttpStatusCode.BadRequest, false)]
    [TestCase("PX API request failed during transport.", HttpStatusCode.BadRequest, false)]
    [TestCase("unrecognized failure with private details", HttpStatusCode.BadRequest, false)]
    public void HasExpectedStatus_PxApiError_ReturnsWhetherExpected(
        string text, HttpStatusCode expectedStatusCode, bool expected)
    {
        Assert.That(ToolErrorAssert.HasExpectedStatus(text, expectedStatusCode), Is.EqualTo(expected));
    }
}
