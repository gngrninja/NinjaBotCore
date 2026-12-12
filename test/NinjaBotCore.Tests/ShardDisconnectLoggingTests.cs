#nullable enable

using System;
using Discord.WebSocket;
using Microsoft.Extensions.Logging;
using NinjaBotCore.Services;
using Xunit;

namespace NinjaBotCore.Tests;

// Discord asks every shard to reconnect several times a day. Logged as errors, those lines were most
// of the bot's error count and could set off the alert that fires on a burst of errors.
public class ShardDisconnectLoggingTests
{
    [Fact]
    public void A_reconnect_the_gateway_asked_for_is_information()
        => Assert.Equal(LogLevel.Information, StartupService.DisconnectLevel(new GatewayReconnectException("Server requested a reconnect")));

    [Fact]
    public void A_dropped_connection_is_a_warning()
        => Assert.Equal(LogLevel.Warning, StartupService.DisconnectLevel(new Exception("WebSocket connection was closed")));

    [Fact]
    public void A_disconnect_with_no_reason_is_a_warning()
        => Assert.Equal(LogLevel.Warning, StartupService.DisconnectLevel(null!));

    [Fact]
    public void No_disconnect_is_an_error_by_itself()
    {
        foreach (var reason in new Exception?[] { null, new Exception("anything"), new GatewayReconnectException("x"), new TimeoutException() })
            Assert.True(StartupService.DisconnectLevel(reason!) < LogLevel.Error);
    }

    [Fact]
    public void A_shard_gets_a_couple_of_minutes_to_come_back_before_it_is_an_error()
        => Assert.InRange(StartupService.ReconnectGrace, TimeSpan.FromMinutes(1), TimeSpan.FromMinutes(5));
}
