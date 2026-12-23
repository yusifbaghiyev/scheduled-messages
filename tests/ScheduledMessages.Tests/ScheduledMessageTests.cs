using ScheduledMessages.Domain;

namespace ScheduledMessages.Tests;

public class ScheduledMessageTests
{
    private static readonly DateTime Nine = new(2027, 3, 1, 9, 0, 0, DateTimeKind.Utc);

    private static ScheduledMessage Waiting(Guid? replyTo = null) =>
        new(Guid.NewGuid(), Guid.NewGuid(), "Stand-up moves to 10:00", replyTo, Nine);

    // Sending and Failed are written by the worker's SQL, so a test has to put the row in that state by hand
    private static ScheduledMessage In(ScheduledMessageStatus status, string? failureCode = null)
    {
        var message = Waiting();
        Set(message, nameof(ScheduledMessage.Status), status);
        Set(message, nameof(ScheduledMessage.FailureCode), failureCode);
        Set(message, nameof(ScheduledMessage.ClaimedAtUtc), status == ScheduledMessageStatus.Sending ? Nine : null);
        return message;
    }

    private static void Set(ScheduledMessage message, string property, object? value) =>
        typeof(ScheduledMessage).GetProperty(property)!.SetValue(message, value);

    [Fact]
    public void A_new_message_waits_for_its_time()
    {
        var message = Waiting();

        Assert.Equal(ScheduledMessageStatus.Pending, message.Status);
        Assert.Equal(Nine, message.ScheduledForUtc);
        Assert.Null(message.ClaimedAtUtc);
        Assert.Null(message.FailureCode);
    }

    [Fact]
    public void Text_up_to_the_limit_is_accepted_and_one_character_more_is_not()
    {
        var atLimit = new string('a', ScheduledMessage.MaxContentLength);

        Assert.Equal(atLimit, new ScheduledMessage(Guid.NewGuid(), Guid.NewGuid(), atLimit, null, Nine).Content);
        Assert.Throws<ArgumentException>(() => new ScheduledMessage(Guid.NewGuid(), Guid.NewGuid(), atLimit + "a", null, Nine));
        Assert.Throws<ArgumentException>(() => Waiting().TryReschedule(atLimit + "a", Nine));
    }

    [Fact]
    public void Editing_a_waiting_message_changes_its_text_and_time()
    {
        var message = Waiting();

        Assert.True(message.TryReschedule("Stand-up moves to 11:00", Nine.AddHours(1)));

        Assert.Equal("Stand-up moves to 11:00", message.Content);
        Assert.Equal(Nine.AddHours(1), message.ScheduledForUtc);
        Assert.Equal(ScheduledMessageStatus.Pending, message.Status);
    }

    [Fact]
    public void A_message_that_is_being_sent_cannot_be_edited()
    {
        var message = In(ScheduledMessageStatus.Sending);

        Assert.False(message.TryReschedule("Too late", Nine.AddHours(1)));

        Assert.Equal("Stand-up moves to 10:00", message.Content);
        Assert.Equal(Nine, message.ScheduledForUtc);
        Assert.Equal(ScheduledMessageStatus.Sending, message.Status);
    }

    [Fact]
    public void Editing_a_failed_message_makes_it_wait_again()
    {
        var message = In(ScheduledMessageStatus.Failed, "MustBeMemberToSendMessages");

        Assert.True(message.TryReschedule("Stand-up moves to 10:00", Nine.AddHours(1)));

        Assert.Equal(ScheduledMessageStatus.Pending, message.Status);
        Assert.Null(message.FailureCode);
        Assert.Null(message.ClaimedAtUtc);
    }

    [Fact]
    public void Dropping_the_reply_target_changes_nothing_else()
    {
        var message = Waiting(replyTo: Guid.NewGuid());

        message.DropReplyTarget();

        Assert.Null(message.ReplyToMessageId);
        Assert.Equal("Stand-up moves to 10:00", message.Content);
        Assert.Equal(ScheduledMessageStatus.Pending, message.Status);
    }
}
