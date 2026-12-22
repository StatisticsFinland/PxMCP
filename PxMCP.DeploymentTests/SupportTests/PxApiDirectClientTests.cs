using System.Net;
using System.Text.Json;
using PxMCP.DeploymentTests.Support;

namespace PxMCP.DeploymentTests.SupportTests;

/// <summary>
/// Verifies the direct PX API client without network access, using a stub message handler and a pacer that does not wait.
/// </summary>
[TestFixture]
[Category("T1b-Support")]
public class PxApiDirectClientTests
{
    private const string SecretText = "SECRET-TOKEN";

    /// <summary>Verifies that database identifiers outside PxMCP's identifier rules are rejected before any request.</summary>
    [TestCase("")]
    [TestCase("..")]
    [TestCase("Stat_Fin")]
    [TestCase("Stat-Fin")]
    [TestCase("Stat.Fin")]
    [TestCase("Stat/Fin")]
    [TestCase("StatFin\n")]
    public void PostData_InvalidDatabase_ThrowsArgumentExceptionWithoutRequest(string database)
    {
        StubHandler handler = new(HttpStatusCode.OK, "{}");
        using PxApiDirectClient client = CreateClient(handler);

        Assert.ThrowsAsync<ArgumentException>(() => client.PostDataAsync(database, "11ra", [], "fi"));

        Assert.That(handler.RequestCount, Is.Zero);
    }

    /// <summary>Verifies that table identifiers outside PxMCP's identifier rules are rejected before any request.</summary>
    [TestCase("")]
    [TestCase("..")]
    [TestCase("../x")]
    [TestCase("11.ra")]
    [TestCase("11/ra")]
    [TestCase("11ra\n")]
    public void PostData_InvalidTable_ThrowsArgumentExceptionWithoutRequest(string table)
    {
        StubHandler handler = new(HttpStatusCode.OK, "{}");
        using PxApiDirectClient client = CreateClient(handler);

        Assert.ThrowsAsync<ArgumentException>(() => client.PostDataAsync("StatFin", table, [], "fi"));

        Assert.That(handler.RequestCount, Is.Zero);
    }

    /// <summary>Verifies that identifiers longer than 50 characters are rejected before any request.</summary>
    [Test]
    public void PostData_OverlongIdentifier_ThrowsArgumentExceptionWithoutRequest()
    {
        StubHandler handler = new(HttpStatusCode.OK, "{}");
        using PxApiDirectClient client = CreateClient(handler);
        string overlong = new('a', 51);

        using (Assert.EnterMultipleScope())
        {
            Assert.ThrowsAsync<ArgumentException>(() => client.PostDataAsync(overlong, "11ra", [], "fi"));
            Assert.ThrowsAsync<ArgumentException>(() => client.PostDataAsync("StatFin", overlong, [], "fi"));
            Assert.That(handler.RequestCount, Is.Zero);
        }
    }

    /// <summary>Verifies that a 206 Partial Content response is rejected even when its body is valid JSON.</summary>
    [Test]
    public void PostData_PartialContent_ThrowsHttpRequestExceptionWithStatus()
    {
        StubHandler handler = new(HttpStatusCode.PartialContent, "{}");
        using PxApiDirectClient client = CreateClient(handler);

        HttpRequestException? exception = Assert.ThrowsAsync<HttpRequestException>(
            () => client.PostDataAsync("StatFin", "11ra", [], "fi"));

        Assert.That(exception!.StatusCode, Is.EqualTo(HttpStatusCode.PartialContent));
    }

    /// <summary>Verifies that malformed JSON and non-object JSON produce a fixed message without response content.</summary>
    [TestCase("{\"" + SecretText + "\": ")]
    [TestCase("null")]
    [TestCase("[\"" + SecretText + "\"]")]
    public void PostData_UnusableJson_ThrowsFixedMessageWithoutResponseContent(string body)
    {
        StubHandler handler = new(HttpStatusCode.OK, body);
        using PxApiDirectClient client = CreateClient(handler);

        HttpRequestException? exception = Assert.ThrowsAsync<HttpRequestException>(
            () => client.PostDataAsync("StatFin", "11ra", [], "fi"));

        using (Assert.EnterMultipleScope())
        {
            Assert.That(exception!.Message, Is.EqualTo("PX API returned malformed JSON."));
            Assert.That(exception.InnerException, Is.Null);
            Assert.That(exception.ToString(), Does.Not.Contain(SecretText));
        }
    }

    /// <summary>Verifies that a successful response containing a JSON object is returned.</summary>
    [Test]
    public async Task PostData_ValidJsonObject_ReturnsObject()
    {
        StubHandler handler = new(HttpStatusCode.OK, """{"id":["d"]}""");
        using PxApiDirectClient client = CreateClient(handler);

        JsonElement result = await client.PostDataAsync("StatFin", "11ra", [], "fi");

        using (Assert.EnterMultipleScope())
        {
            Assert.That(result.ValueKind, Is.EqualTo(JsonValueKind.Object));
            Assert.That(result.GetProperty("id")[0].GetString(), Is.EqualTo("d"));
            Assert.That(handler.RequestCount, Is.EqualTo(1));
        }
    }

    private static PxApiDirectClient CreateClient(StubHandler handler)
    {
        RequestPacer pacer = new(TimeProvider.System, _ => Task.CompletedTask);
        return new(handler, pacer, "https://px.test/beta");
    }

    private sealed class StubHandler(HttpStatusCode statusCode, string body) : HttpMessageHandler
    {
        public int RequestCount { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request, CancellationToken cancellationToken)
        {
            RequestCount++;
            return Task.FromResult(new HttpResponseMessage(statusCode) { Content = new StringContent(body) });
        }
    }
}
