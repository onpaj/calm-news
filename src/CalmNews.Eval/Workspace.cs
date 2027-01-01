using System.Text.Json;
using CalmNews.Core;
using CalmNews.Core.Articles;
using CalmNews.Core.Clustering;

namespace CalmNews.Eval;

/// <summary>A directory with one measured day: articles, labelling sheets and results.</summary>
public class Workspace(string directory)
{
    public string ArticlesPath => Path.Combine(directory, "articles.json");
    public string EmbeddingsPath => Path.Combine(directory, "embeddings.jsonl");
    public string ArticleSheet => Path.Combine(directory, "golden-articles.csv");
    public string PairSheet => Path.Combine(directory, "golden-pairs.csv");
    public string EventSheet => Path.Combine(directory, "golden-events.csv");
    public string ReportPath => Path.Combine(directory, "report.md");

    public string RunPath(string stage, RunName name) => Path.Combine(directory, name.FileName(stage));

    public IReadOnlyList<string> RunPaths(string stage) =>
        Directory.Exists(directory) ? [.. Directory.GetFiles(directory, $"{stage}.*.jsonl").Order(StringComparer.Ordinal)] : [];

    public IReadOnlyList<Article> ReadArticles(bool isRequired = true)
    {
        if (File.Exists(ArticlesPath)) return CoreJson.Parse<List<Article>>(File.ReadAllText(ArticlesPath));
        return isRequired ? throw new UserException($"{ArticlesPath} is missing. Run fetch first.") : [];
    }

    public void WriteArticles(IReadOnlyList<Article> articles)
    {
        Directory.CreateDirectory(directory);
        // Written aside and swapped, so an interrupted run cannot leave half a file behind.
        var temporary = ArticlesPath + ".tmp";
        File.WriteAllText(temporary, JsonSerializer.Serialize(articles, new JsonSerializerOptions(CoreJson.Options) { WriteIndented = true }));
        File.Move(temporary, ArticlesPath, overwrite: true);
    }

    public IReadOnlyDictionary<string, float[]> ReadVectors() =>
        new ResultLog<EmbeddingRecord>(EmbeddingsPath).Read().GroupBy(r => r.Url).ToDictionary(g => g.Key, g => g.Last().Vector);

    public IReadOnlyList<EmbeddedArticle> ReadEmbeddedArticles()
    {
        var vectors = ReadVectors();
        EmbeddedArticle[] embedded = [.. ReadArticles()
            .Where(article => vectors.ContainsKey(article.Url))
            .Select(article => new EmbeddedArticle(article, vectors[article.Url]))];
        return embedded.Length > 0 ? embedded : throw new UserException("The articles have no embeddings. Run embed first.");
    }
}
