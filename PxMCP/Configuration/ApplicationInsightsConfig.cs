namespace PxMCP.Configuration;

/// <summary>
/// Configuration for Application Insights telemetry.
/// </summary>
public sealed class ApplicationInsightsConfig
{
    /// <summary>
    /// Configuration section containing Application Insights settings.
    /// </summary>
    public const string SectionName = "ApplicationInsights";

    /// <summary>
    /// Gets the connection string, preferring the configured environment variable.
    /// </summary>
    public string? ConnectionString { get; }

    /// <summary>
    /// Gets whether Application Insights is enabled in configuration.
    /// </summary>
    public bool Enabled { get; }

    /// <summary>
    /// Gets the telemetry sampling ratio, from 0 through 1.
    /// </summary>
    public float SamplingRatio { get; }

    /// <summary>
    /// Gets whether log sampling follows the trace-based sampler.
    /// </summary>
    public bool EnableTraceBasedLogsSampler { get; }

    /// <summary>
    /// Gets whether Application Insights has been enabled and has a connection string.
    /// </summary>
    public bool IsEnabled => Enabled && !string.IsNullOrEmpty(ConnectionString);

    /// <summary>
    /// Creates Application Insights settings from a configuration section.
    /// </summary>
    /// <param name="configurationSection">The Application Insights configuration section.</param>
    /// <param name="envVarName">The environment variable that overrides the configured connection string.</param>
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
