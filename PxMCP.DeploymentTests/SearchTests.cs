using System.Net;
using System.Text.Json;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;
using PxMCP.DeploymentTests.Support;

namespace PxMCP.DeploymentTests;

/// <summary>
/// Verifies search language, scope, pagination, and errors against the configured PxMCP endpoint.
/// </summary>
[TestFixture]
[Category("T1b")]
public class SearchTests : DeploymentFixture
{
    private const string PopulationQuery = "v\u00e4est\u00f6";

    /// <summary>
    /// T1b-04-a: Verifies that a population search returns one to three results and a positive total count.
    /// </summary>
    [Test]
    public async Task Search_ReturnsResultsAndPagingInfo()
    {
        JsonElement content = await SearchAsync(new()
        {
            ["query"] = PopulationQuery,
            ["pageSize"] = 3
        });

        using (Assert.EnterMultipleScope())
        {
            Assert.That(content.GetProperty("results").GetArrayLength(), Is.InRange(1, 3));
            Assert.That(content.GetProperty("pagingInfo").GetProperty("totalItems").GetInt32(), Is.GreaterThan(0));
        }
    }

    /// <summary>
    /// T1b-04-b: Verifies that an English population search returns results with an English population title.
    /// </summary>
    [Test]
    public async Task Search_WithEnglishLanguage_ReturnsEnglishTitle()
    {
        JsonElement content = await SearchAsync(new()
        {
            ["query"] = "population",
            ["lang"] = "en",
            ["pageSize"] = 3
        });
        string[] titles = content.GetProperty("results")
            .EnumerateArray()
            .Select(result => result.GetProperty("table").GetProperty("title").GetString()!)
            .ToArray();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(content.GetProperty("pagingInfo").GetProperty("totalItems").GetInt32(), Is.GreaterThan(0));
            Assert.That(titles.Any(title => title.Contains("Population", StringComparison.OrdinalIgnoreCase)), Is.True,
                "At least one result title must contain 'Population', ignoring case.");
        }
    }

    /// <summary>
    /// T1b-04-c: Verifies that adjacent search pages contain distinct table identifiers.
    /// </summary>
    [Test]
    public async Task Search_AdjacentPages_DoNotOverlap()
    {
        JsonElement firstPage = await SearchAsync(new()
        {
            ["query"] = PopulationQuery,
            ["page"] = 1,
            ["pageSize"] = 3
        });
        JsonElement secondPage = await SearchAsync(new()
        {
            ["query"] = PopulationQuery,
            ["page"] = 2,
            ["pageSize"] = 3
        });

        using (Assert.EnterMultipleScope())
        {
            Assert.That(firstPage.GetProperty("results").GetArrayLength(), Is.EqualTo(3));
            Assert.That(secondPage.GetProperty("results").GetArrayLength(), Is.EqualTo(3));
            Assert.That(firstPage.GetProperty("pagingInfo").GetProperty("currentPage").GetInt32(), Is.EqualTo(1));
            Assert.That(secondPage.GetProperty("pagingInfo").GetProperty("currentPage").GetInt32(), Is.EqualTo(2));
            Assert.That(GetResultIds(firstPage).Intersect(GetResultIds(secondPage)), Is.Empty);
        }
    }

    /// <summary>
    /// T1b-04-d: Verifies that a geo-scoped search for Tampere returns results without judging their relevance.
    /// </summary>
    [Test]
    public async Task Search_WithGeoScope_ReturnsResults()
    {
        JsonElement content = await SearchAsync(new()
        {
            ["query"] = "Tampere",
            ["scope"] = "geo",
            ["pageSize"] = 3
        });

        Assert.That(content.GetProperty("pagingInfo").GetProperty("totalItems").GetInt32(), Is.GreaterThan(0));
    }

    /// <summary>
    /// T1b-04-e: Verifies that every database-scoped search result reports StatFin as its database.
    /// </summary>
    [Test]
    public async Task Search_WithDatabase_ReturnsDatabaseScopedResults()
    {
        JsonElement content = await SearchAsync(new()
        {
            ["query"] = PopulationQuery,
            ["database"] = "StatFin",
            ["pageSize"] = 3
        });
        JsonElement results = content.GetProperty("results");
        Assert.That(results.GetArrayLength(), Is.InRange(1, 3));

        using (Assert.EnterMultipleScope())
        {
            foreach (JsonElement result in results.EnumerateArray())
            {
                bool hasDatabase = result.TryGetProperty("database", out JsonElement database);
                Assert.That(hasDatabase, Is.True, "Each search result must report its database.");
                if (hasDatabase)
                    Assert.That(database.GetProperty("id").GetString(), Is.EqualTo("StatFin"));
            }
        }
    }

    /// <summary>
    /// T1b-04-f: Verifies that a query without matches returns an empty valid result and a zero total count.
    /// </summary>
    [Test]
    public async Task Search_EmptyResults_ReturnsValidStructure()
    {
        JsonElement content = await SearchAsync(new()
        {
            ["query"] = "xqzwvy"
        });

        using (Assert.EnterMultipleScope())
        {
            Assert.That(content.GetProperty("results").GetArrayLength(), Is.Zero);
            Assert.That(content.GetProperty("pagingInfo").GetProperty("totalItems").GetInt32(), Is.Zero);
        }
    }

    /// <summary>
    /// T1b-04-g: Verifies that an unsupported search scope returns a 400 Bad Request error.
    /// </summary>
    [Test]
    public async Task Search_InvalidScope_ReturnsBadRequest()
    {
        McpClient client = await GetClientAsync();
        CallToolResult result = await CallToolAsync(client, "search", new Dictionary<string, object?>
        {
            ["query"] = PopulationQuery,
            ["scope"] = "foo"
        });

        ToolErrorAssert.GetExpectedErrorText(result, HttpStatusCode.BadRequest);
    }

    private async Task<JsonElement> SearchAsync(Dictionary<string, object?> arguments)
    {
        McpClient client = await GetClientAsync();
        IList<McpClientTool> tools = await client.ListToolsAsync();
        McpClientTool? tool = tools.SingleOrDefault(candidate => candidate.Name == "search");
        Assert.That(tool, Is.Not.Null, "Tool 'search' must be advertised by the server.");

        CallToolResult result = await CallToolAsync(client, "search", arguments);
        SchemaAssert.MatchesOutputSchema(tool!.ProtocolTool, result);
        return result.StructuredContent!.Value;
    }

    private static IEnumerable<(string Database, string Table)> GetResultIds(JsonElement content)
    {
        return content.GetProperty("results")
            .EnumerateArray()
            .Select(result => (
                result.GetProperty("database").GetProperty("id").GetString()!,
                result.GetProperty("table").GetProperty("tableId").GetString()!));
    }
}
