using PxMCP.DeploymentTests.Support;

namespace PxMCP.DeploymentTests.SupportTests;

/// <summary>
/// Verifies request pacing without network access or real delays.
/// </summary>
[TestFixture]
[Category("T1b-Support")]
public class RequestPacerTests
{
    /// <summary>Verifies that requests wait only for the remaining minimum interval.</summary>
    [TestCase(0, 1000)]
    [TestCase(400, 600)]
    [TestCase(1000, 0)]
    [TestCase(1500, 0)]
    public async Task ExecuteAsync_ElapsedTime_WaitsOnlyForRemainder(int elapsedMilliseconds, int expectedDelayMilliseconds)
    {
        TestClock clock = new();
        List<TimeSpan> delays = [];
        RequestPacer pacer = new(clock, duration =>
        {
            delays.Add(duration);
            clock.Advance(duration);
            return Task.CompletedTask;
        });

        int first = await pacer.ExecuteAsync(() => Task.FromResult(1));
        Assert.That(delays, Is.Empty, "The first request must not be delayed.");
        clock.Advance(TimeSpan.FromMilliseconds(elapsedMilliseconds));
        long secondStart = -1;
        int second = await pacer.ExecuteAsync(() =>
        {
            secondStart = clock.GetTimestamp();
            return Task.FromResult(2);
        });

        using (Assert.EnterMultipleScope())
        {
            Assert.That(first, Is.EqualTo(1));
            Assert.That(second, Is.EqualTo(2));
            Assert.That(delays.Sum(duration => duration.TotalMilliseconds), Is.EqualTo(expectedDelayMilliseconds));
            Assert.That(secondStart, Is.GreaterThanOrEqualTo(TimeSpan.FromSeconds(1).Ticks));
        }
    }

    /// <summary>Verifies that a request completes before another request starts.</summary>
    [Test]
    public async Task ExecuteAsync_ConcurrentRequests_DoesNotOverlap()
    {
        TestClock clock = new();
        RequestPacer pacer = new(clock, duration =>
        {
            clock.Advance(duration);
            return Task.CompletedTask;
        });
        TaskCompletionSource<int> firstCompletion = new(TaskCreationOptions.RunContinuationsAsynchronously);
        bool secondStarted = false;
        Task<int> first = pacer.ExecuteAsync(() => firstCompletion.Task);
        Task<int> second = pacer.ExecuteAsync(() =>
        {
            secondStarted = true;
            return Task.FromResult(2);
        });

        Assert.That(secondStarted, Is.False);
        firstCompletion.SetResult(1);
        await Task.WhenAll(first, second);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(secondStarted, Is.True);
            Assert.That(clock.GetTimestamp(), Is.GreaterThanOrEqualTo(TimeSpan.FromSeconds(1).Ticks));
        }
    }

    /// <summary>Verifies that a failed request is not retried and the next request is still paced.</summary>
    [Test]
    public async Task ExecuteAsync_FailedRequest_DoesNotRetry()
    {
        TestClock clock = new();
        RequestPacer pacer = new(clock, duration =>
        {
            clock.Advance(duration);
            return Task.CompletedTask;
        });
        int attempts = 0;

        Assert.ThrowsAsync<InvalidOperationException>(async () => await pacer.ExecuteAsync<int>(() =>
        {
            attempts++;
            throw new InvalidOperationException("Request failed.");
        }));
        await pacer.ExecuteAsync(() => Task.FromResult(1));

        using (Assert.EnterMultipleScope())
        {
            Assert.That(attempts, Is.EqualTo(1));
            Assert.That(clock.GetTimestamp(), Is.GreaterThanOrEqualTo(TimeSpan.FromSeconds(1).Ticks));
        }
    }

    private sealed class TestClock : TimeProvider
    {
        private long _timestamp;

        public override long TimestampFrequency => TimeSpan.TicksPerSecond;

        public override long GetTimestamp() => _timestamp;

        public void Advance(TimeSpan duration) => _timestamp += duration.Ticks;
    }
}
