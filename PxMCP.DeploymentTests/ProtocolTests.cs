using System.Text.Json;
using Json.Schema;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;

namespace PxMCP.DeploymentTests;

/// <summary>
/// Verifies MCP initialization and tool discovery against the configured PxMCP endpoint.
/// </summary>
[TestFixture]
[Category("T1b")]
public class ProtocolTests : DeploymentFixture
{
    private static readonly string[] ExpectedToolNames =
    [
        "list_databases",
        "list_tables",
        "search",
        "get_head_metadata",
        "get_table_metadata",
        "get_dimension_values",
        "validate_query",
        "get_data"
    ];

    /// <summary>
    /// T1b-02-a: Verifies that the server identifies itself as PxMCP and reports a version.
    /// </summary>
    [Test]
    public async Task Initialize_ReturnsPxMcpServerInfo()
    {
        McpClient client = await GetClientAsync();
        Implementation serverInfo = client.ServerInfo
            ?? throw new AssertionException("The server must report its identity.");

        using (Assert.EnterMultipleScope())
        {
            Assert.That(serverInfo.Name, Is.EqualTo("PxMCP"));
            Assert.That(serverInfo.Version, Is.Not.Null.And.Not.Empty);
        }
    }

    /// <summary>
    /// T1b-02-b: Verifies that the server advertises the tools capability.
    /// </summary>
    [Test]
    public async Task Initialize_AdvertisesToolsCapability()
    {
        McpClient client = await GetClientAsync();

        Assert.That(client.ServerCapabilities.Tools, Is.Not.Null);
    }

    /// <summary>
    /// T1b-02-c: Verifies that tools/list returns exactly the eight expected tools.
    /// </summary>
    [Test]
    public async Task ToolsList_ReturnsEightTools()
    {
        McpClient client = await GetClientAsync();
        IList<McpClientTool> tools = await client.ListToolsAsync();

        Assert.That(tools.Select(tool => tool.Name), Is.EquivalentTo(ExpectedToolNames));
    }

    /// <summary>
    /// T1b-02-d: Verifies that every tool has a description and non-empty input and output schemas.
    /// </summary>
    [Test]
    public async Task ToolsList_ToolsHaveDescriptionsAndSchemas()
    {
        McpClient client = await GetClientAsync();
        IList<McpClientTool> tools = await client.ListToolsAsync();

        foreach (McpClientTool tool in tools)
        {
            JsonElement? outputSchema = tool.ReturnJsonSchema;

            using (Assert.EnterMultipleScope())
            {
                Assert.That(tool.Description, Is.Not.Null.And.Not.Empty,
                    $"Tool '{tool.Name}' must have a description.");
                Assert.That(tool.JsonSchema.ValueKind, Is.EqualTo(JsonValueKind.Object),
                    $"Tool '{tool.Name}' must have an input schema.");
                Assert.That(tool.JsonSchema.EnumerateObject(), Is.Not.Empty,
                    $"Tool '{tool.Name}' input schema must not be empty.");
                Assert.That(outputSchema, Is.Not.Null,
                    $"Tool '{tool.Name}' must have an output schema.");
            }

            if (outputSchema is JsonElement schema)
            {
                using (Assert.EnterMultipleScope())
                {
                    Assert.That(schema.ValueKind, Is.EqualTo(JsonValueKind.Object),
                        $"Tool '{tool.Name}' output schema must be an object.");
                    Assert.That(schema.EnumerateObject(), Is.Not.Empty,
                        $"Tool '{tool.Name}' output schema must not be empty.");
                }
            }
        }
    }

    /// <summary>
    /// T1b-02-e: Verifies that every advertised output schema can be parsed by JsonSchema.Net.
    /// </summary>
    [Test]
    public async Task ToolsList_OutputSchemasAreValid()
    {
        McpClient client = await GetClientAsync();
        IList<McpClientTool> tools = await client.ListToolsAsync();

        foreach (McpClientTool tool in tools)
        {
            JsonElement? outputSchema = tool.ReturnJsonSchema;
            Assert.That(outputSchema, Is.Not.Null,
                $"Tool '{tool.Name}' must have an output schema.");

            JsonSchema schema = JsonSchema.FromText(outputSchema!.Value.GetRawText());
            Assert.That(schema, Is.Not.Null,
                $"Tool '{tool.Name}' output schema must be parseable.");
        }
    }
}
