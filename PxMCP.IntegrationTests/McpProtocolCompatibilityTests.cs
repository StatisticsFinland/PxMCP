using System.Collections.Concurrent;
using System.Diagnostics;
using System.Diagnostics.Metrics;
using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using ModelContextProtocol.Client;
using Moq;
using PxMCP.Models.PxApi;
using PxMCP.Services;

namespace PxMCP.IntegrationTests;

/// <summary>
/// Pins MCP protocol and client-visible compatibility invariants on loopback Kestrel.
/// </summary>
[TestFixture]
public sealed class McpProtocolCompatibilityTests
{
    private const string SdkTelemetryName = "Experimental.ModelContextProtocol";
    private const string PrivateMarker = "syntheticPrivateMarker";

    private WebApplication _app = null!;
    private HttpClient _client = null!;
    private Mock<IPxApiClient> _apiClient = null!;
    private CapturingLoggerProvider _logs = null!;

    [SetUp]
    public async Task SetUp()
    {
        _apiClient = new(MockBehavior.Strict);
        _logs = new();
        WebApplicationBuilder builder = TestApplicationBuilder.Create(new()
        {
            ["PxApi:BaseUrl"] = "https://pxapi.test.invalid/px/beta/",
            ["McpLimits:MaxConcurrentRequests"] = "1",
            ["McpLimits:QueueLimit"] = "0",
            ["Logging:LogLevel:Default"] = "Information"
        });
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Logging.ClearProviders();
        builder.Logging.AddProvider(_logs);
        _app = Program.CreateApplication(builder, services =>
        {
            services.RemoveAll<IPxApiClient>();
            services.AddSingleton(_apiClient.Object);
        });
        await _app.StartAsync();
        string address = _app.Services.GetRequiredService<IServer>()
            .Features.Get<IServerAddressesFeature>()?.Addresses.Single()
            ?? throw new InvalidOperationException("Kestrel did not report its listening address.");
        _client = new(new SocketsHttpHandler { UseProxy = false })
        {
            BaseAddress = new Uri(address),
            Timeout = TimeSpan.FromSeconds(10)
        };
    }

    [TearDown]
    public async Task TearDown()
    {
        _client?.Dispose();
        if (_app is not null)
        {
            await _app.DisposeAsync();
        }
    }

