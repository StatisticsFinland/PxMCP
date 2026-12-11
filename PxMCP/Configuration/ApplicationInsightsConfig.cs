namespace PxMCP.Configuration;

/// <summary>
/// Configuration for Application Insights telemetry.
/// </summary>
public sealed class ApplicationInsightsConfig
{
    public const string SectionName = "ApplicationInsights";

    public string? ConnectionString { get; }
    public bool Enabled { get; }
    public float SamplingRatio { get; }
    public bool EnableTraceBasedLogsSampler { get; }

    public bool IsEnabled => Enabled && !string.IsNullOrEmpty(ConnectionString);

    public ApplicationInsightsConfig(
        IConfigurationSection configurationSection,
        string envVarName = "APPLICATIONINSIGHTS_CONNECTION_STRING")
    {
        Enabled = configurationSection.GetValue(nameof(Enabled), true);
        ConnectionString = Enabled
            ? Environment.GetEnvironmentVariable(envVarName) ?? configurationSection.GetValue<string>(nameof(ConnectionString))
            : null;

        float ratio = configurationSection.GetValue(nameof(SamplingRatio), 1f);
        SamplingRatio = float.IsFinite(ratio) && ratio is >= 0 and <= 1 ? ratio : 1f;
        EnableTraceBasedLogsSampler = configurationSection.GetValue(nameof(EnableTraceBasedLogsSampler), false);
    }
}
