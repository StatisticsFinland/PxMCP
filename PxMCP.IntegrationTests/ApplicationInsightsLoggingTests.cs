using System.Net;
using Azure.Core.Pipeline;
using Azure.Monitor.OpenTelemetry.Exporter;
using Microsoft.AspNetCore.Builder;
using Microsoft.ApplicationInsights.AspNetCore.Extensions;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using OpenTelemetry;
using OpenTelemetry.Logs;
using OpenTelemetry.Resources;
using PxMCP.Configuration;

namespace PxMCP.IntegrationTests;

[TestFixture]
[NonParallelizable]
public sealed class ApplicationInsightsLoggingTests
{
    // Statsbeat probes Azure instance metadata unless a known host is declared.
    // SDK 3.1.2 has no opt-out covering every path, so tests declare a synthetic host.
    private const string ResourceProviderVariable = "AKS_ARM_NAMESPACE_ID";
    private string? _previousResourceProvider;

    [OneTimeSetUp]
    public void DeclareSyntheticResourceProvider()
    {
        _previousResourceProvider = Environment.GetEnvironmentVariable(ResourceProviderVariable);
        Environment.SetEnvironmentVariable(ResourceProviderVariable, "pxmcp-integration-tests");
    }

    [OneTimeTearDown]
    public void RestoreResourceProvider() =>
        Environment.SetEnvironmentVariable(ResourceProviderVariable, _previousResourceProvider);

    [TestCase("Trace", 3)]
    [TestCase("Information", 2)]
    [TestCase("Warning", 1)]
    public async Task ApplicationInsights_UsesConfiguredLogLevelAndDisablesDependencyTracking(
        string minimumLevel, int expectedCount)
    {
        CaptureProcessor processor = new();
        await using WebApplication app = CreateTelemetryApplication(processor, new()
        {
            ["Logging:OpenTelemetry:LogLevel:Default"] = minimumLevel
        });

        ILoggerProvider[] providers = app.Services.GetServices<ILoggerProvider>().ToArray();
        ApplicationInsightsServiceOptions applicationInsightsOptions =
            app.Services.GetRequiredService<IOptions<ApplicationInsightsServiceOptions>>().Value;
        ILogger logger = app.Services.GetRequiredService<ILoggerFactory>().CreateLogger("ApplicationInsightsLoggingTests");
        logger.LogTrace("Trace test event.");
        logger.LogInformation("Information test event.");
        logger.LogWarning("Warning test event.");

        using (Assert.EnterMultipleScope())
        {
            Assert.That(providers.OfType<OpenTelemetryLoggerProvider>().ToArray(), Has.Length.EqualTo(1));
            Assert.That(processor.Levels, Has.Count.EqualTo(expectedCount));
            Assert.That(processor.Levels, Does.Contain(LogLevel.Warning));
            Assert.That(applicationInsightsOptions.EnableDependencyTrackingTelemetryModule, Is.False);
        }
    }

    [Test]
    public async Task ApplicationInsights_DoesNotRegisterProviderWithoutConnectionString()
    {
        CaptureProcessor processor = new();
        await using WebApplication app = CreateTelemetryApplication(processor, new()
        {
            ["ApplicationInsights:ConnectionString"] = null
        });

        ILoggerProvider[] providers = app.Services.GetServices<ILoggerProvider>().ToArray();

        Assert.That(providers.OfType<OpenTelemetryLoggerProvider>(), Is.Empty);
    }

    [Test]
    public async Task ApplicationInsights_CanBeDisabledEvenWhenConnectionStringIsConfigured()
    {
        CaptureProcessor processor = new();
        await using WebApplication app = CreateTelemetryApplication(processor, new()
        {
            ["ApplicationInsights:Enabled"] = "false"
        });

        ILoggerProvider[] providers = app.Services.GetServices<ILoggerProvider>().ToArray();

        Assert.That(providers.OfType<OpenTelemetryLoggerProvider>(), Is.Empty);
    }

    private static WebApplication CreateTelemetryApplication(
        CaptureProcessor processor, Dictionary<string, string?> overrides)
    {
        Dictionary<string, string?> values = new()
        {
            ["ApplicationInsights:ConnectionString"] =
                $"InstrumentationKey={Guid.NewGuid():D};IngestionEndpoint=http://127.0.0.1",
            ["Logging:OpenTelemetry:LogLevel:Default"] = "Information"
        };
        foreach (KeyValuePair<string, string?> pair in overrides)
        {
            values[pair.Key] = pair.Value;
        }

        WebApplicationBuilder builder = WebApplication.CreateBuilder(new WebApplicationOptions
        {
            EnvironmentName = "Testing"
        });
        builder.Configuration.Sources.Clear();
        builder.Configuration.AddInMemoryCollection(values);
        builder.Logging.ClearProviders();
        ApplicationInsightsConfig configuration = new(
            builder.Configuration.GetSection(ApplicationInsightsConfig.SectionName),
            "TEST_AI_" + Guid.NewGuid().ToString("N"));
        Program.AddApplicationInsights(builder.Logging, configuration);
        // The SDK's Azure VM resource detector otherwise probes the instance metadata endpoint.
        builder.Services.AddOpenTelemetry().ConfigureResource(resource => resource.Clear());
        builder.Services.Configure<OpenTelemetryLoggerOptions>(options => options.AddProcessor(processor));
        builder.Services.PostConfigure<AzureMonitorExporterOptions>(options =>
        {
            options.DisableOfflineStorage = true;
            options.EnableLiveMetrics = false;
            options.Transport = new HttpClientTransport(new HttpClient(new LocalTelemetryHandler()));
        });
        return builder.Build();
    }

    private sealed class CaptureProcessor : BaseProcessor<LogRecord>
    {
        public List<LogLevel> Levels { get; } = [];

        public override void OnEnd(LogRecord record) => Levels.Add(record.LogLevel);
    }

    private sealed class LocalTelemetryHandler : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("{}") });
    }
}
