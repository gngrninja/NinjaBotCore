#nullable enable

using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using NinjaBotCore.Modules.Interactions.Crafting;
using Xunit;

namespace NinjaBotCore.Tests;

// Closing a ticket locks its thread. Discord refuses a reply to a button pressed inside a locked
// thread (error 160005), so the reply has to go out first.
public class CraftTicketCloseOrderTests
{
    [Fact]
    public async Task The_reply_is_sent_before_the_thread_is_closed()
    {
        var order = new List<string>();

        await CraftTicketUpdater.ReplyThenCloseAsync(
            () => { order.Add("reply"); return Task.CompletedTask; },
            () => { order.Add("close"); return Task.CompletedTask; });

        Assert.Equal(new[] { "reply", "close" }, order);
    }

    [Fact]
    public async Task The_reply_has_finished_before_the_thread_is_closed()
    {
        var replied = new TaskCompletionSource();
        var closedBeforeReplyFinished = false;
        var closed = false;

        var run = CraftTicketUpdater.ReplyThenCloseAsync(
            () => replied.Task,
            () => { closed = true; return Task.CompletedTask; });
        closedBeforeReplyFinished = closed;
        replied.SetResult();
        await run;

        Assert.False(closedBeforeReplyFinished);
        Assert.True(closed);
    }

    [Fact]
    public async Task The_thread_is_still_closed_when_the_reply_fails_and_the_failure_gets_out()
    {
        var closed = false;

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            CraftTicketUpdater.ReplyThenCloseAsync(
                () => throw new InvalidOperationException("reply refused"),
                () => { closed = true; return Task.CompletedTask; }));

        Assert.True(closed);
    }
}
