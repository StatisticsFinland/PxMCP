using System.Globalization;
using System.Text.Json;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;
using PxMCP.DeploymentTests.Support;

namespace PxMCP.DeploymentTests;

/// <summary>
/// Verifies data queries against the configured PxMCP endpoint.
/// </summary>
[TestFixture]
[Category("T1b")]
public class DataTests : DeploymentFixture
{
    private const string Database = "StatFin";
    private const string Table = "11ra";

    /// <summary>
    /// T1b-07-a: Verifies a one-cell data query returns the expected population value.
    /// </summary>
    [Test]
    public async Task GetData_SingleValue_ReturnsExpectedValue()
    {
        Dictionary<string, string> dimensions = await GetDimensionIdsByRoleAsync();
        JsonElement result = await GetDataAsync(new Dictionary<string, object?>
        {
            [dimensions["geo"]] = Code("KU837"),
            [dimensions["metric"]] = Code("vaerak-vaesto"),
            [dimensions["time"]] = Code("2020")
        });
        JsonElement values = result.GetProperty("value");

        using (Assert.EnterMultipleScope())
        {
            Assert.That(values.GetArrayLength(), Is.EqualTo(1));
            Assert.That(values[0].GetDouble(), Is.EqualTo(241009));
        }
    }

    /// <summary>
    /// T1b-07-b: Verifies a From filter returns the expected values through the last closed year.
    /// </summary>
    [Test]
    public async Task GetData_WithFromFilter_ReturnsExpectedValues()
    {
        Dictionary<string, string> dimensions = await GetDimensionIdsByRoleAsync();
        string timeDimension = dimensions["time"];
        JsonElement result = await GetDataAsync(new Dictionary<string, object?>
        {
            [dimensions["geo"]] = Code("KU837"),
            [dimensions["metric"]] = Code("vaerak-vaesto"),
            [timeDimension] = From("2022")
        });
        Dictionary<string, double> expectedValues = new()
        {
            ["2022"] = 249009,
            ["2023"] = 255050,
            ["2024"] = 260180,
            ["2025"] = 263337
        };

        using (Assert.EnterMultipleScope())
        {
            foreach (KeyValuePair<string, double> expected in expectedValues)
            {
                int valueIndex = GetValueIndex(result, timeDimension, expected.Key);
                Assert.That(result.GetProperty("value")[valueIndex].GetDouble(), Is.EqualTo(expected.Value),
                    $"The population value for {expected.Key} must match.");
            }
        }
    }

    /// <summary>
    /// T1b-07-c: Verifies omitting filters returns a nonempty default data selection.
    /// </summary>
    [Test]
    public async Task GetData_WithoutFilters_ReturnsDefaultSelection()
    {
        JsonElement result = await GetDataAsync();

        Assert.That(result.GetProperty("value").GetArrayLength(), Is.GreaterThan(0));
    }

