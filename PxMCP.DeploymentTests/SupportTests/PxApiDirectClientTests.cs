using PxMCP.DeploymentTests.Support;

namespace PxMCP.DeploymentTests.SupportTests;

/// <summary>
/// Verifies that the direct PX API client rejects invalid route values before any request is sent.
/// </summary>
[TestFixture]
[Category("T1b-Support")]
public class PxApiDirectClientTests
{
    /// <summary>Verifies that database identifiers outside PxMCP's identifier rules are rejected.</summary>
    [TestCase("")]
    [TestCase("..")]
    [TestCase("Stat_Fin")]
    [TestCase("Stat-Fin")]
    [TestCase("Stat.Fin")]
    [TestCase("Stat/Fin")]
    [TestCase("StatFin\n")]
    public void PostData_InvalidDatabase_ThrowsArgumentException(string database)
    {
        using PxApiDirectClient client = new();

        Assert.ThrowsAsync<ArgumentException>(
            () => client.PostDataAsync(database, "11ra", [], "fi"));
    }

    /// <summary>Verifies that table identifiers outside PxMCP's identifier rules are rejected.</summary>
    [TestCase("")]
    [TestCase("..")]
    [TestCase("11.ra")]
    [TestCase("11/ra")]
    [TestCase("11ra\n")]
    public void PostData_InvalidTable_ThrowsArgumentException(string table)
    {
        using PxApiDirectClient client = new();

        Assert.ThrowsAsync<ArgumentException>(
            () => client.PostDataAsync("StatFin", table, [], "fi"));
    }

    /// <summary>Verifies that identifiers longer than 50 characters are rejected.</summary>
    [Test]
    public void PostData_OverlongIdentifier_ThrowsArgumentException()
    {
        using PxApiDirectClient client = new();
        string overlong = new('a', 51);

        using (Assert.EnterMultipleScope())
        {
            Assert.ThrowsAsync<ArgumentException>(() => client.PostDataAsync(overlong, "11ra", [], "fi"));
            Assert.ThrowsAsync<ArgumentException>(() => client.PostDataAsync("StatFin", overlong, [], "fi"));
        }
    }
}
