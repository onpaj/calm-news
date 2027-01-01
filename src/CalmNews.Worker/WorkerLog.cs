namespace CalmNews.Worker;

/// <summary>Lines for a person watching the terminal.</summary>
internal static class WorkerLog
{
    public static string Line(DateTimeOffset time, string text) => $"{time:HH:mm:ss} {Clean(text)}";

    public static void Write(TextWriter terminal, string text)
    {
        try
        {
            terminal.WriteLine(Clean(text));
        }
        catch (IOException)
        {
            // The terminal was closed. Nobody is watching, and the server must still hear about the jobs.
        }
    }

    /// <summary>Text from the CLI or the server could otherwise move the cursor or fake other lines.</summary>
    public static string Clean(string text) =>
        string.Concat(text.ReplaceLineEndings(" ").Replace('\t', ' ').Where(c => !char.IsControl(c)));
}
