using PxMCP.DeploymentTests.Support;

namespace PxMCP.DeploymentTests.SupportTests;

/// <summary>
/// Verifies safe formatting of untrusted server information without external services.
/// </summary>
[TestFixture]
[Category("T1b-Support")]
public class RunInfoTests
{
    /// <summary>
    /// Verifies that null or empty server metadata is replaced with a placeholder.
    /// </summary>
    [TestCase(null)]
    [TestCase("")]
    public void SanitizeServerInfoValue_NullOrEmpty_ReturnsPlaceholder(string? value)
    {
        Assert.That(RunInfo.SanitizeServerInfoValue(value), Is.EqualTo("(empty)"));
    }

    /// <summary>
    /// Verifies that control and non-ASCII characters cannot inject content into the run log.
    /// </summary>
    [Test]
    public void SanitizeServerInfoValue_ControlCharacters_AreReplaced()
    {
        string sanitized = RunInfo.SanitizeServerInfoValue("PxMCP\r\nv1.0\t\u202e");

        Assert.That(sanitized, Is.EqualTo("PxMCP__v1.0__"));
    }

    /// <summary>
    /// Verifies that server metadata is truncated only when it exceeds the length limit.
    /// </summary>
    [TestCase(64, false)]
    [TestCase(65, true)]
    public void SanitizeServerInfoValue_LengthLimit_ReturnsBoundedValue(int length, bool truncated)
    {
        string sanitized = RunInfo.SanitizeServerInfoValue(new('v', length));
        string expected = truncated ? $"{new string('v', 64)}..." : new string('v', 64);

        Assert.That(sanitized, Is.EqualTo(expected));
    }

    [Test]
    public void Write_NullServerInfo_DoesNotThrow()
    {
        Assert.DoesNotThrow(() => RunInfo.Write(isLocalTarget: true, serverInfo: null));
    }
}
