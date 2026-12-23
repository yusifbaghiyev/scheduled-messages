using System.Collections.Concurrent;
using Microsoft.EntityFrameworkCore.Diagnostics;
using ScheduledMessages.Application;
using ScheduledMessages.StandIns;

namespace ScheduledMessages.Tests;

// The tests start on Monday 1 March 2027 at 09:00 UTC and move the clock by hand
internal sealed class TestClock : TimeProvider
{
    private DateTimeOffset _now = new(2027, 3, 1, 9, 0, 0, TimeSpan.Zero);

    public DateTime UtcNow => _now.UtcDateTime;

    public override DateTimeOffset GetUtcNow() => _now;

    public void Advance(TimeSpan by) => _now += by;
}

/// <summary>A send stopped just before the message is stored, so that a test can act in the middle of a sweep.</summary>
internal sealed class HeldSend
{
    private readonly TaskCompletionSource _reached = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly TaskCompletionSource _released = new(TaskCreationOptions.RunContinuationsAsynchronously);

    // A test that waits for a send which never comes fails here, not by hanging
    public Task Reached => _reached.Task.WaitAsync(TimeSpan.FromSeconds(30));

    public Task Released => _released.Task;

    public void MarkReached() => _reached.SetResult();

    public void Release() => _released.SetResult();
}

internal sealed class SendProbe
{
    private readonly ConcurrentQueue<string> _calls = new();
    private readonly ConcurrentDictionary<string, HeldSend> _held = new();

    // Every text the sender was asked to send, including the calls that were refused or threw
    public IReadOnlyCollection<string> Calls => _calls;

    public Predicate<string>? Fails { get; set; }

    public HeldSend Hold(string content) => _held[content] = new HeldSend();

    public async Task BeforeSendAsync(string content)
    {
        _calls.Enqueue(content);
        if (_held.TryRemove(content, out var held))
        {
            held.MarkReached();
            await held.Released;
        }

        if (Fails?.Invoke(content) == true)
        {
            throw new InvalidOperationException("The send is down");
        }
    }
}

// The sample sender with a probe in front of it
internal sealed class ProbedSender(TableMessageSender inner, SendProbe probe) : IMessageSender
{
    public async Task<Result> SendAsync(
        Guid channelId, Guid senderId, string content, Guid? replyToMessageId, Guid clientMessageId,
        CancellationToken cancellationToken = default)
    {
        await probe.BeforeSendAsync(content);
        return await inner.SendAsync(channelId, senderId, content, replyToMessageId, clientMessageId, cancellationToken);
    }
}

internal sealed record Notification(Guid UserId, Guid MessageId, string ChannelName, string Excerpt);

internal sealed class RecordingNotifier : IReminderNotifier
{
    public List<Notification> Sent { get; } = [];

    public bool Fails { get; set; }

    // Runs after the notification is out and before the worker removes the reminder
    public Func<Task>? AfterNotify { get; set; }

    public async Task NotifyAsync(
        Guid userId, Guid channelId, Guid messageId, string channelName, string excerpt,
        CancellationToken cancellationToken = default)
    {
        if (Fails)
        {
            throw new InvalidOperationException("Notifications are down");
        }

        Sent.Add(new Notification(userId, messageId, channelName, excerpt));
        if (AfterNotify is { } action)
        {
            AfterNotify = null;
            await action();
        }
    }
}

/// <summary>Runs an action once, between a handler's read and its save. This is how a test loses a race on purpose.</summary>
internal sealed class BeforeSave : SaveChangesInterceptor
{
    public Func<Task>? Once { get; set; }

    public override async ValueTask<InterceptionResult<int>> SavingChangesAsync(
        DbContextEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
    {
        if (Once is { } action)
        {
            Once = null;
            await action();
        }

        return result;
    }
}
