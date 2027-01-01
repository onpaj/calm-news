using System.Text.Json;
using CalmNews.Core;
using CalmNews.Core.Llm;
using CalmNews.Core.Review;
using CalmNews.Core.Triage;

namespace CalmNews.Eval;

/// <summary>One JSON per line, appended as results arrive, so an interrupted run loses nothing already paid for.</summary>
public class ResultLog<T>(string path)
{
    private readonly Lock _lock = new();
    private bool _isRepaired;

    public void Append(T record)
    {
        lock (_lock)
        {
            if (!_isRepaired) DropCutOffLine();
            _isRepaired = true;
            File.AppendAllText(path, CoreJson.Serialize(record) + "\n");
        }
    }

    public IReadOnlyList<T> Read()
    {
        if (!File.Exists(path)) return [];
        return [.. CompleteLines().Select((line, index) =>
        {
            try
            {
                return CoreJson.Parse<T>(line);
            }
            catch (JsonException e)
            {
                throw new UserException($"{path}, řádek {index + 1} nejde přečíst: {e.Message}");
            }
        })];
    }

    // Every record ends with a newline, so whatever follows the last one was cut off by a crash.
    private string[] CompleteLines() => File.ReadAllText(path).Split('\n')[..^1];

    private void DropCutOffLine()
    {
        if (!File.Exists(path)) return;
        var text = File.ReadAllText(path);
        if (text.Length > 0 && !text.EndsWith('\n')) File.WriteAllText(path, text[..(text.LastIndexOf('\n') + 1)]);
    }
}

public record EmbeddingRecord(string Url, float[] Vector);

public record TriageRecord(string Url, TriageScore? Score, string? Error, LlmUsage Usage);

public record ReviewRecord(string EventId, EventReview? Review, string? Error, LlmUsage Usage);

/// <summary>What distinguishes one measured run from another; it is also the file name.</summary>
public record RunName(string Model, string Effort, string PromptVersion)
{
    public string FileName(string stage) => $"{stage}.{Model}.{Effort}.{PromptVersion}.jsonl";

    public static RunName FromPath(string path) =>
        Path.GetFileName(path).Split('.') is [_, var model, var effort, var version, "jsonl"]
            ? new RunName(model, effort, version)
            : throw new UserException($"Neočekávaný název souboru s výsledky: {path}");
}

/// <param name="Usage">Everything spent, including failed attempts.</param>
public record TriageRun(
    RunName Name, IReadOnlyDictionary<string, TriageScore> Scores, IReadOnlyList<string> Errors, LlmUsage Usage)
{
    public static TriageRun Load(string path)
    {
        var records = new ResultLog<TriageRecord>(path).Read();
        var scores = records.Where(r => r.Score is not null).GroupBy(r => r.Url).ToDictionary(g => g.Key, g => g.Last().Score!);
        return new TriageRun(
            RunName.FromPath(path), scores,
            [.. records.Where(r => !scores.ContainsKey(r.Url)).GroupBy(r => r.Url).Select(g => $"{g.Key}: {g.Last().Error}")],
            records.Aggregate(LlmUsage.Zero, (sum, r) => sum + r.Usage));
    }
}

/// <param name="Usage">Everything spent, including failed attempts.</param>
public record ReviewRun(
    RunName Name, IReadOnlyDictionary<string, EventReview> Reviews, IReadOnlyList<string> Errors, LlmUsage Usage)
{
    public static ReviewRun Load(string path)
    {
        var records = new ResultLog<ReviewRecord>(path).Read();
        var reviews = records.Where(r => r.Review is not null).GroupBy(r => r.EventId).ToDictionary(g => g.Key, g => g.Last().Review!);
        return new ReviewRun(
            RunName.FromPath(path), reviews,
            [.. records.Where(r => !reviews.ContainsKey(r.EventId)).GroupBy(r => r.EventId).Select(g => $"{g.Key}: {g.Last().Error}")],
            records.Aggregate(LlmUsage.Zero, (sum, r) => sum + r.Usage));
    }
}
