using ModelContextProtocol.Protocol;

namespace PxMCP.DeploymentTests.Support;

/// <summary>
/// Writes details of the test run to the test output. The target endpoint address is never written.
/// </summary>
internal static class RunInfo
{
    /// <summary>
    /// The PX API base address used when <c>PXAPI_BASE_URL</c> is not set.
    /// </summary>
    public const string DefaultPxApiBaseUrl = "https://api.stat.fi/px/beta";

    private const string PxApiBaseUrlVariable = "PXAPI_BASE_URL";

    /// <summary>
    /// Gets the PX API base address from <c>PXAPI_BASE_URL</c>, or the default address.
    /// </summary>
    public static string PxApiBaseUrl
    {
        get
        {
            string? value = Environment.GetEnvironmentVariable(PxApiBaseUrlVariable);
            return string.IsNullOrWhiteSpace(value) ? DefaultPxApiBaseUrl : value;
        }
    }

    /// <summary>
    /// Writes the target kind, server name and version, the PX API address used by the tests for comparison
    /// (<c>PXAPI_BASE_URL</c>, not the deployed server's configuration) and UTC timestamp to <see cref="TestContext.Progress"/>.
    /// </summary>
    /// <param name="isLocalTarget">Whether the target endpoint is a loopback address.</param>
    /// <param name="serverInfo">The server information returned by <c>initialize</c>.</param>
    public static void Write(bool isLocalTarget, Implementation serverInfo)
    {
        string targetKind = isLocalTarget ? "local" : "remote";
        string timestamp = DateTimeOffset.UtcNow.ToString("O", System.Globalization.CultureInfo.InvariantCulture);

        TestContext.Progress.WriteLine(
            $"T1b run: target={targetKind}, server={serverInfo.Name} {serverInfo.Version}, " +
            $"comparisonPxApi={DescribePxApiBaseUrl()}, timestampUtc={timestamp}");
    }

    private static string DescribePxApiBaseUrl()
    {
        if (!Uri.TryCreate(PxApiBaseUrl, UriKind.Absolute, out Uri? uri))
            return "(invalid PXAPI_BASE_URL)";

        // Only scheme, host, port and path are written so that credentials or query strings cannot leak.
        UriBuilder safeUri = new(uri)
        {
            UserName = string.Empty,
            Password = string.Empty
        };
        return safeUri.Uri.GetLeftPart(UriPartial.Path);
    }
}
