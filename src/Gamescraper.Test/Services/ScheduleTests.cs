namespace Gamescraper.Test;

public class ScheduleTests
{
    static readonly TimeOnly CollectAt = new(3, 0);
    static readonly TimeSpan Offset = TimeSpan.FromHours(1);

    [Test]
    public void After_slot_today_returns_todays_slot()
    {
        var now = new DateTimeOffset(2026, 12, 2, 15, 0, 0, Offset);
        Assert.That(Schedule.LastSlot(now, CollectAt), Is.EqualTo(new DateTimeOffset(2026, 12, 2, 3, 0, 0, Offset)));
    }

    [Test]
    public void Before_slot_today_returns_yesterdays_slot()
    {
        var now = new DateTimeOffset(2026, 12, 2, 1, 0, 0, Offset);
        Assert.That(Schedule.LastSlot(now, CollectAt), Is.EqualTo(new DateTimeOffset(2026, 12, 1, 3, 0, 0, Offset)));
    }

    [Test]
    public void Exactly_at_slot_returns_that_slot()
    {
        var now = new DateTimeOffset(2026, 12, 2, 3, 0, 0, Offset);
        Assert.That(Schedule.LastSlot(now, CollectAt), Is.EqualTo(now));
    }
}
