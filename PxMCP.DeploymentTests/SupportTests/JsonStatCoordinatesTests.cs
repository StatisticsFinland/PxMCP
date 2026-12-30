using System.Text.Json;
using PxMCP.DeploymentTests.Support;

namespace PxMCP.DeploymentTests.SupportTests;

/// <summary>
/// Verifies the JSON-stat2 coordinate conversion and comparison without contacting external services.
/// </summary>
[TestFixture]
[Category("T1b-Support")]
public class JsonStatCoordinatesTests
{
    private const string Baseline =
        """{"id":["d"],"size":[2],"dimension":{"d":{"category":{"index":["a","b"]}}},"value":[1,null],"status":{"1":"."}}""";

    /// <summary>
    /// T1b-U-a: Verifies a category index given as an object orders codes by index, not alphabetically.
    /// </summary>
    [Test]
    public void Read_ObjectCategoryIndex_OrdersCodesByIndex()
    {
        Dictionary<string, JsonStatCell> cells = Read(
            """{"id":["d"],"size":[2],"dimension":{"d":{"category":{"index":{"b":1,"a":0}}}},"value":[10,20]}""");

        using (Assert.EnterMultipleScope())
        {
            Assert.That(cells["d=a"].Value, Is.EqualTo(10));
            Assert.That(cells["d=b"].Value, Is.EqualTo(20));
        }
    }

    /// <summary>
    /// T1b-U-b: Verifies a category index given as a list produces the same cells as the equivalent object index.
    /// </summary>
    [Test]
    public void Read_ListCategoryIndex_MatchesObjectCategoryIndex()
    {
        Dictionary<string, JsonStatCell> fromList = Read(
            """{"id":["d"],"size":[2],"dimension":{"d":{"category":{"index":["a","b"]}}},"value":[10,20]}""");
        Dictionary<string, JsonStatCell> fromObject = Read(
            """{"id":["d"],"size":[2],"dimension":{"d":{"category":{"index":{"b":1,"a":0}}}},"value":[10,20]}""");

        Assert.That(JsonStatCoordinates.Compare(fromObject, fromList), Is.Empty);
    }

    /// <summary>
    /// T1b-U-c: Verifies the last dimension varies fastest and coordinates do not depend on dimension order.
    /// </summary>
    [Test]
    public void Read_ThreeDimensions_VariesLastDimensionFastest()
    {
        Dictionary<string, JsonStatCell> cells = Read(
            """
            {"id":["b","c","a"],"size":[2,1,2],
             "dimension":{
               "b":{"category":{"index":["b1","b2"]}},
               "c":{"category":{"index":["c1"]}},
               "a":{"category":{"index":["a1","a2"]}}},
             "value":[0,1,2,3]}
            """);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(cells, Has.Count.EqualTo(4));
            Assert.That(cells["a=a1|b=b1|c=c1"].Value, Is.EqualTo(0));
            Assert.That(cells["a=a2|b=b1|c=c1"].Value, Is.EqualTo(1));
            Assert.That(cells["a=a1|b=b2|c=c1"].Value, Is.EqualTo(2));
            Assert.That(cells["a=a2|b=b2|c=c1"].Value, Is.EqualTo(3));
        }
    }

    /// <summary>
    /// T1b-U-d: Verifies status is read by cell index from an object or an array, and is null when absent.
    /// </summary>
    [TestCase("""{"1":"."}""")]
    [TestCase("""[null,"."]""")]
    public void Read_WithStatus_ReturnsStatusByCellIndex(string status)
    {
        Dictionary<string, JsonStatCell> cells = Read(
            """{"id":["d"],"size":[2],"dimension":{"d":{"category":{"index":["a","b"]}}},"value":[1,null],"status":STATUS}"""
                .Replace("STATUS", status, StringComparison.Ordinal));

        using (Assert.EnterMultipleScope())
        {
            Assert.That(cells["d=a"].Status, Is.Null);
            Assert.That(cells["d=b"].Status, Is.EqualTo("."));
            Assert.That(cells["d=b"].Value, Is.Null);
        }
    }

    /// <summary>
    /// T1b-U-d: Verifies a dataset without status returns null status for every cell.
    /// </summary>
    [Test]
    public void Read_WithoutStatus_ReturnsNullStatus()
    {
        Dictionary<string, JsonStatCell> cells = Read(
            """{"id":["d"],"size":[2],"dimension":{"d":{"category":{"index":["a","b"]}}},"value":[1,2]}""");

        Assert.That(cells.Values.Select(cell => cell.Status), Is.All.Null);
    }

    /// <summary>
    /// T1b-U-e: Verifies the comparison reports a difference for each mutated dataset, and none for an identical one.
    /// </summary>
    [TestCase("""{"id":["d"],"size":[2],"dimension":{"d":{"category":{"index":["a","b"]}}},"value":[null,1],"status":{"1":"."}}""",
        TestName = "Compare_ReversedValues_ReportsDifference")]
    [TestCase("""{"id":["d"],"size":[2],"dimension":{"d":{"category":{"index":["a","b"]}}},"value":[1,0],"status":{"1":"."}}""",
        TestName = "Compare_NullReplacedByZero_ReportsDifference")]
    [TestCase("""{"id":["d"],"size":[2],"dimension":{"d":{"category":{"index":["a","b"]}}},"value":[1,null]}""",
        TestName = "Compare_DroppedStatus_ReportsDifference")]
    [TestCase("""{"id":["d"],"size":[2],"dimension":{"d":{"category":{"index":["a","c"]}}},"value":[1,null],"status":{"1":"."}}""",
        TestName = "Compare_DifferentCoordinates_ReportsDifference")]
    public void Compare_MutatedDataset_ReportsDifference(string mutated)
    {
        Dictionary<string, JsonStatCell> expected = Read(Baseline);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(JsonStatCoordinates.Compare(expected, Read(Baseline)), Is.Empty);
            Assert.That(JsonStatCoordinates.Compare(expected, Read(mutated)), Is.Not.Empty);
        }
    }

    private static Dictionary<string, JsonStatCell> Read(string json)
    {
        using JsonDocument document = JsonDocument.Parse(json);
        return JsonStatCoordinates.Read(document.RootElement);
    }
}
