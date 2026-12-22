using System.Net.Http.Json;
using System.Text.RegularExpressions;
using System.Text.Json;

namespace PxMCP.DeploymentTests.Support;

/// <summary>
/// Posts data queries straight to the PX API, bypassing PxMCP, so that PxMCP responses can be compared
/// with the upstream source. Requests go through the shared <see cref="RequestPacer"/>.
/// </summary>
internal sealed partial class PxApiDirectClient : IDisposable
{
    private static readonly TimeSpan RequestTimeout = TimeSpan.FromSeconds(60);

    private readonly HttpClient _httpClient = new() { Timeout = RequestTimeout };
    private readonly Uri _baseUri;

    /// <summary>
    /// Initializes a client for the PX API given by <see cref="RunInfo.PxApiBaseUrl"/>.
    /// </summary>
    /// <exception cref="InvalidOperationException">The configured base address is not an absolute http or https URI.</exception>
    public PxApiDirectClient()
    {
        if (!Uri.TryCreate(RunInfo.PxApiBaseUrl, UriKind.Absolute, out Uri? baseUri)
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
    /// <exception cref="HttpRequestException">The request failed or returned an error status code.</exception>
    public async Task<JsonElement> PostDataAsync(
        string database, string table, Dictionary<string, object?> filters, string language)
    {
        ValidateIdentifier(database, nameof(database));
        ValidateIdentifier(table, nameof(table));
        if (!LanguagePattern().IsMatch(language))
            throw new ArgumentException("The language must be two lowercase letters.", nameof(language));

        Uri uri = new(_baseUri,
            $"data/databases/{Uri.EscapeDataString(database)}/tables/{Uri.EscapeDataString(table)}"
            + $"?lang={Uri.EscapeDataString(language)}");
        string body = await RequestPacer.Shared.ExecuteAsync(async () =>
        {
            using HttpRequestMessage request = new(HttpMethod.Post, uri) { Content = JsonContent.Create(filters) };
            request.Headers.Accept.ParseAdd("application/json");
            using HttpResponseMessage response = await _httpClient.SendAsync(request);
            response.EnsureSuccessStatusCode();
            return await response.Content.ReadAsStringAsync();
        });

        using JsonDocument document = JsonDocument.Parse(body);
        return document.RootElement.Clone();
    }

    /// <inheritdoc />
    public void Dispose()
    {
        _httpClient.Dispose();
    }

    [GeneratedRegex("^[A-Za-z0-9][A-Za-z0-9_.-]{0,63}$")]
    private static partial Regex IdentifierPattern();

    [GeneratedRegex("^[a-z]{2}$")]
    private static partial Regex LanguagePattern();

    private static void ValidateIdentifier(string value, string parameterName)
    {
        if (!IdentifierPattern().IsMatch(value))
            throw new ArgumentException("The identifier has an unexpected format.", parameterName);
    }
}
