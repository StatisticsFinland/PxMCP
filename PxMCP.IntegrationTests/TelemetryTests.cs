using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Microsoft.OpenTelemetry;

namespace PxMCP.IntegrationTests;

/// <summary>
/// Verifies PxMCP's optional telemetry registration without starting SDK providers.
/// </summary>
[TestFixture]
public sealed class TelemetryTests
{
    [Test]
    public void Telemetry_DisablesHttpClientInstrumentation()
    {
        MicrosoftOpenTelemetryOptions options = new();

        Program.ConfigureTelemetry(options, "InstrumentationKey=00000000-0000-0000-0000-000000000001");

        Assert.That(options.Instrumentation.EnableHttpClientInstrumentation, Is.False);
    }

    [TestCase(true, true, true)]
    [TestCase(true, false, false)]
    [TestCase(false, true, false)]
    public void Telemetry_RegistersOnlyWhenEnabledAndConfigured(
        bool enabled, bool hasConnectionString, bool expectedRegistration)
    {
        WebApplicationBuilder builder = WebApplication.CreateBuilder(new WebApplicationOptions
        {
            EnvironmentName = "Testing"
        });
        builder.Configuration.Sources.Clear();
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["AzureMonitor:Enabled"] = enabled.ToString(),
            ["AzureMonitor:ConnectionString"] = hasConnectionString
                ? "InstrumentationKey=00000000-0000-0000-0000-000000000001"
                : null
        });
        builder.Logging.ClearProviders();

        Program.AddTelemetry(builder);

        bool registered = builder.Services.Any(service => service.ServiceType == typeof(ILoggerProvider));
        Assert.That(registered, Is.EqualTo(expectedRegistration));
    }

    [Test]
    public void TestApplicationBuilder_DisablesTelemetryDespiteEnabledConfiguration()
    {
        WebApplicationBuilder builder = TestApplicationBuilder.Create(new()
        {
            ["AzureMonitor:Enabled"] = "true",
            ["APPLICATIONINSIGHTS_CONNECTION_STRING"] = "InstrumentationKey=00000000-0000-0000-0000-000000000001"
        });
        builder.Logging.ClearProviders();

        Program.AddTelemetry(builder);

        Assert.That(builder.Services.Any(service => service.ServiceType == typeof(ILoggerProvider)), Is.False);
    }
}
