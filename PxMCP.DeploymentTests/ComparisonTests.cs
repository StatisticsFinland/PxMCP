using System.Text.Json;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;
using PxMCP.DeploymentTests.Support;

namespace PxMCP.DeploymentTests;

/// <summary>
/// Verifies that PxMCP returns the same cells as the PX API for identical queries. The PX API used for the
/// comparison is given by <c>PXAPI_BASE_URL</c> and must be the one the tested PxMCP uses.
/// </summary>
[TestFixture]
[Category("T1b")]
public class ComparisonTests : DeploymentFixture
{
    private const string Database = "StatFin";
    private const string Language = "fi";
    private const int MaxReportedDifferences = 10;

    private readonly Dictionary<string, List<(string Id, string? Role)>> _dimensions = new(StringComparer.Ordinal);
    private PxApiDirectClient? _pxApi;

    /// <summary>
    /// Disposes the direct PX API client.
    /// </summary>
    [OneTimeTearDown]
    public void ComparisonOneTimeTearDown()
    {
        _pxApi?.Dispose();
    }

    /// <summary>
    /// T1b-09-a: Verifies cells match the PX API when the requested code order differs from the response order.
    /// </summary>
    [Test]
    public async Task GetData_WithRequestOrderDifferingFromResponse_MatchesPxApi()
    {
        const string table = "11ra";
        string geography = await GetDimensionIdAsync(table, role: "geo");
        string metric = await GetDimensionIdAsync(table, role: "metric");
        string time = await GetDimensionIdAsync(table, role: "time");

        IReadOnlyDictionary<string, JsonStatCell> cells = await AssertMatchesPxApiAsync(table, new()
        {
            [geography] = Code("KU837", "KU091"),
            [metric] = Code("vaerak-vaesto"),
            [time] = Code("2020", "2019")
        });

        Assert.That(cells, Has.Count.EqualTo(4));
    }

    /// <summary>
    /// T1b-09-b: Verifies a permanently missing value (life expectancy 1966) and its status match the PX API,
    /// and that the response contains exactly one null value with a status.
    /// </summary>
    [Test]
    public async Task GetData_MissingValue_MatchesPxApi()
    {
        const string table = "12am";
        string time = await GetDimensionIdAsync(table, role: "time");
        string sex = await GetDimensionIdAsync(table, idPrefix: "sukupuoli_");
        string metric = await GetDimensionIdAsync(table, role: "metric");

        IReadOnlyDictionary<string, JsonStatCell> cells = await AssertMatchesPxApiAsync(table, new()
        {
            [time] = Code("1966", "1971"),
            [sex] = Code("SSS"),
            [metric] = Code("eodote_0")
        });

        using (Assert.EnterMultipleScope())
        {
            Assert.That(cells, Has.Count.EqualTo(2));
            Assert.That(cells.Values.Count(cell => cell.Value is null && cell.Status is not null), Is.EqualTo(1),
                "The PX API response must contain one missing value with a status.");
        }
    }

    /// <summary>
    /// T1b-09-c: Verifies a large wildcard query matches the PX API.
    /// </summary>
    [Test]
    public async Task GetData_WithAllAreas_MatchesPxApi()
    {
        const string table = "11ra";
        string geography = await GetDimensionIdAsync(table, role: "geo");
        string metric = await GetDimensionIdAsync(table, role: "metric");
        string time = await GetDimensionIdAsync(table, role: "time");

        IReadOnlyDictionary<string, JsonStatCell> cells = await AssertMatchesPxApiAsync(table, new()
        {
            [geography] = Code("*"),
            [metric] = Code("vaerak-vaesto"),
            [time] = Last(2)
        });

        Assert.That(cells.Count, Is.GreaterThan(500));
    }

    /// <summary>
    /// T1b-09-d: Verifies a From filter on a table with three-year periods matches the PX API.
    /// </summary>
    [Test]
    public async Task GetData_WithFromFilterOnLifeExpectancyTable_MatchesPxApi()
    {
        const string table = "12an";
        string area = await GetDimensionIdAsync(table, idPrefix: "alue_");
        string sex = await GetDimensionIdAsync(table, idPrefix: "sukupuoli_");
        string time = await GetDimensionIdAsync(table, role: "time");

        IReadOnlyDictionary<string, JsonStatCell> cells = await AssertMatchesPxApiAsync(table, new()
        {
            [area] = Code("SSS"),
            [sex] = Code("2"),
            [time] = From("2000")
        });

        Assert.That(cells.Count, Is.GreaterThan(1));
    }

