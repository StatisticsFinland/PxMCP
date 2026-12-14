using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.Configuration;

namespace PxMCP.IntegrationTests;

internal static class TestApplicationBuilder
{
    internal static WebApplicationBuilder Create(Dictionary<string, string?> configuration)
    {
        WebApplicationBuilder builder = WebApplication.CreateBuilder(new WebApplicationOptions
        {
            EnvironmentName = "Testing"
        });
        builder.Configuration.Sources.Clear();
        builder.Configuration.AddInMemoryCollection(configuration);
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["AzureMonitor:Enabled"] = "false"
        });
        return builder;
    }
}
