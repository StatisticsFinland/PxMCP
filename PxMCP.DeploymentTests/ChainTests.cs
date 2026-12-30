using System.Text.Json;
using ModelContextProtocol.Client;
using PxMCP.DeploymentTests.Support;

namespace PxMCP.DeploymentTests;

/// <summary>
/// Verifies complete search-to-data workflows against the configured PxMCP endpoint.
/// </summary>
[TestFixture]
[Category("T1b")]
public class ChainTests : DeploymentFixture
{
    private const int CandidatePageSize = 5;

    /// <summary>
    /// T1b-08-a: Verifies the first population search result can be queried as a single-cell selection.
    /// </summary>
    [Test]
    public async Task SearchToData_WithFirstResult_ReturnsOneValue()
    {
        McpClient client = await GetClientAsync();
        JsonElement searchResult = await SearchAsync(client, "v\u00e4est\u00f6", 1);
        JsonElement results = searchResult.GetProperty("results");
        Assert.That(results.GetArrayLength(), Is.GreaterThan(0),
            "The population search must return at least one table.");

        JsonElement firstResult = results[0];
        string database = firstResult.GetProperty("database").GetProperty("id").GetString()!;
        string table = firstResult.GetProperty("table").GetProperty("tableId").GetString()!;
        JsonElement headMetadata = await GetHeadMetadataAsync(client, database, table);
        JsonElement dimensions = headMetadata.GetProperty("dimensions");
        Dictionary<string, object?> filters = [];

        foreach (JsonElement dimension in dimensions.EnumerateArray())
        {
            string dimensionId = dimension.GetProperty("id").GetString()!;
            filters.Add(dimensionId, LastOne());
        }

        JsonElement validation = await ValidateQueryAsync(client, database, table, filters);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(validation.GetProperty("isValid").GetBoolean(), Is.True);
            Assert.That(validation.GetProperty("selectedCellCount").GetInt64(), Is.EqualTo(1));
        }

