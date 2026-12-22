using System.Net;
using System.Net.Http.Json;
using System.Text.RegularExpressions;
using System.Text.Json;

namespace PxMCP.DeploymentTests.Support;

/// <summary>
/// Posts data queries straight to the PX API, bypassing PxMCP, so that PxMCP responses can be compared
/// with the upstream source. Requests go through the shared <see cref="RequestPacer"/> unless a pacer is given.
/// </summary>
internal sealed partial class PxApiDirectClient : IDisposable
{
    private static readonly TimeSpan RequestTimeout = TimeSpan.FromSeconds(60);

    private readonly HttpClient _httpClient;
    private readonly RequestPacer _pacer;
    private readonly Uri _baseUri;

    /// <summary>
    /// Initializes a client for the PX API given by <see cref="RunInfo.PxApiBaseUrl"/>.
    /// </summary>
    /// <exception cref="InvalidOperationException">The configured base address is not an absolute http or https URI.</exception>
    public PxApiDirectClient()
        : this(new HttpClientHandler(), RequestPacer.Shared, RunInfo.PxApiBaseUrl)
    {
    }

    /// <summary>
    /// Initializes a client with an explicit message handler, request pacer and base address, so that
    /// tests can run without network access. The client disposes the handler.
    /// </summary>
    /// <param name="handler">The handler that sends the requests.</param>
    /// <param name="pacer">The pacer that serializes and spaces the requests.</param>
    /// <param name="baseUrl">The PX API base address.</param>
    /// <exception cref="InvalidOperationException">The base address is not an absolute http or https URI.</exception>
    internal PxApiDirectClient(HttpMessageHandler handler, RequestPacer pacer, string baseUrl)
    {
        if (!Uri.TryCreate(baseUrl, UriKind.Absolute, out Uri? baseUri)
            || (baseUri.Scheme != Uri.UriSchemeHttp && baseUri.Scheme != Uri.UriSchemeHttps))
        {
            throw new InvalidOperationException("PXAPI_BASE_URL must be an absolute http or https URI.");
        }

        UriBuilder builder = new(baseUri)
        {
            Path = baseUri.AbsolutePath.TrimEnd('/') + "/",
            Query = string.Empty,
            Fragment = string.Empty
        };
        _baseUri = builder.Uri;
        _pacer = pacer;
        _httpClient = new(handler) { Timeout = RequestTimeout };
    }

    /// <summary>
    /// Posts a data query to <c>/data/databases/{database}/tables/{table}</c> and returns the JSON-stat2 response.
    /// </summary>
    /// <param name="database">The database identifier.</param>
    /// <param name="table">The table identifier.</param>
    /// <param name="filters">The filters, in the same shape that PxMCP accepts.</param>
    /// <param name="language">The two-letter response language.</param>
    /// <returns>The JSON-stat2 dataset.</returns>
    /// <exception cref="ArgumentException">An identifier or the language has an unexpected format.</exception>
    /// <exception cref="HttpRequestException">
    /// The request failed, returned an error or partial-content (206) status code, or returned a body that is not a JSON object.
    /// The exception message is fixed and never contains response content.
    /// </exception>
    public async Task<JsonElement> PostDataAsync(
        string database, string table, Dictionary<string, object?> filters, string language)
    {
        ValidateIdentifier(DatabasePattern(), database, nameof(database));
        ValidateIdentifier(TablePattern(), table, nameof(table));
        if (!LanguagePattern().IsMatch(language))
            throw new ArgumentException("The language must be two lowercase letters.", nameof(language));

        Uri uri = new(_baseUri,
            $"data/databases/{Uri.EscapeDataString(database)}/tables/{Uri.EscapeDataString(table)}"
            + $"?lang={Uri.EscapeDataString(language)}");
        string body = await _pacer.ExecuteAsync(async () =>
        {
            using HttpRequestMessage request = new(HttpMethod.Post, uri) { Content = JsonContent.Create(filters) };
            request.Headers.Accept.ParseAdd("application/json");
            using HttpResponseMessage response = await _httpClient.SendAsync(request);

            // A partial response may be incomplete and must not become the comparison baseline.
            if (response.StatusCode == HttpStatusCode.PartialContent)
                throw new HttpRequestException("PX API returned 206 Partial Content.", inner: null, response.StatusCode);

            response.EnsureSuccessStatusCode();
            return await response.Content.ReadAsStringAsync();
        });

        // The parser's exception message can quote response content, so it is not kept as an inner exception.
        try
        {
            using JsonDocument document = JsonDocument.Parse(body);
            if (document.RootElement.ValueKind != JsonValueKind.Object)
                throw new JsonException();

            return document.RootElement.Clone();
        }
        catch (JsonException)
        {
            throw new HttpRequestException("PX API returned malformed JSON.");
        }
    }

    /// <inheritdoc />
    public void Dispose()
    {
        _httpClient.Dispose();
    }

    // The identifier rules mirror PxApiArgumentValidator in PxMCP, restricted to ASCII.
    [GeneratedRegex(@"^[A-Za-z0-9]{1,50}\z")]
    private static partial Regex DatabasePattern();

    [GeneratedRegex(@"^[A-Za-z0-9_-]{1,50}\z")]
    private static partial Regex TablePattern();

    [GeneratedRegex(@"^[a-z]{2}\z")]
    private static partial Regex LanguagePattern();

    private static void ValidateIdentifier(Regex pattern, string value, string parameterName)
    {
        if (!pattern.IsMatch(value))
            throw new ArgumentException("The identifier has an unexpected format.", parameterName);
    }
}
