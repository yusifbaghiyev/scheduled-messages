using ScheduledMessages.Domain;

namespace ScheduledMessages.Tests;

public class MessageSchedulingTests
{
    private static readonly DateTime Now = new(2027, 3, 1, 9, 0, 0, DateTimeKind.Utc);

    [Fact]
    public void A_time_less_than_a_minute_ahead_is_too_soon()
    {
        Assert.False(MessageScheduling.IsWithinWindow(Now.AddSeconds(59), Now));
        Assert.False(MessageScheduling.IsWithinWindow(Now.AddMinutes(-5), Now));
    }

    [Fact]
    public void A_time_exactly_a_minute_ahead_is_accepted()
    {
        Assert.True(MessageScheduling.IsWithinWindow(Now.AddMinutes(1), Now));
    }

    [Fact]
    public void A_time_up_to_a_year_ahead_is_accepted_and_a_second_more_is_not()
    {
        Assert.True(MessageScheduling.IsWithinWindow(Now.AddDays(365), Now));
        Assert.False(MessageScheduling.IsWithinWindow(Now.AddDays(365).AddSeconds(1), Now));
    }

    [Fact]
    public void A_short_message_is_its_own_excerpt()
    {
        var text = new string('a', MessageScheduling.ReminderExcerptLength);

        Assert.Equal(text, MessageScheduling.ReminderExcerpt(text));
    }

    [Fact]
    public void A_long_message_is_cut_and_ends_with_an_ellipsis()
    {
        var text = new string('a', MessageScheduling.ReminderExcerptLength + 1);

        Assert.Equal(new string('a', MessageScheduling.ReminderExcerptLength) + "\u2026", MessageScheduling.ReminderExcerpt(text));
    }

    [Fact]
    public void The_cut_never_splits_an_emoji()
    {
        // The emoji is the 120th and 121st char, so a plain cut after 120 would keep only its first half
        var text = new string('a', 119) + "\U0001F600" + "tail";

        Assert.Equal(new string('a', 119) + "\u2026", MessageScheduling.ReminderExcerpt(text));
    }

    [Fact]
    public void Spaces_left_at_the_cut_are_dropped()
    {
        var text = new string('a', 118) + "  " + "tail";

        Assert.Equal(new string('a', 118) + "\u2026", MessageScheduling.ReminderExcerpt(text));
    }
}
