using System.Collections.Concurrent;
using System.Threading.Channels;
using ECommerceAnalytics.Api.Background;
using ECommerceAnalytics.Application.Analytics.Revenue.Summary;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace ECommerceAnalytics.IntegrationTests.Background;

public sealed class RevenueSummaryRefreshWorkerTests
{
    [Theory]
    [InlineData(false, "Development")]
    [InlineData(true, "Testing")]
    public async Task Disabled_or_Testing_worker_does_not_refresh_or_schedule(
        bool enabled, string environment)
    {
        await using var harness = new Harness(enabled, environment);
        await harness.StartAsync();
        await harness.Worker.ExecuteTask!.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Equal(0, harness.Probe.Started);
        Assert.Equal(0, harness.Clock.TimersCreated);
        Assert.Contains(harness.Logger.Events, e => e.Id == RevenueSummaryWorkerEvents.Disabled.Id);
    }

    [Fact]
    public async Task Startup_is_nonblocking_and_delay_follows_completion_with_a_new_scope()
    {
        await using var harness = new Harness();
        await harness.StartAsync(); // Must return while the first refresh is still pending.
        var first = await harness.Probe.NextAsync();
        Assert.False(first.Completion.Task.IsCompleted);
        Assert.Equal(TimeSpan.FromMinutes(2), first.Timeout);
        Assert.True(first.Token.CanBeCanceled);
        Assert.Equal(0, harness.Clock.TimersCreated);
        Assert.Equal(1, harness.Probe.Started);
        Assert.Equal(1, harness.Probe.Active);

        first.Succeed();
        var delay = await harness.Clock.NextAsync();
        Assert.True(first.Owner.Disposed);
        Assert.Equal(0, harness.Probe.Active);
        Assert.Equal(TimeSpan.FromMinutes(5), delay.DueTime);
        Assert.Equal(Timeout.InfiniteTimeSpan, delay.Period);
        Assert.Equal(1, harness.Probe.Started); // No next attempt until the delay fires.

        Assert.True(delay.Fire());
        var second = await harness.Probe.NextAsync();
        Assert.NotEqual(first.Owner.Id, second.Owner.Id);
        Assert.Equal(1, harness.Probe.MaxActive);
        second.Succeed();
        var idleDelay = await harness.Clock.NextAsync();
        await harness.StopAsync();

        Assert.True(second.Owner.Disposed);
        Assert.True(idleDelay.Disposed);
        Assert.Equal(2, harness.Probe.Started);
        Assert.Contains(harness.Logger.Events, e => e.Id == RevenueSummaryWorkerEvents.Stopped.Id);
    }

    [Fact]
    public async Task Skip_timeout_and_failure_each_wait_then_allow_the_next_attempt()
    {
        await using var harness = new Harness();
        await harness.StartAsync();

        var skipped = await harness.Probe.NextAsync();
        skipped.Completion.TrySetResult(new RevenueSummaryRefreshResult(
            RevenueSummaryRefreshStatus.SkippedAlreadyRunning,
            null, null, null, null, TimeSpan.Zero));
        var afterSkip = await harness.Clock.NextAsync();
        Assert.Contains(harness.Logger.Events, e => e.Id == RevenueSummaryWorkerEvents.Skipped.Id);
        Assert.Equal(1, harness.Probe.Started);
        Assert.True(skipped.Owner.Disposed);

        Assert.True(afterSkip.Fire());
        var timedOut = await harness.Probe.NextAsync();
        timedOut.Completion.TrySetException(new TimeoutException("Synthetic refresh timeout."));
        var afterTimeout = await harness.Clock.NextAsync();
        Assert.Contains(harness.Logger.Events, e => e.Id == RevenueSummaryWorkerEvents.TimedOut.Id);
        Assert.Equal(2, harness.Probe.Started);
        Assert.True(timedOut.Owner.Disposed);

        Assert.True(afterTimeout.Fire());
        var failed = await harness.Probe.NextAsync();
        failed.Completion.TrySetException(new InvalidOperationException("Synthetic refresh failure."));
        var afterFailure = await harness.Clock.NextAsync();
        Assert.Contains(harness.Logger.Events, e => e.Id == RevenueSummaryWorkerEvents.Failed.Id);
        Assert.Equal(3, harness.Probe.Started);
        Assert.True(failed.Owner.Disposed);

        Assert.True(afterFailure.Fire());
        var recovered = await harness.Probe.NextAsync();
        recovered.Succeed();
        var afterSuccess = await harness.Clock.NextAsync();
        Assert.Contains(harness.Logger.Events, e => e.Id == RevenueSummaryWorkerEvents.Succeeded.Id);
        Assert.True(recovered.Owner.Disposed);
        Assert.Equal(4, harness.Probe.Started);
        Assert.Equal(1, harness.Probe.MaxActive);
        Assert.Equal(TimeSpan.FromMinutes(5), afterSuccess.DueTime);
        await harness.StopAsync();
    }

