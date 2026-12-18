using System.Net;
using ModelContextProtocol.Client;
using PxMCP.DeploymentTests.Support;

namespace PxMCP.DeploymentTests;

/// <summary>
/// T1b checklist item 1: the endpoint is reachable and the tested version is reported.
/// </summary>
[TestFixture]
[Category("T1b")]
public class EndpointTests : DeploymentFixture
{
    /// <summary>
    /// T1b-01-a: Verifies that the health check returns HTTP 200 with the body <c>Healthy</c>.
    /// </summary>
    [Test]
    public async Task Health_ReturnsHealthy()
    {
        Uri? healthUri = GetHealthUri();
        if (healthUri is null)
            Assert.Ignore("Health URL cannot be derived; set PXMCP_HEALTH_URL.");

        using HttpResponseMessage response = await SendGetAsync(healthUri);
        string body = await response.Content.ReadAsStringAsync();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            Assert.That(body == "Healthy", Is.True, "Health endpoint did not return Healthy.");
        }
    }

    /// <summary>
    /// T1b-01-b: Records the target kind, server version, PX API address and UTC timestamp of the run. No assertions.
    /// </summary>
    [Test]
    public async Task RunInfo_ReportsRunDetails()
    {
        McpClient client = await GetClientAsync();

        RunInfo.Write(IsLocalTarget, client.ServerInfo);
    }
}
