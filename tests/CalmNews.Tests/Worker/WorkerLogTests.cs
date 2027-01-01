using CalmNews.Worker;

namespace CalmNews.Tests.Worker;

public class WorkerLogTests
{
    [Fact]
    public void Line_starts_with_the_time() =>
        Assert.Equal("06:05:09 done", WorkerLog.Line(new DateTimeOffset(2027, 1, 1, 6, 5, 9, TimeSpan.Zero), "done"));

    [Fact]
    public void Foreign_text_cannot_control_the_terminal() =>
        Assert.Equal("a[2Jb c d", WorkerLog.Clean("a\u001b[2J\u0007b\r\nc\td\u009b"));

    [Fact]
    public void Writes_a_clean_line()
    {
        using var terminal = new StringWriter();

        WorkerLog.Write(terminal, "a\u0007");

        Assert.Equal("a" + Environment.NewLine, terminal.ToString());
    }

    [Fact]
    public void Closed_terminal_does_not_matter() => WorkerLog.Write(new ClosedTerminal(), "done");

    private sealed class ClosedTerminal : StringWriter
    {
        public override void WriteLine(string? value) => throw new IOException("Input/output error");
    }
}
