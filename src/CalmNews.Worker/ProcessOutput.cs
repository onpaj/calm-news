using System.Runtime.CompilerServices;
using System.Text;

namespace CalmNews.Worker;

internal class OutputTooLongException(string message) : Exception(message);

/// <summary>
/// Reads what a process prints without letting it fill the memory. The waits are cancelled separately, because
/// a read may ignore its token while an orphan of the process keeps the pipe open.
/// </summary>
internal static class ProcessOutput
{
    private const int BufferLength = 16 * 1024;

    /// <exception cref="OutputTooLongException">All lines together are longer than the limit.</exception>
    public static async IAsyncEnumerable<string> ReadLinesAsync(
        TextReader output, int maxLength, [EnumeratorCancellation] CancellationToken ct)
    {
        var line = new StringBuilder();
        var total = 0;
        await foreach (var chunk in ReadChunksAsync(output, ct))
        {
            total += chunk.Length;
            if (total > maxLength)
            {
                throw new OutputTooLongException($"The output of the CLI is longer than {maxLength} characters.");
            }

            var parts = chunk.Split('\n');
            foreach (var end in parts[..^1])
            {
                yield return line.Append(end).ToString();
                line.Clear();
            }

            line.Append(parts[^1]);
        }

        if (line.Length > 0)
        {
            yield return line.ToString();
        }
    }

    /// <summary>Reads to the end, so that the process never waits for a full pipe, but keeps only the beginning.</summary>
    public static async Task<string> ReadBeginningAsync(TextReader output, int maxLength, CancellationToken ct)
    {
        var beginning = new StringBuilder();
        await foreach (var chunk in ReadChunksAsync(output, ct))
        {
            beginning.Append(chunk, 0, Math.Min(chunk.Length, maxLength - beginning.Length));
        }

        return beginning.ToString();
    }

    private static async IAsyncEnumerable<string> ReadChunksAsync(
        TextReader output, [EnumeratorCancellation] CancellationToken ct)
    {
        var buffer = new char[BufferLength];
        while (await output.ReadAsync(buffer, ct).AsTask().WaitAsync(ct) is > 0 and var length)
        {
            yield return new string(buffer, 0, length);
        }
    }
}
