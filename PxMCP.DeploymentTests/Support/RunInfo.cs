using System.Text;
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
    private const int MaxServerInfoValueLength = 64;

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
    /// <param name="serverInfo">Optional server information returned by <c>initialize</c> or <c>server/discover</c>.</param>
    public static void Write(bool isLocalTarget, Implementation? serverInfo)
    {
        string targetKind = isLocalTarget ? "local" : "remote";
        string timestamp = DateTimeOffset.UtcNow.ToString("O", System.Globalization.CultureInfo.InvariantCulture);
        string serverName = SanitizeServerInfoValue(serverInfo?.Name);
        string serverVersion = SanitizeServerInfoValue(serverInfo?.Version);

        TestContext.Progress.WriteLine(
            $"T1b run: target={targetKind}, server={serverName} {serverVersion}, " +
            $"comparisonPxApi={DescribePxApiBaseUrl()}, timestampUtc={timestamp}");
    }

    /// <summary>
    /// Replaces non-allowlisted characters and truncates untrusted server metadata before writing it to test output.
    /// </summary>
    /// <param name="value">The server-provided name or version.</param>
    /// <returns>A bounded ASCII value safe for a single log line.</returns>
    internal static string SanitizeServerInfoValue(string? value)
    {
        if (string.IsNullOrEmpty(value))
            return "(empty)";

        int length = Math.Min(value.Length, MaxServerInfoValueLength);
        bool truncated = value.Length > MaxServerInfoValueLength;
        StringBuilder sanitized = new(length + (truncated ? 3 : 0));
        for (int index = 0; index < length; index++)
        {
            char character = value[index];
            bool isAllowed = character is >= 'A' and <= 'Z'
                or >= 'a' and <= 'z'
                or >= '0' and <= '9'
                or '.' or '_' or '+' or '-';
            sanitized.Append(isAllowed ? character : '_');
        }

        if (truncated)
            sanitized.Append("...");

        return sanitized.ToString();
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