        JsonElement data = await GetDataAsync(client, database, table, filters);
        Assert.That(data.GetProperty("value").GetArrayLength(), Is.EqualTo(1));
    }

    /// <summary>
    /// T1b-08-b: Verifies a metadata-derived Tampere population query for 2020 returns 241009.
    /// </summary>
    [Test]
    public async Task SearchToData_ForTampereIn2020_ReturnsPopulation()
    {
        McpClient client = await GetClientAsync();
        JsonElement searchResult = await SearchAsync(client, "tunnuslukuja v\u00e4est\u00f6st\u00e4", CandidatePageSize);
        string? selectedDatabase = null;
        string? selectedTable = null;
        string? geographyDimension = null;
        string? metricDimension = null;
        string? timeDimension = null;
        string? tampereCode = null;
        string? populationCode = null;
        string? yearCode = null;

        foreach (JsonElement result in searchResult.GetProperty("results").EnumerateArray())
        {
            string candidateDatabase = result.GetProperty("database").GetProperty("id").GetString()!;
            string candidateTable = result.GetProperty("table").GetProperty("tableId").GetString()!;
            JsonElement metadata = await GetHeadMetadataAsync(client, candidateDatabase, candidateTable);
            JsonElement dimensions = metadata.GetProperty("dimensions");
            JsonElement? geography = GetDimensionByRole(dimensions, "geo");
            JsonElement? metric = GetDimensionByRole(dimensions, "metric");
            JsonElement? time = GetDimensionByRole(dimensions, "time");

            if (geography is null || metric is null || time is null)
                continue;

            string candidateMetricDimension = metric.Value.GetProperty("id").GetString()!;
            string? candidatePopulationCode = await FindDimensionValueCodeAsync(
                client, candidateDatabase, candidateTable, candidateMetricDimension, "V\u00e4est\u00f6 31.12.");
            if (candidatePopulationCode is null)
                continue;

            string candidateGeographyDimension = geography.Value.GetProperty("id").GetString()!;
            string? candidateTampereCode = await FindDimensionValueCodeAsync(
                client, candidateDatabase, candidateTable, candidateGeographyDimension, "Tampere");
            if (candidateTampereCode is null)
                continue;

            string candidateTimeDimension = time.Value.GetProperty("id").GetString()!;
            string? candidateYearCode = await FindDimensionValueCodeAsync(
                client, candidateDatabase, candidateTable, candidateTimeDimension, "2020");
            if (candidateYearCode is null)
                continue;

            selectedDatabase = candidateDatabase;
            selectedTable = candidateTable;
            geographyDimension = candidateGeographyDimension;
            metricDimension = candidateMetricDimension;
            timeDimension = candidateTimeDimension;
            populationCode = candidatePopulationCode;
            tampereCode = candidateTampereCode;
            yearCode = candidateYearCode;
            break;
        }

        Assert.That(selectedDatabase, Is.Not.Null,
            $"None of the first {CandidatePageSize} search results has a table with Tampere, \"V\u00e4est\u00f6 31.12.\", and 2020.");

        Dictionary<string, object?> filters = new()
        {
            [geographyDimension!] = Code(tampereCode!),
            [metricDimension!] = Code(populationCode!),
            [timeDimension!] = Code(yearCode!)
        };
        JsonElement validation = await ValidateQueryAsync(
            client, selectedDatabase!, selectedTable!, filters);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(validation.GetProperty("isValid").GetBoolean(), Is.True);
            Assert.That(validation.GetProperty("selectedCellCount").GetInt64(), Is.EqualTo(1));
        }

        JsonElement data = await GetDataAsync(client, selectedDatabase!, selectedTable!, filters);
        JsonElement values = data.GetProperty("value");

        using (Assert.EnterMultipleScope())
        {
            Assert.That(values.GetArrayLength(), Is.EqualTo(1));
            Assert.That(values[0].GetDouble(), Is.EqualTo(241009));
        }
    }

    private static async Task<JsonElement> SearchAsync(McpClient client, string query, int pageSize)
    {
        return await CallSuccessfulToolAsync(client, "search", new Dictionary<string, object?>
        {
            ["query"] = query,
            ["pageSize"] = pageSize
        });
    }

    private static async Task<JsonElement> GetHeadMetadataAsync(
        McpClient client, string database, string table)
    {
        return await CallSuccessfulToolAsync(client, "get_head_metadata", new Dictionary<string, object?>
        {
            ["database"] = database,
            ["table"] = table
        });
    }

    private static async Task<JsonElement> GetDimensionValuesAsync(
        McpClient client, string database, string table, string dimension)
    {
        return await CallSuccessfulToolAsync(client, "get_dimension_values", new Dictionary<string, object?>
        {
            ["database"] = database,
            ["table"] = table,
            ["dimension"] = dimension
        });
    }

    private static async Task<JsonElement> ValidateQueryAsync(
        McpClient client,
        string database,
        string table,
        Dictionary<string, object?> filters)
    {
        return await CallSuccessfulToolAsync(client, "validate_query", new Dictionary<string, object?>
        {
            ["database"] = database,
            ["table"] = table,
            ["filters"] = filters
        });
    }

    private static async Task<JsonElement> GetDataAsync(
        McpClient client,
        string database,
        string table,
        Dictionary<string, object?> filters)
    {
        return await CallSuccessfulToolAsync(client, "get_data", new Dictionary<string, object?>
        {
            ["database"] = database,
            ["table"] = table,
            ["filters"] = filters
        });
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

    private static JsonElement? GetDimensionByRole(JsonElement dimensions, string role)
    {
        foreach (JsonElement dimension in dimensions.EnumerateArray())
        {
            if (dimension.GetProperty("role").GetString() == role)
                return dimension;
        }

        return null;
    }

    private static async Task<string?> FindDimensionValueCodeAsync(
        McpClient client, string database, string table, string dimension, string label)
    {
        JsonElement dimensionValues = await GetDimensionValuesAsync(client, database, table, dimension);

        foreach (JsonProperty value in dimensionValues.GetProperty("values").EnumerateObject())
        {
            if (string.Equals(value.Value.GetString(), label, StringComparison.Ordinal))
                return value.Name;
        }

        return null;
    }

    private static Dictionary<string, object?> Code(string value)
    {
        return new()
        {
            ["type"] = "Code",
            ["query"] = new[] { value }
        };
    }

    private static Dictionary<string, object?> LastOne()
    {
        return new()
        {
            ["type"] = "Last",
            ["query"] = 1
        };
    }
}