    /// <summary>
    /// T1b-07-d: Verifies a permanently missing value in the life expectancy table (1966) remains null
    /// and carries a status description, while the value for 1971 is returned.
    /// </summary>
    [Test]
    public async Task GetData_MissingValue_ReturnsNullWithStatus()
    {
        const string table = "12am";
        Dictionary<string, string> dimensions = await GetDimensionIdsByRoleAsync(table);
        string timeDimension = dimensions["time"];
        JsonElement result = await GetDataAsync(new Dictionary<string, object?>
        {
            [timeDimension] = Code("1966", "1971"),
            [dimensions["other"]] = Code("SSS"),
            [dimensions["metric"]] = Code("eodote_0")
        }, table);
        JsonElement values = result.GetProperty("value");
        int value1966Index = GetValueIndex(result, timeDimension, "1966");
        int value1971Index = GetValueIndex(result, timeDimension, "1971");
        JsonElement status = result.GetProperty("status")
            .GetProperty(value1966Index.ToString(CultureInfo.InvariantCulture));
        string statusCode = status.GetString()!;
        JsonElement description = result.GetProperty("extension")
            .GetProperty("missingValueDescriptions")
            .GetProperty(statusCode);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(values.GetArrayLength(), Is.EqualTo(2));
            Assert.That(values[value1966Index].ValueKind, Is.EqualTo(JsonValueKind.Null));
            Assert.That(values[value1971Index].GetDouble(), Is.EqualTo(70.08));
            Assert.That(string.IsNullOrWhiteSpace(description.GetString()), Is.False);
        }
    }

    /// <summary>
    /// T1b-07-e: Verifies a partial wildcard returns one value for every matching geographic code.
    /// </summary>
    [Test]
    public async Task GetData_WithPartialWildcard_ReturnsMatchingAreas()
    {
        Dictionary<string, string> dimensions = await GetDimensionIdsByRoleAsync();
        JsonElement dimensionValues = await CallSuccessfulToolAsync("get_dimension_values", new Dictionary<string, object?>
        {
            ["database"] = Database,
            ["table"] = Table,
            ["dimension"] = dimensions["geo"]
        });
        int matchingAreaCount = dimensionValues.GetProperty("values")
            .EnumerateObject()
            .Count(value => value.Name.StartsWith("KU", StringComparison.Ordinal));
        JsonElement result = await GetDataAsync(new Dictionary<string, object?>
        {
            [dimensions["geo"]] = Code("KU*"),
            [dimensions["metric"]] = Code("vaerak-vaesto"),
            [dimensions["time"]] = Code("2025")
        });

        Assert.That(result.GetProperty("value").GetArrayLength(), Is.EqualTo(matchingAreaCount));
    }

    /// <summary>
    /// T1b-07-f: Verifies a full wildcard query exceeding the PX API limit returns a tool error.
    /// </summary>
    [Test]
    public async Task GetData_TooManyCells_ReturnsToolErrorWithLimit()
    {
        JsonElement headMetadata = await GetHeadMetadataAsync();
        Dictionary<string, object?> filters = [];
        foreach (JsonElement dimension in headMetadata.GetProperty("dimensions").EnumerateArray())
        {
            string dimensionId = dimension.GetProperty("id").GetString()!;
            filters.Add(dimensionId, Code("*"));
        }

        CallToolResult result = await CallDataToolAsync(filters);
        string text = ToolErrorAssert.GetExpectedErrorText(result);
        bool identifiesLimit = text.Contains("413", StringComparison.Ordinal)
            || text.Contains("50000", StringComparison.Ordinal);

        Assert.That(identifiesLimit, Is.True, "The tool error must identify the request or cell limit.");
    }

    /// <summary>
    /// T1b-07-g: Verifies querying an unknown table returns a tool error.
    /// </summary>
    [Test]
    public async Task GetData_WithUnknownTable_ReturnsToolError()
    {
        CallToolResult result = await CallDataToolAsync(table: "eiole");

        ToolErrorAssert.GetExpectedErrorText(result);
    }

    /// <summary>
    /// T1b-07-h: Verifies an unknown code returns a tool error that identifies the code.
    /// </summary>
    [Test]
    public async Task GetData_WithUnknownCode_ReturnsToolErrorWithCode()
    {
        Dictionary<string, string> dimensions = await GetDimensionIdsByRoleAsync();
        CallToolResult result = await CallDataToolAsync(new Dictionary<string, object?>
        {
            [dimensions["geo"]] = Code("KU999"),
            [dimensions["metric"]] = Code("vaerak-vaesto"),
            [dimensions["time"]] = Code("2020")
        });
        string text = ToolErrorAssert.GetExpectedErrorText(result);

        Assert.That(text.Contains("KU999", StringComparison.Ordinal), Is.True,
            "The tool error must identify the unknown code.");
    }

    private async Task<Dictionary<string, string>> GetDimensionIdsByRoleAsync(string table = Table)
    {
        JsonElement headMetadata = await GetHeadMetadataAsync(table);
        return headMetadata.GetProperty("dimensions")
            .EnumerateArray()
            .ToDictionary(
                dimension => dimension.GetProperty("role").GetString()!,
                dimension => dimension.GetProperty("id").GetString()!,
                StringComparer.Ordinal);
    }

    private async Task<JsonElement> GetHeadMetadataAsync(string table = Table)
    {
        return await CallSuccessfulToolAsync("get_head_metadata", new Dictionary<string, object?>
        {
            ["database"] = Database,
            ["table"] = table
        });
    }

    private async Task<JsonElement> GetDataAsync(Dictionary<string, object?>? filters = null, string table = Table)
    {
        McpClient client = await GetClientAsync();
        McpClientTool tool = await GetToolAsync(client, "get_data");
        CallToolResult result = await CallDataToolAsync(filters, table);
        SchemaAssert.MatchesOutputSchema(tool.ProtocolTool, result);
        return result.StructuredContent!.Value;
    }

    private async Task<CallToolResult> CallDataToolAsync(
        Dictionary<string, object?>? filters = null,
        string table = Table)
    {
        Dictionary<string, object?> arguments = new()
        {
            ["database"] = Database,
            ["table"] = table
        };
        if (filters is not null)
            arguments.Add("filters", filters);

        McpClient client = await GetClientAsync();
        return await CallToolAsync(client, "get_data", arguments);
    }

    private async Task<JsonElement> CallSuccessfulToolAsync(
        string toolName, Dictionary<string, object?> arguments)
    {
        McpClient client = await GetClientAsync();
        McpClientTool tool = await GetToolAsync(client, toolName);
        CallToolResult result = await CallToolAsync(client, toolName, arguments);
        SchemaAssert.MatchesOutputSchema(tool.ProtocolTool, result);
        return result.StructuredContent!.Value;
    }

    private static async Task<McpClientTool> GetToolAsync(McpClient client, string name)
    {
        IList<McpClientTool> tools = await client.ListToolsAsync();
        McpClientTool? tool = tools.SingleOrDefault(candidate => candidate.Name == name);
        Assert.That(tool, Is.Not.Null, $"Tool '{name}' must be advertised by the server.");
        return tool!;
    }

    private static int GetValueIndex(JsonElement data, string dimensionId, string code)
    {
        JsonElement ids = data.GetProperty("id");
        JsonElement sizes = data.GetProperty("size");
        JsonElement categoryIndex = data.GetProperty("dimension")
            .GetProperty(dimensionId)
            .GetProperty("category")
            .GetProperty("index");
        int targetDimension = -1;
        int coordinate = -1;

        for (int i = 0; i < ids.GetArrayLength(); i++)
        {
            if (ids[i].GetString() == dimensionId)
                targetDimension = i;
        }

        int categoryPosition = 0;
        foreach (JsonElement categoryCode in categoryIndex.EnumerateArray())
        {
            if (categoryCode.GetString() == code)
            {
                coordinate = categoryPosition;
                break;
            }

            categoryPosition++;
        }

        Assert.That(targetDimension, Is.GreaterThanOrEqualTo(0),
            $"Dimension '{dimensionId}' must be present in the data response.");
        Assert.That(coordinate, Is.GreaterThanOrEqualTo(0),
            $"Code '{code}' must be present in dimension '{dimensionId}'.");

        int valueIndex = 0;
        for (int i = 0; i < sizes.GetArrayLength(); i++)
        {
            int dimensionCoordinate = i == targetDimension ? coordinate : 0;
            valueIndex = checked(valueIndex * sizes[i].GetInt32() + dimensionCoordinate);
        }

        return valueIndex;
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
}
