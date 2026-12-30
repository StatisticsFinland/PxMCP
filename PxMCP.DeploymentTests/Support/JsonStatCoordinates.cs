using System.Globalization;
using System.Text.Json;

namespace PxMCP.DeploymentTests.Support;

/// <summary>
/// The value and status of one JSON-stat2 cell.
/// </summary>
/// <param name="Value">The numeric value, or <see langword="null"/> for a missing value.</param>
/// <param name="Status">The status symbol of the cell, or <see langword="null"/> when it has none.</param>
internal readonly record struct JsonStatCell(double? Value, string? Status);

/// <summary>
/// Converts JSON-stat2 datasets to coordinate-keyed cells so that responses can be compared
/// independently of dimension order and category order.
/// </summary>
internal static class JsonStatCoordinates
{
    /// <summary>
    /// Reads every cell of a JSON-stat2 dataset. A coordinate is written as <c>dimension=code</c> pairs
    /// sorted alphabetically and joined with <c>|</c>.
    /// </summary>
    /// <param name="dataset">The JSON-stat2 dataset.</param>
    /// <returns>The value and status of each cell by coordinate.</returns>
    public static Dictionary<string, JsonStatCell> Read(JsonElement dataset)
    {
        string[] ids = dataset.GetProperty("id").EnumerateArray()
            .Select(id => id.GetString()!)
            .ToArray();
        int[] sizes = dataset.GetProperty("size").EnumerateArray()
            .Select(size => size.GetInt32())
            .ToArray();
        JsonElement dimensions = dataset.GetProperty("dimension");
        string[][] codes = ids
            .Select(id => ReadCodes(dimensions.GetProperty(id).GetProperty("category").GetProperty("index")))
            .ToArray();
        bool hasStatus = dataset.TryGetProperty("status", out JsonElement status)
            && status.ValueKind != JsonValueKind.Null;

        Dictionary<string, JsonStatCell> cells = new(StringComparer.Ordinal);
        int position = 0;
        foreach (JsonElement value in dataset.GetProperty("value").EnumerateArray())
        {
            string[] coordinate = new string[ids.Length];
            int remainder = position;

            // The last dimension varies fastest.
            for (int dimension = ids.Length - 1; dimension >= 0; dimension--)
            {
                coordinate[dimension] = $"{ids[dimension]}={codes[dimension][remainder % sizes[dimension]]}";
                remainder /= sizes[dimension];
            }

            string key = string.Join('|', coordinate.Order(StringComparer.Ordinal));
            cells.Add(key, new(ReadValue(value), hasStatus ? ReadStatus(status, position) : null));
            position++;
        }

        return cells;
    }

    /// <summary>
    /// Lists the differences between two sets of cells. The values themselves are not included in the result.
    /// </summary>
    /// <param name="expected">The reference cells.</param>
    /// <param name="actual">The cells under test.</param>
    /// <returns>A description of each missing, unexpected or differing cell; empty when the cells are identical.</returns>
    public static IReadOnlyList<string> Compare(
        IReadOnlyDictionary<string, JsonStatCell> expected,
        IReadOnlyDictionary<string, JsonStatCell> actual)
    {
        List<string> differences = [];

        foreach (KeyValuePair<string, JsonStatCell> cell in expected)
        {
            if (!actual.TryGetValue(cell.Key, out JsonStatCell other))
            {
                differences.Add($"Missing coordinate: {cell.Key}");
                continue;
            }

            if (cell.Value.Value != other.Value)
                differences.Add($"Value differs at: {cell.Key}");

            if (cell.Value.Status != other.Status)
                differences.Add($"Status differs at: {cell.Key}");
        }

        foreach (string key in actual.Keys)
        {
            if (!expected.ContainsKey(key))
                differences.Add($"Unexpected coordinate: {key}");
        }

        return differences;
    }

    private static string[] ReadCodes(JsonElement index)
    {
        return index.ValueKind switch
        {
            JsonValueKind.Array => index.EnumerateArray().Select(code => code.GetString()!).ToArray(),
            JsonValueKind.Object => index.EnumerateObject()
                .OrderBy(code => code.Value.GetInt32())
                .Select(code => code.Name)
                .ToArray(),
            _ => throw new FormatException("A category index must be an array or an object.")
        };
    }

    private static double? ReadValue(JsonElement value)
    {
        return value.ValueKind switch
        {
            JsonValueKind.Number => value.GetDouble(),
            JsonValueKind.Null => null,
            _ => throw new FormatException("A cell value must be a number or null.")
        };
    }

    private static string? ReadStatus(JsonElement status, int position)
    {
        switch (status.ValueKind)
        {
            case JsonValueKind.Object:
                return status.TryGetProperty(position.ToString(CultureInfo.InvariantCulture), out JsonElement named)
                    ? named.GetString()
                    : null;
            case JsonValueKind.Array:
                return position < status.GetArrayLength() && status[position].ValueKind != JsonValueKind.Null
                    ? status[position].GetString()
                    : null;
            default:
                throw new FormatException("Status must be an object or an array.");
        }
    }
}
