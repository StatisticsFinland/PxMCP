using System.Text.Json;
using ModelContextProtocol.Protocol;
using PxMCP.DeploymentTests.Support;

namespace PxMCP.DeploymentTests.SupportTests;

/// <summary>
/// Verifies schema assertion diagnostics without contacting external services.
/// </summary>
[TestFixture]
[Category("T1b-Support")]
public class SchemaAssertTests
{
    private const string TimestampSchema = """
        {
          "$id": "https://schema-location-must-not-be-logged.invalid",
          "type": "object",
          "properties": {
            "tables": {
              "type": "array",
              "items": {
                "type": "object",
                "properties": {
                  "table": {
                    "type": "object",
                    "properties": {
                      "lastUpdated": { "type": "string", "format": "date-time" }
                    }
                  }
                }
              }
            }
          }
        }
        """;

    /// <summary>
    /// Verifies that an invalid timestamp reports its nested JSON path and expected format without response values.
    /// </summary>
    [TestCase("2025-01-01T08:00:00")]
    [TestCase("private-response-value")]
    public void MatchesOutputSchema_InvalidTimestamp_ReportsPathAndFormatWithoutValues(string timestamp)
    {
        Tool tool = CreateTool(TimestampSchema);
        CallToolResult result = new()
        {
            StructuredContent = JsonSerializer.SerializeToElement(new
            {
                tables = new[] { new { table = new { lastUpdated = timestamp } } }
            })
        };

        AssertionException? exception = Assert.Throws<AssertionException>(
            () => SchemaAssert.MatchesOutputSchema(tool, result));

        using (Assert.EnterMultipleScope())
        {
            Assert.That(exception!.Message, Does.Contain("/tables/0/table/lastUpdated"));
            Assert.That(exception.Message, Does.Contain("format (\"date-time\")"));
            Assert.That(exception.Message, Does.Not.Contain(timestamp));
            Assert.That(exception.Message, Does.Not.Contain("schema-location-must-not-be-logged"));
        }
    }

    /// <summary>
    /// Verifies that a valid RFC 3339 timestamp satisfies the output schema.
    /// </summary>
    [Test]
    public void MatchesOutputSchema_ValidTimestamp_DoesNotThrow()
    {
        Tool tool = CreateTool(TimestampSchema);
        CallToolResult result = new()
        {
            StructuredContent = JsonSerializer.SerializeToElement(new
            {
                tables = new[] { new { table = new { lastUpdated = "2025-01-01T08:00:00Z" } } }
            })
        };

        Assert.DoesNotThrow(() => SchemaAssert.MatchesOutputSchema(tool, result));
    }

    /// <summary>
    /// Verifies that numerous errors produce a bounded diagnostic list without leaking enum values.
    /// </summary>
    [Test]
    public void MatchesOutputSchema_ManyErrors_ReportsLimitedDiagnosticsWithoutValues()
    {
        Tool tool = CreateTool("""
            {
              "type":"object",
              "properties": {
                "values": {"type":"array","items":{"enum":["allowed-schema-value"]}}
              }
            }
            """);
        CallToolResult result = new()
        {
            StructuredContent = JsonSerializer.SerializeToElement(new
            {
                values = Enumerable.Repeat("private-response-value", 25).ToArray()
            })
        };

        AssertionException? exception = Assert.Throws<AssertionException>(
            () => SchemaAssert.MatchesOutputSchema(tool, result));

        using (Assert.EnterMultipleScope())
        {
            Assert.That(exception!.Message, Does.Contain("\"/values/0\": enum"));
            Assert.That(exception.Message, Does.Contain("\"/values/9\": enum"));
            Assert.That(exception.Message, Does.Not.Contain("\"/values/10\": enum"));
            Assert.That(exception.Message, Does.Contain("Additional schema errors omitted."));
            Assert.That(exception.Message, Does.Not.Contain("private-response-value"));
            Assert.That(exception.Message, Does.Not.Contain("allowed-schema-value"));
            Assert.That(exception.Message.Length, Is.LessThan(4000));
        }
    }

    /// <summary>
    /// Verifies that long JSON paths cannot produce unbounded diagnostic lines.
    /// </summary>
    [Test]
    public void MatchesOutputSchema_LongPropertyName_TruncatesDiagnostic()
    {
        string propertyName = new('x', 600);
        Tool tool = CreateTool("""{"type":"object","additionalProperties":{"type":"integer"}}""");
        CallToolResult result = new()
        {
            StructuredContent = JsonSerializer.SerializeToElement(new Dictionary<string, string>
            {
                [propertyName] = "private-response-value"
            })
        };

        AssertionException? exception = Assert.Throws<AssertionException>(
            () => SchemaAssert.MatchesOutputSchema(tool, result));
        string diagnostic = exception!.Message.Split(Environment.NewLine)[1];

        using (Assert.EnterMultipleScope())
        {
            Assert.That(diagnostic.Length, Is.LessThanOrEqualTo(303));
            Assert.That(diagnostic, Does.EndWith("..."));
            Assert.That(exception.Message, Does.Not.Contain(propertyName));
            Assert.That(exception.Message, Does.Not.Contain("private-response-value"));
        }
    }

    private static Tool CreateTool(string schema)
    {
        using JsonDocument document = JsonDocument.Parse(schema);
        return new()
        {
            Name = "test_tool",
            InputSchema = JsonSerializer.SerializeToElement(new { type = "object" }),
            OutputSchema = document.RootElement.Clone()
        };
    }
}
