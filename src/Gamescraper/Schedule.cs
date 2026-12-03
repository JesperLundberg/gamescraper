static class Schedule
{
    /// <summary>The most recent daily slot (at <paramref name="at"/>) that is not after <paramref name="now"/>.</summary>
    public static DateTimeOffset LastSlot(DateTimeOffset now, TimeOnly at)
    {
        var today = new DateTimeOffset(DateOnly.FromDateTime(now.DateTime).ToDateTime(at), now.Offset);
        return today <= now ? today : today.AddDays(-1);
    }
}
