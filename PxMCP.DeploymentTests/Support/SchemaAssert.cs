using System.Text.Json;
using Json.Schema;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;

namespace PxMCP.DeploymentTests.Support;

/// <summary>
/// Validates successful tool results against their advertised output schemas.
/// </summary>
internal static class SchemaAssert
{
    /// <summary>
    /// Asserts that a successful tool result satisfies its advertised output schema.
    /// </summary>
    /// <param name="tool">The tool that produced the result.</param>
    /// <param name="result">The tool result to validate.</param>
    public static void MatchesOutputSchema(McpClientTool tool, CallToolResult result)
    {
        Assert.That(result.IsError, Is.Not.True, $"Tool '{tool.Name}' must return a successful result.");
        Assert.That(result.StructuredContent, Is.Not.Null,
            $"Tool '{tool.Name}' must return structured content.");
        Assert.That(tool.ReturnJsonSchema, Is.Not.Null,
            $"Tool '{tool.Name}' must advertise an output schema.");

        JsonElement structuredContent = result.StructuredContent!.Value;
        JsonElement outputSchema = tool.ReturnJsonSchema!.Value;
        JsonSchema schema = JsonSchema.FromText(outputSchema.GetRawText());
        EvaluationResults evaluation = schema.Evaluate(structuredContent, new EvaluationOptions
        {
            RequireFormatValidation = true
        });

        Assert.That(evaluation.IsValid, Is.True,
            $"Tool '{tool.Name}' output does not satisfy its advertised schema with format validation enabled.");
    }
}
