#nullable enable

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using NinjaBotCore.Services;
using Xunit;

namespace NinjaBotCore.Tests;

// The update loop runs unawaited from the service's constructor. A database that was unreachable for
// a few seconds at startup once threw out of its startup checks, the task ended unseen, and token
// prices stood still until the next restart.
public class WowStaticDataStartupTests
{
    private static readonly TimeSpan[] NoWait = { TimeSpan.Zero, TimeSpan.Zero };

    [Fact]
    public async Task Price_updates_start_when_the_startup_checks_never_succeed()
    {
        var log = new ListLogger();
        var checks = 0;
        var pricesStarted = false;

        await WowStaticDataService.RunStartupThenPricesAsync(
            _ => { checks++; throw new InvalidOperationException("database is down"); },
            _ => { pricesStarted = true; return Task.CompletedTask; },
            NoWait, log, CancellationToken.None);

        Assert.True(pricesStarted);
        Assert.Equal(NoWait.Length + 1, checks);
        Assert.Single(log.Entries, e => e.Level == LogLevel.Error);
    }

    [Fact]
    public async Task Price_updates_start_after_the_startup_checks_succeed()
    {
        var order = new List<string>();

        await WowStaticDataService.RunStartupThenPricesAsync(
            _ => { order.Add("checks"); return Task.CompletedTask; },
            _ => { order.Add("prices"); return Task.CompletedTask; },
            NoWait, new ListLogger(), CancellationToken.None);

        Assert.Equal(new[] { "checks", "prices" }, order);
    }

    [Fact]
    public async Task A_step_that_fails_once_is_tried_again_and_no_error_is_logged()
    {
        var log = new ListLogger();
        var calls = 0;

        var finished = await WowStaticDataService.TryWithRetriesAsync(
            _ => ++calls == 1 ? throw new TimeoutException("first try") : Task.CompletedTask,
            NoWait, log, "startup check", CancellationToken.None);

        Assert.True(finished);
        Assert.Equal(2, calls);
        Assert.DoesNotContain(log.Entries, e => e.Level == LogLevel.Error);
        var warning = Assert.Single(log.Entries, e => e.Level == LogLevel.Warning);
        Assert.Contains("TimeoutException", warning.Message);
    }

    [Fact]
    public async Task A_step_that_keeps_failing_is_given_up_on_after_the_last_wait()
    {
        var log = new ListLogger();
        var calls = 0;

        var finished = await WowStaticDataService.TryWithRetriesAsync(
            _ => { calls++; throw new InvalidOperationException("still down"); },
            NoWait, log, "startup check", CancellationToken.None);

        Assert.False(finished);
        Assert.Equal(3, calls);
        Assert.Equal(2, log.Entries.Count(e => e.Level == LogLevel.Warning));
        var error = Assert.Single(log.Entries, e => e.Level == LogLevel.Error);
        Assert.IsType<InvalidOperationException>(error.Exception);
    }

    [Fact]
    public async Task A_step_with_no_waits_configured_is_tried_once()
    {
        var calls = 0;

        var finished = await WowStaticDataService.TryWithRetriesAsync(
            _ => { calls++; throw new InvalidOperationException(); },
            Array.Empty<TimeSpan>(), new ListLogger(), "startup check", CancellationToken.None);

        Assert.False(finished);
        Assert.Equal(1, calls);
    }

    [Fact]
    public async Task The_callers_cancellation_gets_out_and_stops_the_retries()
    {
        using var cancel = new CancellationTokenSource();
        var calls = 0;

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            WowStaticDataService.TryWithRetriesAsync(
                ct => { calls++; cancel.Cancel(); ct.ThrowIfCancellationRequested(); return Task.CompletedTask; },
                NoWait, new ListLogger(), "startup check", cancel.Token));

        Assert.Equal(1, calls);
    }

    [Fact]
    public async Task A_timeout_inside_the_step_is_a_failure_to_retry_not_a_cancellation()
    {
        var calls = 0;

        var finished = await WowStaticDataService.TryWithRetriesAsync(
            _ => ++calls == 1 ? throw new TaskCanceledException("request timed out") : Task.CompletedTask,
            NoWait, new ListLogger(), "startup check", CancellationToken.None);

        Assert.True(finished);
        Assert.Equal(2, calls);
    }

    [Fact]
    public async Task Cancelling_during_a_wait_ends_the_retries()
    {
        using var cancel = new CancellationTokenSource();
        var calls = 0;

        var run = WowStaticDataService.TryWithRetriesAsync(
            _ => { calls++; throw new InvalidOperationException(); },
            new[] { TimeSpan.FromMinutes(10) }, new ListLogger(), "startup check", cancel.Token);
        cancel.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => run);
        Assert.Equal(1, calls);
    }

    [Fact]
    public void The_waits_cover_a_database_restart_without_holding_prices_back_for_long()
    {
        var total = WowStaticDataService.StartupCheckRetryDelays.Aggregate(TimeSpan.Zero, (sum, wait) => sum + wait);

        Assert.InRange(total, TimeSpan.FromMinutes(2), TimeSpan.FromMinutes(10));
        Assert.All(WowStaticDataService.StartupCheckRetryDelays, wait => Assert.True(wait > TimeSpan.Zero));
    }

    private sealed class ListLogger : ILogger
    {
        public List<(LogLevel Level, string Message, Exception? Exception)> Entries { get; } = new();

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            lock (Entries) Entries.Add((logLevel, formatter(state, exception), exception));
        }
    }
}
