static class Schedule
{
    /// <summary>The most recent daily slot (at <paramref name="collectAt"/>) that is not after <paramref name="now"/>.</summary>
    public static DateTimeOffset LastSlot(DateTimeOffset now, TimeOnly collectAt)
    {
        var today = new DateTimeOffset(DateOnly.FromDateTime(now.DateTime).ToDateTime(collectAt), now.Offset);
        return today <= now ? today : today.AddDays(-1);
    }
}