    /// <summary>
    /// The 2.5.0 initialize handshake keeps logging but no longer advertises tools.listChanged.
    /// </summary>
    [Test]
    public async Task Initialize_AdvertisesCapabilitiesWithoutListChanged()
    {
        using HttpResponseMessage response = await PostMcpAsync(
            """{"jsonrpc":"2.0","id":1,"method":"initialize","params":{"protocolVersion":"2025-06-18","capabilities":{},"clientInfo":{"name":"baseline","version":"1.0"}}}""");
        JsonNode message = await ReadSseMessageAsync(response);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(response.Content.Headers.ContentType?.MediaType, Is.EqualTo("text/event-stream"));
            Assert.That(message["result"]!["protocolVersion"]!.GetValue<string>(), Is.EqualTo("2025-06-18"));
            Assert.That(
                JsonNode.DeepEquals(
                    message["result"]!["capabilities"],
                    JsonNode.Parse("""{"logging":{},"tools":{}}""")),
                Is.True,
                $"Capabilities changed: {message["result"]!["capabilities"]!.ToJsonString()}");
        }
    }

    [TestCase(null, TestName = "StreamableHttpClient_DefaultProtocol_Connects")]
    [TestCase("2026-07-28", TestName = "StreamableHttpClient_PinnedModernProtocol_UsesServerDiscover")]
    [TestCase("2025-06-18", TestName = "StreamableHttpClient_PinnedLegacyProtocol_UsesInitialize")]
    public async Task StreamableHttpClient_UsesExpectedHandshakeAndListsTools(string? protocolVersion)
    {
        CapturingHttpMessageHandler requestRecorder = new(new SocketsHttpHandler { UseProxy = false });
        await using HttpClientTransport transport = new(
            new HttpClientTransportOptions
            {
                Endpoint = new Uri(_client.BaseAddress!, "/mcp"),
                TransportMode = HttpTransportMode.StreamableHttp,
                Name = "PxMCP.IntegrationTests"
            },
            new HttpClient(requestRecorder),
            ownsHttpClient: true);
        await using McpClient client = await McpClient.CreateAsync(
            transport,
            new McpClientOptions { ProtocolVersion = protocolVersion });

        IList<McpClientTool> tools = await client.ListToolsAsync();
        CapturedRequest[] requests = requestRecorder.Requests.ToArray();
        string expectedHandshake = protocolVersion == "2025-06-18" ? "initialize" : "server/discover";
        string expectedVersion = protocolVersion ?? "2026-07-28";
        CapturedRequest handshake = requests.FirstOrDefault(request => request.JsonRpcMethod == expectedHandshake)
            ?? throw new AssertionException($"Expected a {expectedHandshake} handshake request.");

        using (Assert.EnterMultipleScope())
        {
            Assert.That(tools, Is.Not.Empty);
            Assert.That(requests, Is.Not.Empty);
            Assert.That(requests[0].JsonRpcMethod, Is.EqualTo(expectedHandshake), "The first request must use the expected handshake.");
            Assert.That(
                requests.Any(request => request.JsonRpcMethod == (expectedHandshake == "initialize" ? "server/discover" : "initialize")),
                Is.False,
                "The client must not use the other handshake path.");

            if (expectedHandshake == "initialize")
            {
                Assert.That(handshake.BodyProtocolVersion, Is.EqualTo(expectedVersion));
            }
            else
            {
                Assert.That(handshake.ProtocolVersionHeader, Is.EqualTo(expectedVersion));
                Assert.That(handshake.MethodHeader, Is.EqualTo(expectedHandshake));
                Assert.That(handshake.BodyProtocolVersion, Is.EqualTo(expectedVersion));
            }

            foreach (CapturedRequest request in requests.Where(request => request.JsonRpcMethod != "initialize"))
            {
                Assert.That(request.ProtocolVersionHeader, Is.EqualTo(expectedVersion), $"{request.JsonRpcMethod} protocol header");
                Assert.That(request.MethodHeader, Is.EqualTo(request.JsonRpcMethod), $"{request.JsonRpcMethod} method header");
            }
        }
    }

    /// <summary>
    /// Verifies the 2026-07-28 discovery response uses SSE framing.
    /// </summary>
    [Test]
    public async Task ServerDiscover_WithModernProtocolHeader_ReturnsSupportedVersions()
    {
        using HttpResponseMessage response = await PostMcpAsync(
            """{"jsonrpc":"2.0","id":2,"method":"server/discover","params":{"_meta":{"io.modelcontextprotocol/protocolVersion":"2026-07-28","io.modelcontextprotocol/clientCapabilities":{}}}}""",
            ("MCP-Protocol-Version", "2026-07-28"),
            ("Mcp-Method", "server/discover"));
        JsonNode body = await ReadSseMessageAsync(response);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(response.Content.Headers.ContentType?.MediaType, Is.EqualTo("text/event-stream"));
            Assert.That(body["jsonrpc"]!.GetValue<string>(), Is.EqualTo("2.0"));
            Assert.That(body["id"]!.GetValue<int>(), Is.EqualTo(2));
            Assert.That(body["result"]!["supportedVersions"]!.AsArray().Select(v => v!.GetValue<string>()),
                Does.Contain("2026-07-28"));
            Assert.That(body["result"]!["capabilities"]!["tools"], Is.Not.Null);
        }
    }

    /// <summary>
    /// Malformed bodies return an HTTP 400 JSON-RPC error with parser diagnostics. Caller input is not echoed
    /// in logs or response, and the concurrency slot is released.
    /// </summary>
    [TestCase("""{"jsonrpc":"2.0","id":3,"method":"tools/call","params":{"name":"search","arguments":{"syntheticPrivateMarker": }}}""")]
    [TestCase("""{"jsonrpc":"2.0","id":4,"method":"tools/call","params":{"syntheticPrivateMarker":""")]
    public async Task MalformedJson_ReturnsBadRequestWithoutEchoAndReleasesSlot(string json)
    {
        _apiClient.Setup(client => client.GetDatabasesAsync(null, It.IsAny<CancellationToken>())).ReturnsAsync([]);

        using HttpResponseMessage response = await PostMcpAsync(json);
        string body = await response.Content.ReadAsStringAsync();
        JsonNode errorResponse = JsonNode.Parse(body)!;
        using HttpResponseMessage followUp = await PostMcpAsync(
            """{"jsonrpc":"2.0","id":5,"method":"tools/call","params":{"name":"list_databases","arguments":{}}}""");

        using (Assert.EnterMultipleScope())
        {
            Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
            Assert.That(response.Content.Headers.ContentType?.MediaType, Is.EqualTo("application/json"));
            Assert.That(response.Content.Headers.ContentType?.CharSet, Is.EqualTo("utf-8"));
            Assert.That(errorResponse["jsonrpc"]!.GetValue<string>(), Is.EqualTo("2.0"));
            Assert.That(errorResponse["id"], Is.Null);
            Assert.That(errorResponse["error"]!["code"]!.GetValue<int>(), Is.EqualTo(-32600));
            Assert.That(errorResponse["error"]!["message"]!.GetValue<string>(), Does.Contain("Path:"));
            Assert.That(body, Does.Not.Contain(PrivateMarker));
            Assert.That(_logs.Entries, Has.None.Contains(PrivateMarker));
            Assert.That(followUp.StatusCode, Is.EqualTo(HttpStatusCode.OK), "The failed request must release its slot.");
        }
        _apiClient.Verify(client => client.GetDatabasesAsync(null, It.IsAny<CancellationToken>()), Times.Once);
        _apiClient.VerifyNoOtherCalls();
    }

    /// <summary>
    /// The tested invalid UTF-8 sequence inside a JSON string is replaced with U+FFFD and the tool is invoked.
    /// </summary>
    [Test]
    public async Task InvalidUtf8InStringArgument_IsAcceptedAndDispatched()
    {
        _apiClient
            .Setup(client => client.SearchGlobalAsync(It.IsAny<string>(), null, null, 1, 20, It.IsAny<CancellationToken>()))
            .ReturnsAsync(CreateSearchResponse(score: 1.5));
        byte[] body =
        [
            .. Encoding.UTF8.GetBytes("""{"jsonrpc":"2.0","id":6,"method":"tools/call","params":{"name":"search","arguments":{"query":"a"""),
            0xC3, 0x28,
            .. Encoding.UTF8.GetBytes("\"}}}")
        ];

        using HttpResponseMessage response = await PostMcpAsync(new ByteArrayContent(body));
        JsonNode message = await ReadSseMessageAsync(response);

        Assert.That(message["result"]!["isError"]?.GetValue<bool>() ?? false, Is.False);
        _apiClient.Verify(
            client => client.SearchGlobalAsync(It.Is<string>(query => query.Contains('\uFFFD')), null, null, 1, 20, It.IsAny<CancellationToken>()),
            Times.Once);
    }

    /// <summary>
    /// Protocol DTO fields are case-sensitive; alternate-cased "Name" must not dispatch.
    /// </summary>
    [Test]
    public async Task ToolsCall_AlternateCasedName_IsRejectedWithoutDispatch()
    {
        _apiClient.Setup(client => client.GetDatabasesAsync("en", It.IsAny<CancellationToken>())).ReturnsAsync([]);

        using HttpResponseMessage response = await PostMcpAsync(
            """{"jsonrpc":"2.0","id":7,"method":"tools/call","params":{"Name":"list_databases","arguments":{"lang":"en"}}}""");
        JsonNode message = await ReadSseMessageAsync(response);

        Assert.That(message["error"], Is.Not.Null, message.ToJsonString());
        Assert.That(message["result"], Is.Null);
        _apiClient.VerifyNoOtherCalls();
    }

    [Test]
    public async Task ToolsCall_AlternateCasedArguments_IsRejectedWithoutDispatch()
    {
        using HttpResponseMessage response = await PostMcpAsync(
            """{"jsonrpc":"2.0","id":10,"method":"tools/call","params":{"name":"search","Arguments":{"query":"population"}}}""");
        JsonNode message = await ReadSseMessageAsync(response);
        bool rejected = message["error"] is not null || message["result"]?["isError"]?.GetValue<bool>() == true;

        Assert.That(rejected, Is.True, message.ToJsonString());
        _apiClient.VerifyNoOtherCalls();
    }

    /// <summary>
    /// Optional null members are omitted, while members documented as explicitly null stay null,
    /// in both structuredContent and the text block.
    /// </summary>
    [Test]
    public async Task StructuredContent_OmitsOptionalNullsAndKeepsDocumentedExplicitNulls()
    {
        _apiClient
            .Setup(client => client.SearchGlobalAsync("population", null, null, 1, 20, It.IsAny<CancellationToken>()))
            .ReturnsAsync(CreateSearchResponse(score: null));
        _apiClient
            .Setup(client => client.GetTableMetadataAsync("StatFin", "population", null, It.IsAny<CancellationToken>()))
            .ReturnsAsync(CreateMetadataWithNulls());
        _apiClient
            .Setup(client => client.GetDatabasesAsync(null, It.IsAny<CancellationToken>()))
            .ReturnsAsync(
            [
                new DatabaseListingItem
                {
                    Id = "StatFin",
                    Name = "StatFin",
                    Description = null,
                    TableCount = 1,
                    AvailableLanguages = ["fi"],
                    Links = []
                }
            ]);

        (JsonObject searchStructured, JsonObject searchText) = await CallToolAsync("search", """{"query":"population"}""");
        (JsonObject metadataStructured, JsonObject metadataText) = await CallToolAsync(
            "get_table_metadata", """{"database":"StatFin","table":"population"}""");
        (JsonObject databasesStructured, JsonObject databasesText) = await CallToolAsync("list_databases", "{}");

        foreach ((JsonObject search, JsonObject metadata, JsonObject databases) in new[]
        {
            (searchStructured, metadataStructured, databasesStructured),
            (searchText, metadataText, databasesText)
        })
        {
            JsonObject unit = metadata["dimension"]!["year"]!["category"]!["unit"]!["2020"]!.AsObject();
            using (Assert.EnterMultipleScope())
            {
                Assert.That(search["results"]![0]!.AsObject().ContainsKey("score"), Is.False);
                Assert.That(databases["databases"]![0]!.AsObject().ContainsKey("description"), Is.False);
                Assert.That(metadata.ContainsKey("note"), Is.False);
                Assert.That(metadata.ContainsKey("status"), Is.False);
                Assert.That(unit.ContainsKey("symbol"), Is.False);
                Assert.That(metadata.ContainsKey("source") && metadata["source"] is null, Is.True, "source must be explicit null.");
                Assert.That(metadata.ContainsKey("updated") && metadata["updated"] is null, Is.True, "updated must be explicit null.");
                Assert.That(metadata["value"]!.ToJsonString(), Is.EqualTo("[null,1]"));
            }
        }
    }

    /// <summary>
    /// SDK spans and metrics use the experimental source name, and span tags carry the tool name.
    /// Caller-supplied arguments never appear in span tags.
    /// </summary>
    [Test]
    public async Task Telemetry_UsesExpectedNamesAndDoesNotRecordArguments()
    {
        ConcurrentQueue<Activity> activities = new();
        using ActivityListener activityListener = new()
        {
            ShouldListenTo = source => source.Name == SdkTelemetryName,
            Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllDataAndRecorded,
            ActivityStopped = activities.Enqueue
        };
        ActivitySource.AddActivityListener(activityListener);
        ConcurrentBag<string> instruments = [];
        using MeterListener meterListener = new()
        {
            InstrumentPublished = (instrument, _) =>
            {
                if (instrument.Meter.Name == SdkTelemetryName)
                {
                    instruments.Add(instrument.Name);
                }
            }
        };
        meterListener.Start();
        _apiClient
            .Setup(client => client.SearchDatabaseAsync(PrivateMarker, PrivateMarker + "Query", null, null, 1, 20, It.IsAny<CancellationToken>()))
            .ReturnsAsync(CreateSearchResponse(score: 1));

        using HttpResponseMessage response = await PostMcpAsync(
            """{"jsonrpc":"2.0","id":8,"method":"tools/call","params":{"name":"search","arguments":{"database":""" +
            JsonSerializer.Serialize(PrivateMarker) + ""","query":""" + JsonSerializer.Serialize(PrivateMarker + "Query") + "}}}");
        await ReadSseMessageAsync(response);

        Activity toolSpan = activities.Single(activity => activity.OperationName == "tools/call search");
        string[] tagValues = activities
            .SelectMany(activity => activity.TagObjects)
            .Select(tag => tag.Value?.ToString() ?? string.Empty)
            .ToArray();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(toolSpan.GetTagItem("mcp.method.name"), Is.EqualTo("tools/call"));
            Assert.That(toolSpan.GetTagItem("gen_ai.tool.name"), Is.EqualTo("search"));
            Assert.That(instruments, Does.Contain("mcp.server.operation.duration"));
            Assert.That(instruments, Does.Contain("mcp.server.session.duration"));
            Assert.That(tagValues, Has.None.Contains(PrivateMarker));
        }
    }

    [Test]
    public void ReadCompleteSseData_RejectsUnterminatedEvent() =>
        Assert.That(ReadCompleteSseData("""data: {"jsonrpc":"2.0","id":1,"result":{}}"""), Is.Null);

    private async Task<(JsonObject Structured, JsonObject Text)> CallToolAsync(string name, string arguments)
    {
        using HttpResponseMessage response = await PostMcpAsync(
            $$$"""{"jsonrpc":"2.0","id":9,"method":"tools/call","params":{"name":"{{{name}}}","arguments":""" + arguments + "}}");
        JsonNode result = (await ReadSseMessageAsync(response))["result"]!;
        Assert.That(result["isError"]?.GetValue<bool>() ?? false, Is.False, result.ToJsonString());
        return (
            result["structuredContent"]!.AsObject(),
            JsonNode.Parse(result["content"]![0]!["text"]!.GetValue<string>())!.AsObject());
    }

    private Task<HttpResponseMessage> PostMcpAsync(string json, params (string Name, string Value)[] headers) =>
        PostMcpAsync(new StringContent(json, Encoding.UTF8), headers);

    private async Task<HttpResponseMessage> PostMcpAsync(HttpContent content, params (string Name, string Value)[] headers)
    {
        using HttpRequestMessage request = new(HttpMethod.Post, "/mcp") { Content = content };
        content.Headers.ContentType = new MediaTypeHeaderValue("application/json");
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("text/event-stream"));
        foreach ((string name, string value) in headers)
        {
            request.Headers.Add(name, value);
        }

        return await _client.SendAsync(request);
    }

    private static async Task<JsonNode> ReadSseMessageAsync(HttpResponseMessage response)
    {
        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        Assert.That(response.Content.Headers.ContentType?.MediaType, Is.EqualTo("text/event-stream"));
        string body = await response.Content.ReadAsStringAsync();
        string? data = ReadCompleteSseData(body);
        Assert.That(data, Is.Not.Null, "MCP response should contain a complete SSE data event.");
        return JsonNode.Parse(data!)!;
    }

    private static string? ReadCompleteSseData(string body)
    {
        string normalizedBody = body.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n');
        string[] eventBlocks = normalizedBody.Split("\n\n", StringSplitOptions.None);
        return eventBlocks
            .Take(eventBlocks.Length - 1)
            .Select(ReadEventData)
            .FirstOrDefault(eventData => eventData is not null);
    }

    private static string? ReadEventData(string eventBlock)
    {
        string[] dataLines = eventBlock
            .Split('\n', StringSplitOptions.None)
            .Where(line => line.StartsWith("data:", StringComparison.Ordinal))
            .Select(line =>
            {
                string value = line["data:".Length..];
                return value.StartsWith(' ') ? value[1..] : value;
            })
            .ToArray();

        return dataLines.Length == 0 ? null : string.Join('\n', dataLines);
    }

    private static PxApiSearchResponse CreateSearchResponse(double? score) => new()
    {
        Query = new SearchQueryInfo { Q = "population", Target = SearchTarget.Content, Lang = "en" },
        Results =
        [
            new PxApiSearchResultItem
            {
                Score = score,
                Database = new SearchDatabaseRef { Id = "StatFin", Name = "StatFin" },
                Table = new TableSummary
                {
                    TableId = "population",
                    Title = "Population",
                    Metrics = [],
                    TimeRange = new TimeRange { From = "2020", To = "2025" },
                    Dimensions = [],
                    LastUpdated = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc)
                }
            }
        ],
        PagingInfo = new PagingInfo { CurrentPage = 1, PageSize = 20, TotalItems = 1 }
    };

    private static JsonStat2 CreateMetadataWithNulls() => new()
    {
        Version = "2.0",
        Class = "dataset",
        Id = ["year"],
        Label = "Population",
        Source = null,
        Updated = null,
        Dimension = new Dictionary<string, Dimension>
        {
            ["year"] = new()
            {
                Label = "Year",
                Category = new Category
                {
                    Index = ["2020", "2025"],
                    Label = new Dictionary<string, string> { ["2020"] = "2020", ["2025"] = "2025" },
                    Unit = new Dictionary<string, Unit>
                    {
                        ["2020"] = new() { Label = "persons", Symbol = null, Position = null, Decimals = 0 }
                    }
                }
            }
        },
        Value = [null, 1],
        Size = [2]
    };

    private sealed record CapturedRequest(
        string? JsonRpcMethod,
        string? BodyProtocolVersion,
        string? ProtocolVersionHeader,
        string? MethodHeader);

    private sealed class CapturingHttpMessageHandler(HttpMessageHandler innerHandler) : DelegatingHandler(innerHandler)
    {
        private readonly ConcurrentQueue<CapturedRequest> _requests = new();

        public IReadOnlyCollection<CapturedRequest> Requests => _requests.ToArray();

        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            string body = request.Content is null
                ? string.Empty
                : await request.Content.ReadAsStringAsync(cancellationToken);
            JsonObject? json = string.IsNullOrEmpty(body) ? null : JsonNode.Parse(body)?.AsObject();
            string? method = json?["method"]?.GetValue<string>();
            string? bodyProtocolVersion = json?["params"]?["protocolVersion"]?.GetValue<string>()
                ?? json?["params"]?["_meta"]?["io.modelcontextprotocol/protocolVersion"]?.GetValue<string>();

            _requests.Enqueue(new(
                method,
                bodyProtocolVersion,
                GetHeaderValue(request.Headers, "MCP-Protocol-Version"),
                GetHeaderValue(request.Headers, "Mcp-Method")));

            return await base.SendAsync(request, cancellationToken);
        }

        private static string? GetHeaderValue(HttpHeaders headers, string name) =>
            headers.TryGetValues(name, out IEnumerable<string>? values) ? values.SingleOrDefault() : null;
    }

    private sealed class CapturingLoggerProvider : ILoggerProvider
    {
        private readonly ConcurrentQueue<string> _entries = new();
        private readonly LoggerExternalScopeProvider _scopeProvider = new();

        public IReadOnlyCollection<string> Entries => _entries.ToArray();

        public ILogger CreateLogger(string categoryName) => new CapturingLogger(_entries, _scopeProvider);

        public void Dispose()
        {
        }

        private sealed class CapturingLogger(
            ConcurrentQueue<string> entries,
            LoggerExternalScopeProvider scopeProvider) : ILogger
        {
            public IDisposable? BeginScope<TState>(TState state) where TState : notnull => scopeProvider.Push(state);

            public bool IsEnabled(LogLevel logLevel) => true;

            public void Log<TState>(
                LogLevel logLevel,
                EventId eventId,
                TState state,
                Exception? exception,
                Func<TState, Exception?, string> formatter)
            {
                List<string> scopes = [];
                scopeProvider.ForEachScope(
                    static (scope, scopeValues) => scopeValues.Add(FormatScope(scope)),
                    scopes);
                entries.Enqueue($"{formatter(state, exception)} {exception} {string.Join(" ", scopes)}");
            }

            private static string FormatScope(object? scope) =>
                scope is IEnumerable<KeyValuePair<string, object?>> values
                    ? string.Join(" ", values.Select(value => $"{value.Key}={value.Value}"))
                    : scope?.ToString() ?? string.Empty;
        }
    }
}