    /// <summary>
    /// T1b-09-e: Verifies a query whose dimension order differs from the table's order matches the PX API.
    /// </summary>
    [Test]
    public async Task GetData_WithDifferentDimensionOrder_MatchesPxApi()
    {
        const string table = "12am";
        string time = await GetDimensionIdAsync(table, role: "time");
        string sex = await GetDimensionIdAsync(table, idPrefix: "sukupuoli_");
        string metric = await GetDimensionIdAsync(table, role: "metric");

        IReadOnlyDictionary<string, JsonStatCell> cells = await AssertMatchesPxApiAsync(table, new()
        {
            [time] = Code("2000", "2025"),
            [sex] = Code("2"),
            [metric] = Code("eodote_0")
        });

        Assert.That(cells, Has.Count.EqualTo(2));
    }

    private async Task<IReadOnlyDictionary<string, JsonStatCell>> AssertMatchesPxApiAsync(
        string table, Dictionary<string, object?> filters)
    {
        McpClient client = await GetClientAsync();
        McpClientTool tool = await GetToolAsync(client, "get_data");
        CallToolResult result = await CallToolAsync(client, "get_data", new()
        {
            ["database"] = Database,
            ["table"] = table,
            ["filters"] = filters,
            ["lang"] = Language
        });
        SchemaAssert.MatchesOutputSchema(tool.ProtocolTool, result);

        JsonElement pxApiResponse = await PostToPxApiAsync(table, filters);
        Dictionary<string, JsonStatCell> expected = JsonStatCoordinates.Read(pxApiResponse);
        Dictionary<string, JsonStatCell> actual = JsonStatCoordinates.Read(result.StructuredContent!.Value);
        IReadOnlyList<string> differences = JsonStatCoordinates.Compare(expected, actual);

        Assert.That(expected, Is.Not.Empty, "The PX API response must contain cells.");
        Assert.That(differences.Take(MaxReportedDifferences).ToArray(), Is.Empty,
            $"PxMCP and the PX API must return identical coordinates, values and statuses ({differences.Count} differences).");
        return expected;
    }

    private async Task<JsonElement> PostToPxApiAsync(string table, Dictionary<string, object?> filters)
    {
        _pxApi ??= new();
        try
        {
            return await _pxApi.PostDataAsync(Database, table, filters, Language);
        }
        catch (Exception exception) when (exception is HttpRequestException or TaskCanceledException)
        {
            Assert.Fail($"Direct PX API request failed ({DescribeException(exception)}).");
            throw;
        }
    }

    private async Task<string> GetDimensionIdAsync(string table, string? role = null, string? idPrefix = null)
    {
        if (!_dimensions.TryGetValue(table, out List<(string Id, string? Role)>? dimensions))
        {
            McpClient client = await GetClientAsync();
            McpClientTool tool = await GetToolAsync(client, "get_head_metadata");
            CallToolResult result = await CallToolAsync(client, "get_head_metadata", new()
            {
                ["database"] = Database,
                ["table"] = table
            });
            SchemaAssert.MatchesOutputSchema(tool.ProtocolTool, result);

            dimensions = [];
            foreach (JsonElement dimension in result.StructuredContent!.Value.GetProperty("dimensions").EnumerateArray())
            {
                dimensions.Add((dimension.GetProperty("id").GetString()!, dimension.GetProperty("role").GetString()));
            }

            _dimensions.Add(table, dimensions);
        }

        // Some tables give their area dimension no geo role, so those are found by id prefix instead.
        string[] matches = dimensions
            .Where(dimension => (role is null || dimension.Role == role)
                && (idPrefix is null || dimension.Id.StartsWith(idPrefix, StringComparison.Ordinal)))
            .Select(dimension => dimension.Id)
            .ToArray();
        Assert.That(matches, Has.Length.EqualTo(1),
            $"Table '{table}' must have exactly one dimension matching role '{role}' and prefix '{idPrefix}'.");
        return matches[0];
    }

    private static async Task<McpClientTool> GetToolAsync(McpClient client, string name)
    {
        IList<McpClientTool> tools = await client.ListToolsAsync();
        McpClientTool? tool = tools.SingleOrDefault(candidate => candidate.Name == name);
        Assert.That(tool, Is.Not.Null, $"Tool '{name}' must be advertised by the server.");
        return tool!;
    }

    private static Dictionary<string, object?> Code(params string[] values)
    {
        return new()
        {
            ["type"] = "Code",
            ["query"] = values
        };
    }

    private static Dictionary<string, object?> From(string value)
    {
        return new()
        {
            ["type"] = "From",
            ["query"] = value
        };
    }

    private static Dictionary<string, object?> Last(int count)
    {
        return new()
        {
            ["type"] = "Last",
            ["query"] = count
        };
    }
}