    [Fact]
    public async Task Host_cancellation_reaches_active_refresh_and_disposes_its_scope()
    {
        await using var harness = new Harness();
        await harness.StartAsync();
        var active = await harness.Probe.NextAsync();
        await harness.StopAsync();

        Assert.True(active.Token.IsCancellationRequested);
        Assert.True(active.Owner.Disposed);
        Assert.Equal(0, harness.Probe.Active);
        Assert.Equal(0, harness.Clock.TimersCreated);
        Assert.DoesNotContain(harness.Logger.Events, e => e.Id == RevenueSummaryWorkerEvents.Failed.Id);
        Assert.Contains(harness.Logger.Events, e => e.Id == RevenueSummaryWorkerEvents.Stopped.Id);
    }

    [Theory]
    [InlineData("max-age-zero")]
    [InlineData("interval-zero")]
    [InlineData("timeout-zero")]
    [InlineData("interval-too-large")]
    [InlineData("timeout-too-large")]
    public void Invalid_durations_are_rejected_by_startup_validator(string scenario)
    {
        var settings = new RevenueSummaryOptions();
        switch (scenario)
        {
            case "max-age-zero": settings.MaxSnapshotAge = TimeSpan.Zero; break;
            case "interval-zero": settings.RefreshInterval = TimeSpan.Zero; break;
            case "timeout-zero": settings.RefreshTimeout = TimeSpan.Zero; break;
            case "interval-too-large": settings.RefreshInterval = TimeSpan.FromDays(50); break;
            case "timeout-too-large": settings.RefreshTimeout = TimeSpan.FromDays(50); break;
            default: throw new ArgumentOutOfRangeException(nameof(scenario));
        }

        var result = new RevenueSummaryOptionsValidator().Validate(Options.DefaultName, settings);
        Assert.True(result.Failed);
        Assert.NotEmpty(result.Failures!);
    }

    [Fact]
    public void Defaults_are_disabled_and_match_the_documented_policy()
    {
        var settings = new RevenueSummaryOptions();
        Assert.False(settings.RefreshEnabled);
        Assert.Equal(TimeSpan.FromMinutes(5), settings.RefreshInterval);
        Assert.Equal(TimeSpan.FromMinutes(15), settings.MaxSnapshotAge);
        Assert.Equal(TimeSpan.FromMinutes(2), settings.RefreshTimeout);
        Assert.True(new RevenueSummaryOptionsValidator().Validate(Options.DefaultName, settings).Succeeded);
    }

