using System.Text.Json;
using ModelContextProtocol.Client;
using PxMCP.DeploymentTests.Support;

namespace PxMCP.DeploymentTests;

/// <summary>
/// Verifies table metadata and dimension values against the configured PxMCP endpoint.
/// </summary>
[TestFixture]
[Category("T1b")]
public class MetadataTests : DeploymentFixture
{
    private const string Database = "StatFin";
    private const string Table = "11ra";

    /// <summary>
    /// T1b-05-a: Verifies the head metadata has exactly one geographic, one metric, and one time dimension,
    /// with non-empty geographic and metric values and at least 36 time values.
    /// </summary>
    [Test]
    public async Task GetHeadMetadata_ReturnsGeoMetricAndTimeDimensions()
    {
        McpClient client = await GetClientAsync();
        JsonElement content = await CallSuccessfulToolAsync(client, "get_head_metadata", new Dictionary<string, object?>
        {
            ["database"] = Database,
            ["table"] = Table
        });

        JsonElement dimensions = content.GetProperty("dimensions");

        using (Assert.EnterMultipleScope())
        {
            Assert.That(dimensions.GetArrayLength(), Is.EqualTo(3));
            Assert.That(CountDimensionsByRole(dimensions, "geo"), Is.EqualTo(1));
            Assert.That(CountDimensionsByRole(dimensions, "metric"), Is.EqualTo(1));
            Assert.That(CountDimensionsByRole(dimensions, "time"), Is.EqualTo(1));
        }

        JsonElement geography = GetDimensionByRole(dimensions, "geo");
        JsonElement metric = GetDimensionByRole(dimensions, "metric");
        JsonElement time = GetDimensionByRole(dimensions, "time");

        using (Assert.EnterMultipleScope())
        {
            Assert.That(geography.GetProperty("valueCount").GetInt32(), Is.GreaterThan(0));
            Assert.That(metric.GetProperty("valueCount").GetInt32(), Is.GreaterThan(0));
            Assert.That(time.GetProperty("valueCount").GetInt32(), Is.GreaterThanOrEqualTo(36));
        }
    }

    /// <summary>
    /// T1b-05-b: Verifies the geographic dimension returns as many values as the head metadata reports, including Tampere and Helsinki.
    /// </summary>
    [Test]
    public async Task GetDimensionValues_WithAreaDimension_ReturnsAllValues()
    {
        McpClient client = await GetClientAsync();
        JsonElement headMetadata = await CallSuccessfulToolAsync(client, "get_head_metadata", new Dictionary<string, object?>
        {
            ["database"] = Database,
            ["table"] = Table
        });
        JsonElement areaDimension = GetDimensionByRole(headMetadata.GetProperty("dimensions"), "geo");
        string dimensionId = areaDimension.GetProperty("id").GetString()!;

        JsonElement content = await CallSuccessfulToolAsync(client, "get_dimension_values", new Dictionary<string, object?>
        {
            ["database"] = Database,
            ["table"] = Table,
            ["dimension"] = dimensionId
        });
        JsonElement values = content.GetProperty("values");
        string tampereLabel = values.GetProperty("KU837").GetString()!;
        string helsinkiLabel = values.GetProperty("KU091").GetString()!;

        using (Assert.EnterMultipleScope())
        {
            Assert.That(content.GetProperty("valueCount").GetInt32(),
                Is.EqualTo(areaDimension.GetProperty("valueCount").GetInt32()));
            Assert.That(values.EnumerateObject().Count(),
                Is.EqualTo(areaDimension.GetProperty("valueCount").GetInt32()));
            Assert.That(tampereLabel, Does.Contain("Tampere"));
            Assert.That(helsinkiLabel, Does.Contain("Helsinki"));
        }
    }

