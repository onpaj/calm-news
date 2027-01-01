using System.Text.Json;
using System.Text.Json.Serialization;

namespace CalmNews.Core.Triage;

public enum ContentType { News, Analysis, Commentary, Interview, Live, Advertorial, Roundup, Other }

public enum GeoScope { Local, Cz, Europe, World }

public enum KeywordKind { Topic, Person, Org, Place }

public record Keyword([property: JsonPropertyName("keyword")] string Text, KeywordKind Kind);

/// <summary>An existing event the article might belong to.</summary>
public record ClusterCandidate(long Id, string Title, DateTimeOffset LastArticleAt);

public static class TriageCategories
{
    public static readonly IReadOnlyList<string> All =
    [
        "domestic_politics", "world_politics", "war_security", "economy", "business", "crime_accidents", "justice",
        "health", "science", "tech", "society", "culture", "sport", "celebrity_lifestyle", "weather_disasters", "local",
    ];

    // The web has the same names in web/src/labels.ts. Change them together.
    private static readonly Dictionary<string, string> Labels = new()
    {
        ["domestic_politics"] = "Domácí politika",
        ["world_politics"] = "Světová politika",
        ["war_security"] = "Válka a bezpečnost",
        ["economy"] = "Ekonomika",
        ["business"] = "Firmy",
        ["crime_accidents"] = "Krimi a nehody",
        ["justice"] = "Justice",
        ["health"] = "Zdraví",
        ["science"] = "Věda",
        ["tech"] = "Technologie",
        ["society"] = "Společnost",
        ["culture"] = "Kultura",
        ["sport"] = "Sport",
        ["celebrity_lifestyle"] = "Celebrity a životní styl",
        ["weather_disasters"] = "Počasí a katastrofy",
        ["local"] = "Z regionů",
    };

    /// <summary>The Czech name that readers see.</summary>
    public static string Label(string category) => Labels.GetValueOrDefault(category, "Ostatní");
}

public record TriageScore(
    IReadOnlyDictionary<string, double> Categories,
    double Significance,
    double Sensationalism,
    double Negativity,
    ContentType ContentType,
    GeoScope GeoScope,
    IReadOnlyList<Keyword> Keywords,
    string NeutralTitle,
    string OneLineSummary)
{
    private const double MaxScore = 10;

    /// <summary>The candidate event the article belongs to, if any was offered and fits.</summary>
    public long? ClusterChoice { get; init; }

    [JsonIgnore]
    public string MainCategory => Categories.MaxBy(category => category.Value).Key;

    /// <summary>The schema cannot express ranges, so they are checked here.</summary>
    /// <exception cref="JsonException">The reply does not have the expected shape or ranges.</exception>
    public static TriageScore Parse(string json)
    {
        var score = CoreJson.Parse<TriageScore>(json);
        RequireRange("significance", score.Significance, MaxScore);
        RequireRange("sensationalism", score.Sensationalism, MaxScore);
        RequireRange("negativity", score.Negativity, MaxScore);
        foreach (var name in TriageCategories.All)
        {
            if (!score.Categories.TryGetValue(name, out var value)) throw new JsonException($"The category {name} is missing.");
            RequireRange(name, value, 1);
        }

        return score;
    }

    private static void RequireRange(string name, double value, double max)
    {
        if (value < 0 || value > max) throw new JsonException($"{name} = {value} is outside the range 0–{max}.");
    }
}