    [Fact]
    public async Task Testing_API_host_suppresses_worker_even_if_configuration_enables_it()
    {
        var probe = new RefreshProbe();
        using var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Testing");
            // A syntactically valid placeholder. This test never opens a DB connection.
            builder.UseSetting("ConnectionStrings:AnalyticsDb",
                "Host=localhost;Database=ecommerce_analytics_tests;Username=worker_test");
            builder.ConfigureServices(services =>
            {
                services.PostConfigure<RevenueSummaryOptions>(settings =>
                {
                    settings.RefreshEnabled = true;
                    settings.RefreshInterval = TimeSpan.FromMinutes(5);
                    settings.MaxSnapshotAge = TimeSpan.FromMinutes(15);
                    settings.RefreshTimeout = TimeSpan.FromMinutes(2);
                });
                services.RemoveAll<IRevenueSummaryRefresher>();
                services.AddScoped<IRevenueSummaryRefresher>(_ => new ProbeRefresher(probe));
            });
        });
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("https://localhost"),
            AllowAutoRedirect = false
        });
        using var response = await client.GetAsync("/weatherforecast");
        Assert.Equal(System.Net.HttpStatusCode.OK, response.StatusCode);
        var worker = Assert.Single(factory.Services.GetServices<IHostedService>()
            .OfType<RevenueSummaryRefreshWorker>());
        await worker.ExecuteTask!.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(0, probe.Started);
    }

    private sealed class Harness : IAsyncDisposable
    {
        private readonly ServiceProvider _services;
        public RefreshProbe Probe { get; } = new();
        public ManualClock Clock { get; } = new();
        public CapturedLogger Logger { get; } = new();
        public RevenueSummaryRefreshWorker Worker { get; }

        public Harness(bool enabled = true, string environment = "Development")
        {
            var services = new ServiceCollection();
            services.AddScoped<IRevenueSummaryRefresher>(_ => new ProbeRefresher(Probe));
            _services = services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true });
            Worker = new RevenueSummaryRefreshWorker(
                _services.GetRequiredService<IServiceScopeFactory>(),
                Options.Create(new RevenueSummaryOptions { RefreshEnabled = enabled }),
                Clock, new TestEnvironment { EnvironmentName = environment }, Logger);
        }

        public Task StartAsync() =>
            Worker.StartAsync(CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(5));

        public async Task StopAsync()
        {
            await Worker.StopAsync(CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(5));
            if (Worker.ExecuteTask is not null)
            {
                await Worker.ExecuteTask.WaitAsync(TimeSpan.FromSeconds(5));
            }
        }

        public async ValueTask DisposeAsync()
        {
            try { await StopAsync(); }
            finally
            {
                Worker.Dispose();
                await _services.DisposeAsync();
            }
        }
    }

    private sealed class RefreshProbe
    {
        private readonly Channel<Attempt> _attempts = Channel.CreateUnbounded<Attempt>();
        private int _started, _active, _maxActive;
        public int Started => Volatile.Read(ref _started);
        public int Active => Volatile.Read(ref _active);
        public int MaxActive => Volatile.Read(ref _maxActive);
        public Task<Attempt> NextAsync() =>
            _attempts.Reader.ReadAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(5));

        public async Task<RevenueSummaryRefreshResult> RunAsync(
            ProbeRefresher owner, TimeSpan timeout, CancellationToken cancellationToken)
        {
            var active = Interlocked.Increment(ref _active);
            while (true)
            {
                var observed = Volatile.Read(ref _maxActive);
                if (observed >= active || Interlocked.CompareExchange(ref _maxActive, active, observed) == observed)
                {
                    break;
                }
            }
            Interlocked.Increment(ref _started);
            var attempt = new Attempt(owner, timeout, cancellationToken);
            _attempts.Writer.TryWrite(attempt);
            try { return await attempt.Completion.Task.WaitAsync(cancellationToken); }
            finally { Interlocked.Decrement(ref _active); }
        }
    }

    private sealed class ProbeRefresher(RefreshProbe probe) : IRevenueSummaryRefresher, IAsyncDisposable
    {
        private int _disposed;
        public Guid Id { get; } = Guid.NewGuid();
        public bool Disposed => Volatile.Read(ref _disposed) != 0;
        public Task<RevenueSummaryRefreshResult> RefreshAsync(
            TimeSpan timeout, CancellationToken cancellationToken = default) =>
            probe.RunAsync(this, timeout, cancellationToken);

        public ValueTask DisposeAsync()
        {
            Interlocked.Exchange(ref _disposed, 1);
            return ValueTask.CompletedTask;
        }
    }

    private sealed record Attempt(
        ProbeRefresher Owner, TimeSpan Timeout, CancellationToken Token)
    {
        public TaskCompletionSource<RevenueSummaryRefreshResult> Completion { get; } =
            new(TaskCreationOptions.RunContinuationsAsynchronously);

        public void Succeed()
        {
            var now = DateTimeOffset.UtcNow;
            Assert.True(Completion.TrySetResult(new RevenueSummaryRefreshResult(
                RevenueSummaryRefreshStatus.Succeeded, RevenueSummaryRefreshMode.Concurrent,
                1, now, now, TimeSpan.Zero)));
        }
    }

    private sealed class ManualClock : TimeProvider
    {
        private readonly Channel<ManualTimer> _timers = Channel.CreateUnbounded<ManualTimer>();
        private int _timersCreated;
        public int TimersCreated => Volatile.Read(ref _timersCreated);
        public Task<ManualTimer> NextAsync() =>
            _timers.Reader.ReadAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(5));

        public override ITimer CreateTimer(
            TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        {
            var timer = new ManualTimer(callback, state, dueTime, period);
            Interlocked.Increment(ref _timersCreated);
            _timers.Writer.TryWrite(timer);
            return timer;
        }
    }

    private sealed class ManualTimer(
        TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period) : ITimer
    {
        private int _disposed, _fired;
        public TimeSpan DueTime { get; private set; } = dueTime;
        public TimeSpan Period { get; private set; } = period;
        public bool Disposed => Volatile.Read(ref _disposed) != 0;

        public bool Fire()
        {
            if (Disposed || Interlocked.CompareExchange(ref _fired, 1, 0) != 0) { return false; }
            callback(state);
            return true;
        }

        public bool Change(TimeSpan nextDueTime, TimeSpan nextPeriod)
        {
            if (Disposed) { return false; }
            DueTime = nextDueTime;
            Period = nextPeriod;
            Interlocked.Exchange(ref _fired, 0);
            return true;
        }

        public void Dispose() => Interlocked.Exchange(ref _disposed, 1);
        public ValueTask DisposeAsync()
        {
            Dispose();
            return ValueTask.CompletedTask;
        }
    }

    private sealed class CapturedLogger : ILogger<RevenueSummaryRefreshWorker>
    {
        private readonly ConcurrentQueue<LoggedEvent> _events = new();
        public LoggedEvent[] Events => _events.ToArray();
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;
        public void Log<TState>(
            LogLevel logLevel, EventId eventId, TState state, Exception? exception,
            Func<TState, Exception?, string> formatter) =>
            _events.Enqueue(new LoggedEvent(eventId.Id, formatter(state, exception)));
    }

    private sealed record LoggedEvent(int Id, string Message);

    private sealed class TestEnvironment : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = "Development";
        public string ApplicationName { get; set; } = "WorkerTests";
        public string ContentRootPath { get; set; } = AppContext.BaseDirectory;
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }
}
