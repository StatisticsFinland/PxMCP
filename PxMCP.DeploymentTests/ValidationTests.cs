using System.Globalization;
using System.Text.Json;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;
using PxMCP.DeploymentTests.Support;

namespace PxMCP.DeploymentTests;

/// <summary>
/// Verifies query validation against the configured PxMCP endpoint.
/// </summary>
[TestFixture]
[Category("T1b")]
public class ValidationTests : DeploymentFixture
{
    private const string Database = "StatFin";
    private const string Table = "11ra";

    /// <summary>
    /// T1b-06-a: Verifies that a one-cell selection is valid and within the limit.
    /// </summary>
    [Test]
    public async Task ValidateQuery_SingleCell_ReturnsValid()
    {
        Dictionary<string, string> dimensions = await GetDimensionIdsByRoleAsync();
        JsonElement result = await ValidateAsync(new Dictionary<string, object?>
        {
            [dimensions["geo"]] = Code("KU837"),
            [dimensions["metric"]] = Code("vaerak-vaesto"),
            [dimensions["time"]] = Code("2020")
        });

        using (Assert.EnterMultipleScope())
        {
            Assert.That(result.GetProperty("isValid").GetBoolean(), Is.True);
            Assert.That(result.GetProperty("selectedCellCount").GetInt64(), Is.EqualTo(1));
            Assert.That(result.GetProperty("exceedsMaxCells").GetBoolean(), Is.False);
        }
    }

    /// <summary>
    /// T1b-06-b: Verifies that selecting the last three periods produces three cells.
    /// </summary>
    [Test]
    public async Task ValidateQuery_WithLastFilter_ReturnsSelectedCellCount()
    {
        Dictionary<string, string> dimensions = await GetDimensionIdsByRoleAsync();
        JsonElement result = await ValidateAsync(new Dictionary<string, object?>
        {
            [dimensions["geo"]] = Code("KU837"),
            [dimensions["metric"]] = Code("vaerak-vaesto"),
            [dimensions["time"]] = Last(3)
        });

        using (Assert.EnterMultipleScope())
        {
            Assert.That(result.GetProperty("isValid").GetBoolean(), Is.True);
            Assert.That(result.GetProperty("selectedCellCount").GetInt64(), Is.EqualTo(3));
        }
    }

    /// <summary>
    /// T1b-06-c: Verifies that an invalid code is reported as a validation error.
    /// </summary>
    [Test]
    public async Task ValidateQuery_InvalidCode_ReturnsInvalidWithCode()
    {
        Dictionary<string, string> dimensions = await GetDimensionIdsByRoleAsync();
        JsonElement result = await ValidateAsync(new Dictionary<string, object?>
        {
            [dimensions["geo"]] = Code("KU999")
        });

        using (Assert.EnterMultipleScope())
        {
            Assert.That(result.GetProperty("isValid").GetBoolean(), Is.False);
            Assert.That(HasIssue(result, "error", "KU999"), Is.True,
                "A validation error must identify the invalid code.");
        }
    }

    /// <summary>
    /// T1b-06-d: Verifies that an invalid dimension and an available dimension are reported.
    /// </summary>
    [Test]
    public async Task ValidateQuery_InvalidDimension_ReturnsInvalidWithDimensions()
    {
        Dictionary<string, string> dimensions = await GetDimensionIdsByRoleAsync();
        JsonElement result = await ValidateAsync(new Dictionary<string, object?>
        {
            ["kunta"] = Code("KU837")
        });

        using (Assert.EnterMultipleScope())
        {
            Assert.That(result.GetProperty("isValid").GetBoolean(), Is.False);
            Assert.That(HasIssue(result, "error", "kunta", dimensions["geo"]), Is.True,
                "A validation error must identify the invalid and an available dimension.");
        }
    }

