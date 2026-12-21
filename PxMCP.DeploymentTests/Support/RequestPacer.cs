namespace PxMCP.DeploymentTests.Support;

/// <summary>
/// Serializes and spaces requests that can reach the PX API.
/// </summary>
internal sealed class RequestPacer(TimeProvider clock, Func<TimeSpan, Task> delay)
{
    // Space requests to reduce PX API 429 responses.
    private const int MinimumIntervalSeconds = 1;
    private readonly SemaphoreSlim _semaphore = new(1, 1);
    private long? _previousStart;

    /// <summary>
    /// Gets the shared pacer for all PX API-related requests in this test process.
    /// </summary>
    public static RequestPacer Shared { get; } = new(TimeProvider.System, Task.Delay);

    /// <summary>
    /// Runs one request after the preceding request has finished and the minimum start interval has elapsed.
    /// </summary>
    /// <typeparam name="T">The type of the request result.</typeparam>
    /// <param name="request">The request to execute once.</param>
    /// <returns>The request result.</returns>
    public async Task<T> ExecuteAsync<T>(Func<Task<T>> request)
    {
        await _semaphore.WaitAsync();
        try
        {
            if (_previousStart is long previousStart)
            {
                TimeSpan remaining = TimeSpan.FromSeconds(MinimumIntervalSeconds) - clock.GetElapsedTime(previousStart);
                while (remaining > TimeSpan.Zero)
                {
                    await delay(remaining);
                    remaining = TimeSpan.FromSeconds(MinimumIntervalSeconds) - clock.GetElapsedTime(previousStart);
                }
            }

            _previousStart = clock.GetTimestamp();
            return await request();
        }
        finally
        {
            _semaphore.Release();
        }
    }
}
