using System.Text.Json;
using CalmNews.Core.Evaluation;
using CalmNews.Core.Review;
using CalmNews.Core.Triage;
using CsvHelper;

namespace CalmNews.Eval;

// Columns to fill in come first, so they are visible without scrolling.
[CsvRecord]
public partial record ArticleRow
{
    public string Significance { get; init; } = "";
    public string Category { get; init; } = "";
    public string Sensational { get; init; } = "";
    public string Source { get; init; } = "";
    public string Title { get; init; } = "";
    public string Perex { get; init; } = "";
    public string Url { get; init; } = "";
}

[CsvRecord]
public partial record PairRow
{
    public string SameEvent { get; init; } = "";
    public string TitleA { get; init; } = "";
    public string TitleB { get; init; } = "";
    public string PerexA { get; init; } = "";
    public string PerexB { get; init; } = "";
    public string UrlA { get; init; } = "";
    public string UrlB { get; init; } = "";
}

[CsvRecord]
public partial record EventRow
{
    public string ExpectedVerdict { get; init; } = "";
    public string EventId { get; init; } = "";
    public string Title { get; init; } = "";
    public string Significance { get; init; } = "";
    public string Sources { get; init; } = "";
    public string Urls { get; init; } = "";
}

public record PairLabel(string UrlA, string UrlB, bool IsSameEvent);

/// <param name="Expected">Null until a person fills it in; the event can be reviewed anyway.</param>
public record GoldenEvent(string EventId, string Title, IReadOnlyList<string> Urls, Verdict? Expected);

/// <summary>Labelling sheets as CSV that Czech Excel opens directly: semicolons and UTF-8 with BOM.</summary>
public static class Sheets
{
    // The header is row 1 and CSV rows are counted from 1.
    private const int FirstDataRow = 2;

    private static readonly CsvWriterOptions WriterOptions = new()
    {
        Separator = ';',
        WriteByteOrderMark = true,
        // A title starting with "=" must not run as a formula in Excel.
        Injection = CsvInjection.Escape,
    };

    // The separator is detected, because a spreadsheet may save the file with a different one.
    private static readonly CsvReaderOptions ReaderOptions = new() { MissingField = CsvMissingFieldHandling.Throw };

    public static void Write<T>(string path, IEnumerable<T> rows)
    {
        if (File.Exists(path)) throw new UserException($"{path} už existuje a může obsahovat ruční práci. Přejmenuj ho, nebo smaž.");
        using var csv = CsvWriter.Create(File.Create(path), WriterOptions);
        csv.WriteRecords(rows);
    }

    public static IReadOnlyList<ArticleLabel> ReadArticleLabels(string path) =>
        [.. Labelled<ArticleRow>(path, row => [row.Significance, row.Category, row.Sensational]).Select(x => new ArticleLabel(
            x.Row.Url,
            EnumValue<SignificanceBand>(x.Row.Significance, path, x.Number),
            TriageCategories.All.Contains(x.Row.Category.Trim())
                ? x.Row.Category.Trim()
                : throw Invalid(path, x.Number, x.Row.Category, TriageCategories.All),
            YesNo(x.Row.Sensational, path, x.Number)))];

    public static IReadOnlyList<PairLabel> ReadPairLabels(string path) =>
        [.. Labelled<PairRow>(path, row => [row.SameEvent])
            .Select(x => new PairLabel(x.Row.UrlA, x.Row.UrlB, YesNo(x.Row.SameEvent, path, x.Number)))];

    public static IReadOnlyList<GoldenEvent> ReadEvents(string path) =>
        [.. Rows<EventRow>(path).Where(x => !string.IsNullOrWhiteSpace(x.Row.EventId)).Select(x => new GoldenEvent(
            x.Row.EventId, x.Row.Title, x.Row.Urls.Split(' ', StringSplitOptions.RemoveEmptyEntries),
            string.IsNullOrWhiteSpace(x.Row.ExpectedVerdict) ? null : EnumValue<Verdict>(x.Row.ExpectedVerdict, path, x.Number)))];

    private static IEnumerable<(T Row, int Number)> Labelled<T>(string path, Func<T, string[]> labels) =>
        Rows<T>(path).Where(x => labels(x.Row).Any(label => !string.IsNullOrWhiteSpace(label)));

    private static IReadOnlyList<(T Row, int Number)> Rows<T>(string path)
    {
        if (!File.Exists(path)) return [];
        try
        {
            using var csv = CsvReader.FromFile(path, ReaderOptions);
            return [.. csv.GetRecords<T>().Select((row, index) => (row, index + FirstDataRow))];
        }
        catch (Exception e) when (e is CsvFormatException or InvalidOperationException or KeyNotFoundException)
        {
            throw new UserException($"{path} nejde přečíst jako CSV: {e.Message}");
        }
    }

    private static bool YesNo(string value, string path, int row) => value.Trim().ToLowerInvariant() switch
    {
        "yes" => true,
        "no" => false,
        _ => throw Invalid(path, row, value, ["yes", "no"]),
    };

    private static T EnumValue<T>(string value, string path, int row) where T : struct, Enum
    {
        var names = Enum.GetValues<T>().ToDictionary(v => JsonNamingPolicy.SnakeCaseLower.ConvertName(v.ToString()));
        return names.TryGetValue(value.Trim().ToLowerInvariant(), out var result) ? result : throw Invalid(path, row, value, names.Keys);
    }

    private static UserException Invalid(string path, int row, string value, IEnumerable<string> allowed) =>
        new($"{path}, řádek {row}: hodnota „{value}“ není povolená. Použij: {string.Join(", ", allowed)}.");
}