    /// <summary>
    /// T1b-06-e: Verifies the count and size-limit result for a full explicit selection.
    /// </summary>
    [Test]
    public async Task ValidateQuery_TooManyCells_ReportsExceedsMaxCells()
    {
        JsonElement headMetadata = await GetHeadMetadataAsync();
        Dictionary<string, object?> filters = [];
        long expectedCellCount = 1;

        foreach (JsonElement dimension in headMetadata.GetProperty("dimensions").EnumerateArray())
        {
            string dimensionId = dimension.GetProperty("id").GetString()!;
            int valueCount = dimension.GetProperty("valueCount").GetInt32();
            Assert.That(valueCount, Is.GreaterThan(0));
            filters.Add(dimensionId, First(valueCount));
            expectedCellCount = checked(expectedCellCount * valueCount);
        }

        Assert.That(filters, Is.Not.Empty);
        JsonElement result = await ValidateAsync(filters);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(result.GetProperty("isValid").GetBoolean(), Is.False);
            Assert.That(result.GetProperty("selectedCellCount").GetInt64(), Is.EqualTo(expectedCellCount));
            Assert.That(result.GetProperty("exceedsMaxCells").GetBoolean(), Is.True);
        }
    }

    /// <summary>
    /// T1b-06-f: Records current full-wildcard validation behavior, pending team decision.
    /// </summary>
    [Test]
    public async Task ValidateQuery_WithWildcards_ReturnsValidWithUnknownCount()
    {
        Dictionary<string, string> dimensions = await GetDimensionIdsByRoleAsync();
        Dictionary<string, object?> filters = dimensions.Values.ToDictionary(
            dimensionId => dimensionId,
            _ => (object?)Code("*"),
            StringComparer.Ordinal);
        Assert.That(filters, Is.Not.Empty);
        JsonElement result = await ValidateAsync(filters);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(result.GetProperty("isValid").GetBoolean(), Is.True);
            Assert.That(result.GetProperty("selectedCellCount").ValueKind, Is.EqualTo(JsonValueKind.Null));
            Assert.That(result.GetProperty("exceedsMaxCells").ValueKind, Is.EqualTo(JsonValueKind.Null));
            Assert.That(HasIssue(result, "warning"), Is.True, "A warning must report the unknown count.");
        }
    }

    /// <summary>
    /// T1b-06-g: Records current partial-wildcard validation behavior, pending team decision.
    /// </summary>
    [Test]
    public async Task ValidateQuery_WithPartialWildcard_ReturnsValidWithUnknownCount()
    {
        Dictionary<string, string> dimensions = await GetDimensionIdsByRoleAsync();
        JsonElement result = await ValidateAsync(new Dictionary<string, object?>
        {
            [dimensions["geo"]] = Code("KU*"),
            [dimensions["metric"]] = Code("vaerak-vaesto"),
            [dimensions["time"]] = Code("2025")
        });

        using (Assert.EnterMultipleScope())
        {
            Assert.That(result.GetProperty("isValid").GetBoolean(), Is.True);
            Assert.That(result.GetProperty("selectedCellCount").ValueKind, Is.EqualTo(JsonValueKind.Null));
            Assert.That(HasIssue(result, "warning"), Is.True, "A warning must report the unknown count.");
        }
    }

    /// <summary>
    /// T1b-06-h: Verifies that an unsupported filter type returns an actionable tool error.
    /// </summary>
    [Test]
    public async Task ValidateQuery_InvalidFilterType_ReturnsToolError()
    {
        Dictionary<string, string> dimensions = await GetDimensionIdsByRoleAsync();
        CallToolResult result = await CallValidationAsync(new Dictionary<string, object?>
        {
            [dimensions["geo"]] = new Dictionary<string, object?>
            {
                ["type"] = "All"
            }
        });
        string text = ToolErrorAssert.GetExpectedErrorText(result);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(text.Contains("Code", StringComparison.Ordinal), Is.True,
                "The tool error must identify the supported Code filter.");
            Assert.That(text.Contains("Last", StringComparison.Ordinal), Is.True,
                "The tool error must identify the supported Last filter.");
        }
    }

    /// <summary>
    /// T1b-06-i: Verifies that a From filter with an array query returns a tool error.
    /// </summary>
    [Test]
    public async Task ValidateQuery_InvalidFilterShape_ReturnsToolError()
    {
        Dictionary<string, string> dimensions = await GetDimensionIdsByRoleAsync();
        CallToolResult result = await CallValidationAsync(new Dictionary<string, object?>
        {
            [dimensions["time"]] = new Dictionary<string, object?>
            {
                ["type"] = "From",
                ["query"] = new[] { "2000" }
            }
        });

        ToolErrorAssert.GetExpectedErrorText(result);
    }

    private async Task<Dictionary<string, string>> GetDimensionIdsByRoleAsync()
    {
        JsonElement headMetadata = await GetHeadMetadataAsync();
        return headMetadata.GetProperty("dimensions")
            .EnumerateArray()
            .ToDictionary(
                dimension => dimension.GetProperty("role").GetString()!,
                dimension => dimension.GetProperty("id").GetString()!,
                StringComparer.Ordinal);
    }

    private async Task<JsonElement> GetHeadMetadataAsync()
    {
        return await CallSuccessfulToolAsync("get_head_metadata", new Dictionary<string, object?>
        {
            ["database"] = Database,
            ["table"] = Table
        });
    }

    private async Task<JsonElement> ValidateAsync(Dictionary<string, object?> filters)
    {
        return await CallSuccessfulToolAsync("validate_query", new Dictionary<string, object?>
        {
            ["database"] = Database,
            ["table"] = Table,
            ["filters"] = filters
        });
    }

    private async Task<CallToolResult> CallValidationAsync(Dictionary<string, object?> filters)
    {
        McpClient client = await GetClientAsync();
        return await CallToolAsync(client, "validate_query", new Dictionary<string, object?>
        {
            ["database"] = Database,
            ["table"] = Table,
            ["filters"] = filters
        });
    }

    private async Task<JsonElement> CallSuccessfulToolAsync(
        string toolName, Dictionary<string, object?> arguments)
    {
        McpClient client = await GetClientAsync();
        IList<McpClientTool> tools = await client.ListToolsAsync();
        McpClientTool? tool = tools.SingleOrDefault(candidate => candidate.Name == toolName);
        Assert.That(tool, Is.Not.Null, $"Tool '{toolName}' must be advertised by the server.");

        CallToolResult result = await CallToolAsync(client, toolName, arguments);
        SchemaAssert.MatchesOutputSchema(tool!.ProtocolTool, result);
        return result.StructuredContent!.Value;
    }

    private static Dictionary<string, object?> Code(string value)
    {
        return new()
        {
            ["type"] = "Code",
            ["query"] = new[] { value }
        };
    }

    private static Dictionary<string, object?> First(int count)
    {
        return new()
        {
            ["type"] = "First",
            ["query"] = count.ToString(CultureInfo.InvariantCulture)
        };
    }

    private static Dictionary<string, object?> Last(int count)
    {
        return new()
        {
            ["type"] = "Last",
            ["query"] = count.ToString(CultureInfo.InvariantCulture)
        };
    }

    private static bool HasIssue(JsonElement result, string severity, params string[] terms)
    {
        return result.GetProperty("issues").EnumerateArray().Any(issue =>
            issue.GetProperty("severity").GetString() == severity
            && terms.All(term => issue.GetProperty("message").GetString()!.Contains(term, StringComparison.Ordinal)));
    }
}
