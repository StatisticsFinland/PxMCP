using System.Text.Json;
using Json.Schema;
using ModelContextProtocol.Protocol;

namespace PxMCP.DeploymentTests.Support;

/// <summary>
/// Validates successful tool results against their advertised output schemas.
/// </summary>
internal static class SchemaAssert
{
    private const int MaxDiagnosticCount = 10;
    private const int MaxDiagnosticLength = 300;

    /// <summary>
    /// Asserts that a successful tool result satisfies its advertised output schema.
    /// </summary>
    /// <param name="tool">The tool that produced the result.</param>
    /// <param name="result">The tool result to validate.</param>
    public static void MatchesOutputSchema(Tool tool, CallToolResult result)
    {
        if (result.IsError is true)
            Assert.Fail($"Tool '{tool.Name}' must return a successful result: {ToolErrorAssert.Describe(result)}.");
        Assert.That(result.StructuredContent, Is.Not.Null,
            $"Tool '{tool.Name}' must return structured content.");
        Assert.That(tool.OutputSchema, Is.Not.Null,
            $"Tool '{tool.Name}' must advertise an output schema.");

        JsonElement structuredContent = result.StructuredContent!.Value;
        JsonElement outputSchema = tool.OutputSchema!.Value;
        JsonSchema schema = JsonSchema.FromText(outputSchema.GetRawText(), new BuildOptions
        {
            SchemaRegistry = new()
        });
        EvaluationResults evaluation = schema.Evaluate(structuredContent, new EvaluationOptions
        {
            RequireFormatValidation = true,
            PreserveDroppedAnnotations = true,
            OutputFormat = OutputFormat.Hierarchical
        });

        if (!evaluation.IsValid)
        {
            string[] diagnostics = GetDiagnostics(evaluation).Take(MaxDiagnosticCount + 1).ToArray();
            string details = string.Join(Environment.NewLine, diagnostics.Take(MaxDiagnosticCount));
            if (diagnostics.Length > MaxDiagnosticCount)
                details += $"{Environment.NewLine}Additional schema errors omitted.";

            Assert.Fail(
                $"Tool '{tool.Name}' output does not satisfy its advertised schema with format validation enabled."
                + $"{Environment.NewLine}{details}");
        }
    }

    private static IEnumerable<string> GetDiagnostics(EvaluationResults evaluation)
    {
        if (evaluation.IsValid)
            yield break;

        if (evaluation.Details is not null)
        {
            foreach (EvaluationResults detail in evaluation.Details)
            {
                foreach (string diagnostic in GetDiagnostics(detail))
                    yield return diagnostic;
            }
        }

        if (evaluation.Errors is null)
            yield break;

        foreach (string keyword in evaluation.Errors.Keys)
        {
            string path = JsonSerializer.Serialize(evaluation.InstanceLocation.ToString());
            string diagnostic = $"{path}: {keyword}";
            if (keyword == "format"
                && evaluation.Annotations is not null
                && evaluation.Annotations.TryGetValue("format", out JsonElement format))
            {
                diagnostic += $" ({JsonSerializer.Serialize(format)})";
            }

            yield return diagnostic.Length <= MaxDiagnosticLength
                ? diagnostic
                : diagnostic[..MaxDiagnosticLength] + "...";
        }
    }
}
