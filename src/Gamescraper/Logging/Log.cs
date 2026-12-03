static class Log
{
    public static void Info(string message) =>
        Console.WriteLine($"{DateTimeOffset.Now:yyyy-MM-dd HH:mm:ss} {message}");
}
