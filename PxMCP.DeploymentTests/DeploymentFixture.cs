using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;
using PxMCP.DeploymentTests.Support;

[assembly: LevelOfParallelism(1)]
[assembly: NonParallelizable]

namespace PxMCP.DeploymentTests;

/// <summary>
/// Base fixture for out-of-process tests against a running PxMCP endpoint given in <c>PXMCP_ENDPOINT</c>.
/// Tests are ignored when the variable is not set. The endpoint address is never written to test output.
/// </summary>
public abstract class DeploymentFixture
{
    private const string EndpointVariable = "PXMCP_ENDPOINT";
    private const string HealthUrlVariable = "PXMCP_HEALTH_URL";
    private static readonly TimeSpan HttpTimeout = TimeSpan.FromSeconds(60);

    private Uri? _endpoint;
    private HttpClient? _httpClient;
    private HttpClientTransport? _transport;
    private McpClient? _client;

    /// <summary>
    /// Gets a value indicating whether the target endpoint is a loopback address.
    /// </summary>
    protected bool IsLocalTarget => Endpoint.IsLoopback;

    private Uri Endpoint => _endpoint ?? throw new InvalidOperationException("The fixture has not been set up.");

    /// <summary>
    /// Reads the endpoint configuration and ignores the fixture when <c>PXMCP_ENDPOINT</c> is not set.
    /// </summary>
    [OneTimeSetUp]
    public void BaseOneTimeSetUp()
    {
        string? endpoint = Environment.GetEnvironmentVariable(EndpointVariable);
        if (string.IsNullOrWhiteSpace(endpoint))
            Assert.Ignore($"{EndpointVariable} is not set; deployment tests are skipped.");

        _endpoint = ParseHttpUri(endpoint, EndpointVariable);
        _httpClient = new() { Timeout = HttpTimeout };
    }

    /// <summary>
    /// Disposes the MCP client, its transport and the HTTP client.
    /// </summary>
    [OneTimeTearDown]
    public async Task BaseOneTimeTearDown()
    {
        if (_client is not null)
            await _client.DisposeAsync();

        if (_transport is not null)
            await _transport.DisposeAsync();

        _httpClient?.Dispose();
    }

    /// <summary>
    /// Returns the MCP client for the target endpoint, connecting on first use.
    /// </summary>
    /// <returns>A connected MCP client shared by the tests of the fixture.</returns>
    protected async Task<McpClient> GetClientAsync()
    {
        if (_client is not null)
            return _client;

        _transport = new(new HttpClientTransportOptions
        {
            Endpoint = Endpoint,
            TransportMode = HttpTransportMode.StreamableHttp,
            Name = "PxMCP.DeploymentTests"
        });

        try
        {
            _client = await McpClient.CreateAsync(_transport);
        }
        catch (Exception exception)
        {
            Assert.Fail($"Could not connect to the MCP endpoint ({DescribeException(exception)}).");
        }

        return _client!;
    }

    /// <summary>
    /// Calls an MCP tool through the shared PX API request pacer.
    /// </summary>
    /// <param name="client">The connected MCP client.</param>
    /// <param name="toolName">The name of the tool.</param>
    /// <param name="arguments">The tool arguments.</param>
    /// <returns>The tool result.</returns>
    protected static Task<CallToolResult> CallToolAsync(
        McpClient client, string toolName, Dictionary<string, object?> arguments)
    {
        return RequestPacer.Shared.ExecuteAsync(async () => await client.CallToolAsync(toolName, arguments));
    }

    /// <summary>
    /// Resolves the health check address: <c>PXMCP_HEALTH_URL</c> when set, otherwise derived
    /// from an endpoint path ending in <c>/mcp</c>.
    /// </summary>
    /// <returns>The health check address, or <see langword="null"/> when it cannot be derived.</returns>
    protected Uri? GetHealthUri()
    {
        string? healthUrl = Environment.GetEnvironmentVariable(HealthUrlVariable);
        if (!string.IsNullOrWhiteSpace(healthUrl))
            return ParseHttpUri(healthUrl, HealthUrlVariable);

        string path = Endpoint.AbsolutePath.TrimEnd('/');
        if (!path.EndsWith("/mcp", StringComparison.Ordinal))
            return null;

        UriBuilder builder = new(Endpoint)
        {
            Path = string.Concat(path.AsSpan(0, path.Length - "/mcp".Length), "/health"),
            Query = string.Empty,
            Fragment = string.Empty
        };
        return builder.Uri;
    }

    /// <summary>
    /// Sends a GET request and fails the test without exposing the address when the request cannot be completed.
    /// </summary>
    /// <param name="uri">The address to request.</param>
    /// <returns>The HTTP response.</returns>
    protected async Task<HttpResponseMessage> SendGetAsync(Uri uri)
    {
        HttpClient httpClient = _httpClient ?? throw new InvalidOperationException("The fixture has not been set up.");
        try
        {
            return await RequestPacer.Shared.ExecuteAsync(() => httpClient.GetAsync(uri));
        }
        catch (Exception exception) when (exception is HttpRequestException or TaskCanceledException)
        {
            Assert.Fail($"GET request failed ({DescribeException(exception)}).");
            throw;
        }
    }

    /// <summary>
    /// Describes an exception by its type and HTTP status code only, because messages may contain the address.
    /// </summary>
    /// <param name="exception">The exception to describe.</param>
    /// <returns>A description that does not contain the exception message.</returns>
    protected static string DescribeException(Exception exception)
    {
        HttpRequestException? httpException = exception as HttpRequestException
            ?? exception.InnerException as HttpRequestException;
        return httpException?.StatusCode is { } statusCode
            ? $"{exception.GetType().Name}, HTTP {(int)statusCode}"
            : exception.GetType().Name;
    }

    private static Uri ParseHttpUri(string value, string variableName)
    {
        if (!Uri.TryCreate(value, UriKind.Absolute, out Uri? uri)
            || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
        {
            Assert.Fail($"{variableName} must be an absolute http or https URI.");
        }

        return uri!;
    }
}
