using System.Net;
using System.Text.Json;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;
using PxMCP.DeploymentTests.Support;

namespace PxMCP.DeploymentTests;

/// <summary>
/// Verifies database and table discovery against the configured PxMCP endpoint.
/// </summary>
[TestFixture]
[Category("T1b")]
public class DiscoveryTests : DeploymentFixture
{
    /// <summary>
    /// T1b-03-a: Verifies the English database listing includes StatFin, table counts, and supported languages.
    /// </summary>
    [Test]
    public async Task ListDatabases_WithEnglishLanguage_ReturnsStatFinAndLanguages()
    {
        McpClient client = await GetClientAsync();
        McpClientTool tool = await GetToolAsync(client, "list_databases");
        CallToolResult result = await CallToolAsync(client, "list_databases", new Dictionary<string, object?>
        {
            ["lang"] = "en"
        });
        SchemaAssert.MatchesOutputSchema(tool.ProtocolTool, result);

        JsonElement database = GetDatabase(result.StructuredContent!.Value, "StatFin");
        int tableCount = database.GetProperty("tableCount").GetInt32();
        string[] availableLanguages = database.GetProperty("availableLanguages")
            .EnumerateArray()
            .Select(language => language.GetString()!)
            .ToArray();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(tableCount, Is.GreaterThan(0));
            Assert.That(availableLanguages, Is.SupersetOf(["fi", "sv", "en"]));
        }
    }

    /// <summary>
    /// T1b-03-b: Verifies the first StatFin table page contains five tables, paging metadata, and lastUpdated values.
    /// </summary>
    [Test]
    public async Task ListTables_FirstPage_ReturnsFiveTablesWithPagingInfo()
    {
        McpClient client = await GetClientAsync();
        McpClientTool tool = await GetToolAsync(client, "list_tables");
        CallToolResult result = await CallToolAsync(client, "list_tables", new Dictionary<string, object?>
        {
            ["database"] = "StatFin",
            ["page"] = 1,
            ["pageSize"] = 5
        });
        SchemaAssert.MatchesOutputSchema(tool.ProtocolTool, result);

        AssertPagedTables(result, 5);
    }

    /// <summary>
    /// T1b-03-c: Verifies the first two StatFin table pages each contain five distinct tables.
    /// </summary>
    [Test]
    public async Task ListTables_AdjacentPages_DoNotOverlap()
    {
        McpClient client = await GetClientAsync();
        McpClientTool tool = await GetToolAsync(client, "list_tables");
        CallToolResult firstPage = await CallToolAsync(client, "list_tables", new Dictionary<string, object?>
        {
            ["database"] = "StatFin",
            ["page"] = 1,
            ["pageSize"] = 5
        });
        SchemaAssert.MatchesOutputSchema(tool.ProtocolTool, firstPage);
        AssertPagedTables(firstPage, 5);

        CallToolResult secondPage = await CallToolAsync(client, "list_tables", new Dictionary<string, object?>
        {
            ["database"] = "StatFin",
            ["page"] = 2,
            ["pageSize"] = 5
        });
        SchemaAssert.MatchesOutputSchema(tool.ProtocolTool, secondPage);
        AssertPagedTables(secondPage, 5);

        HashSet<string> firstPageIds = GetTableIds(firstPage.StructuredContent!.Value);
        HashSet<string> secondPageIds = GetTableIds(secondPage.StructuredContent!.Value);

        Assert.That(firstPageIds.Intersect(secondPageIds), Is.Empty);
    }

    /// <summary>
    /// T1b-03-d: Verifies a page beyond the end of the StatFin listing returns an empty result without an error.
    /// </summary>
    [Test]
    public async Task ListTables_PageBeyondEnd_ReturnsEmptyList()
    {
        McpClient client = await GetClientAsync();
        McpClientTool tool = await GetToolAsync(client, "list_tables");
        CallToolResult result = await CallToolAsync(client, "list_tables", new Dictionary<string, object?>
        {
            ["database"] = "StatFin",
            ["page"] = 99999
        });
        SchemaAssert.MatchesOutputSchema(tool.ProtocolTool, result);

        Assert.That(result.StructuredContent!.Value.GetProperty("tables").GetArrayLength(), Is.Zero);
    }

    /// <summary>
    /// T1b-03-e: Verifies an oversized page size returns a tool error with the allowed limit.
    /// </summary>
    [Test]
    public async Task ListTables_PageSizeAboveLimit_ReturnsErrorWithLimit()
    {
        McpClient client = await GetClientAsync();
        CallToolResult result = await CallToolAsync(client, "list_tables", new Dictionary<string, object?>
        {
            ["database"] = "StatFin",
            ["pageSize"] = 101
        });

        string text = ToolErrorAssert.GetExpectedErrorText(result);
        Assert.That(text.Contains("100", StringComparison.Ordinal), Is.True,
            "The tool error must identify the page size limit.");
    }

    /// <summary>
    /// T1b-03-f: Verifies a zero page size returns a tool error with the allowed limit.
    /// </summary>
    [Test]
    public async Task ListTables_ZeroPageSize_ReturnsErrorWithLimit()
    {
        McpClient client = await GetClientAsync();
        CallToolResult result = await CallToolAsync(client, "list_tables", new Dictionary<string, object?>
        {
            ["database"] = "StatFin",
            ["pageSize"] = 0
        });

        string text = ToolErrorAssert.GetExpectedErrorText(result);
        Assert.That(text.Contains("100", StringComparison.Ordinal), Is.True,
            "The tool error must identify the page size limit.");
    }

    /// <summary>
    /// T1b-03-g: Verifies an unknown database returns a 404 Not Found error.
    /// </summary>
    [Test]
    public async Task ListTables_UnknownDatabase_ReturnsNotFound()
    {
        McpClient client = await GetClientAsync();
        CallToolResult result = await CallToolAsync(client, "list_tables", new Dictionary<string, object?>
        {
            ["database"] = "EiOle"
        });

        ToolErrorAssert.GetExpectedErrorText(result, HttpStatusCode.NotFound);
    }

    /// <summary>
    /// T1b-03-h: Verifies the Swedish database listing includes StatFin.
    /// </summary>
    [Test]
    public async Task ListDatabases_WithSwedishLanguage_ReturnsStatFin()
    {
        McpClient client = await GetClientAsync();
        McpClientTool tool = await GetToolAsync(client, "list_databases");
        CallToolResult result = await CallToolAsync(client, "list_databases", new Dictionary<string, object?>
        {
            ["lang"] = "sv"
        });
        SchemaAssert.MatchesOutputSchema(tool.ProtocolTool, result);

        Assert.That(GetDatabase(result.StructuredContent!.Value, "StatFin").GetProperty("id").GetString(),
            Is.EqualTo("StatFin"));
    }

    private static void AssertPagedTables(CallToolResult result, int expectedCount)
    {
        JsonElement content = result.StructuredContent!.Value;
        JsonElement tables = content.GetProperty("tables");

        using (Assert.EnterMultipleScope())
        {
            Assert.That(result.IsError, Is.Not.True);
            Assert.That(tables.GetArrayLength(), Is.EqualTo(expectedCount));
            Assert.That(content.TryGetProperty("pagingInfo", out _), Is.True);
        }

        foreach (JsonElement item in tables.EnumerateArray())
        {
            Assert.That(item.GetProperty("table").TryGetProperty("lastUpdated", out _), Is.True);
        }
    }

    private static HashSet<string> GetTableIds(JsonElement content)
    {
        return content.GetProperty("tables")
            .EnumerateArray()
            .Select(item => item.GetProperty("table").GetProperty("tableId").GetString()!)
            .ToHashSet(StringComparer.Ordinal);
    }

    private static JsonElement GetDatabase(JsonElement content, string id)
    {
        return content.GetProperty("databases")
            .EnumerateArray()
            .Single(database => database.GetProperty("id").GetString() == id);
    }

    private static async Task<McpClientTool> GetToolAsync(McpClient client, string name)
    {
        IList<McpClientTool> tools = await client.ListToolsAsync();
        McpClientTool? tool = tools.SingleOrDefault(candidate => candidate.Name == name);

        Assert.That(tool, Is.Not.Null, $"Tool '{name}' must be advertised by the server.");
        return tool!;
    }

}