    /// <summary>
    /// T1b-05-c: Verifies the metric dimension includes the population and dependency-ratio indicators.
    /// </summary>
    [Test]
    public async Task GetDimensionValues_WithMetricDimension_ContainsPopulationIndicators()
    {
        McpClient client = await GetClientAsync();
        JsonElement headMetadata = await CallSuccessfulToolAsync(client, "get_head_metadata", new Dictionary<string, object?>
        {
            ["database"] = Database,
            ["table"] = Table
        });
        JsonElement metricDimension = GetDimensionByRole(headMetadata.GetProperty("dimensions"), "metric");
        string dimensionId = metricDimension.GetProperty("id").GetString()!;

        JsonElement content = await CallSuccessfulToolAsync(client, "get_dimension_values", new Dictionary<string, object?>
        {
            ["database"] = Database,
            ["table"] = Table,
            ["dimension"] = dimensionId
        });
        string[] valueCodes = content.GetProperty("values")
            .EnumerateObject()
            .Select(value => value.Name)
            .ToArray();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(valueCodes, Does.Contain("vaerak-vaesto"));
            Assert.That(valueCodes, Does.Contain("vaerak-tal_huoltos"));
        }
    }

    /// <summary>
    /// T1b-05-d: Verifies English table metadata returns JSON-stat2 with a population title.
    /// </summary>
    [Test]
    public async Task GetTableMetadata_WithEnglishLanguage_ReturnsJsonStat2()
    {
        McpClient client = await GetClientAsync();
        JsonElement content = await CallSuccessfulToolAsync(client, "get_table_metadata", new Dictionary<string, object?>
        {
            ["database"] = Database,
            ["table"] = Table,
            ["lang"] = "en"
        });
        string title = content.GetProperty("label").GetString()!;

        using (Assert.EnterMultipleScope())
        {
            Assert.That(content.GetProperty("version").GetString(), Is.EqualTo("2.0"));
            Assert.That(content.GetProperty("class").GetString(), Is.EqualTo("dataset"));
            Assert.That(title, Does.Contain("population").IgnoreCase);
        }
    }

    /// <summary>
    /// T1b-05-e: Verifies head and full metadata report the same dimensions and value counts.
    /// </summary>
    [Test]
    public async Task Metadata_WithSameTable_ReturnsConsistentDimensionsAndValueCounts()
    {
        McpClient client = await GetClientAsync();
        JsonElement headMetadata = await CallSuccessfulToolAsync(client, "get_head_metadata", new Dictionary<string, object?>
        {
            ["database"] = Database,
            ["table"] = Table
        });
        JsonElement tableMetadata = await CallSuccessfulToolAsync(client, "get_table_metadata", new Dictionary<string, object?>
        {
            ["database"] = Database,
            ["table"] = Table
        });
        JsonElement[] headDimensions = headMetadata.GetProperty("dimensions").EnumerateArray().ToArray();
        string[] headDimensionIds = headDimensions
            .Select(dimension => dimension.GetProperty("id").GetString()!)
            .ToArray();
        string[] tableDimensionIds = tableMetadata.GetProperty("id")
            .EnumerateArray()
            .Select(dimension => dimension.GetString()!)
            .ToArray();

        Assert.That(tableDimensionIds, Is.EquivalentTo(headDimensionIds));

        foreach (JsonElement headDimension in headDimensions)
        {
            string dimensionId = headDimension.GetProperty("id").GetString()!;
            int tableValueCount = tableMetadata.GetProperty("dimension")
                .GetProperty(dimensionId)
                .GetProperty("category")
                .GetProperty("index")
                .GetArrayLength();

            Assert.That(tableValueCount, Is.EqualTo(headDimension.GetProperty("valueCount").GetInt32()),
                $"Dimension '{dimensionId}' must report the same value count in both metadata tools.");
        }
    }

    /// <summary>
    /// T1b-05-f: Verifies an unknown dimension returns a tool error.
    /// </summary>
    [Test]
    public async Task GetDimensionValues_WithUnknownDimension_ReturnsToolError()
    {
        McpClient client = await GetClientAsync();
        ModelContextProtocol.Protocol.CallToolResult result = await CallToolAsync(
            client,
            "get_dimension_values",
            new Dictionary<string, object?>
            {
                ["database"] = Database,
                ["table"] = Table,
                ["dimension"] = "kunta"
            });

        ToolErrorAssert.GetExpectedErrorText(result);
    }

    /// <summary>
    /// T1b-05-g: Verifies an unknown table returns a tool error.
    /// </summary>
    [Test]
    public async Task GetHeadMetadata_WithUnknownTable_ReturnsToolError()
    {
        McpClient client = await GetClientAsync();
        ModelContextProtocol.Protocol.CallToolResult result = await CallToolAsync(
            client,
            "get_head_metadata",
            new Dictionary<string, object?>
            {
                ["database"] = Database,
                ["table"] = "eiole"
            });

        ToolErrorAssert.GetExpectedErrorText(result);
    }

    private static int CountDimensionsByRole(JsonElement dimensions, string role)
    {
        return dimensions.EnumerateArray()
            .Count(dimension => dimension.GetProperty("role").GetString() == role);
    }

    private static JsonElement GetDimensionByRole(JsonElement dimensions, string role)
    {
        return dimensions.EnumerateArray()
            .Single(dimension => dimension.GetProperty("role").GetString() == role);
    }

    private static async Task<JsonElement> CallSuccessfulToolAsync(
        McpClient client, string toolName, Dictionary<string, object?> arguments)
    {
        IList<McpClientTool> tools = await client.ListToolsAsync();
        McpClientTool? tool = tools.SingleOrDefault(candidate => candidate.Name == toolName);
        Assert.That(tool, Is.Not.Null, $"Tool '{toolName}' must be advertised by the server.");

        ModelContextProtocol.Protocol.CallToolResult result = await CallToolAsync(client, toolName, arguments);
        SchemaAssert.MatchesOutputSchema(tool!.ProtocolTool, result);
        return result.StructuredContent!.Value;
    }
}
