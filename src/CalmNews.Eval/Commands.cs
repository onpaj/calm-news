using CalmNews.Core;
using CalmNews.Core.Articles;
using CalmNews.Core.Clustering;
using CalmNews.Core.Llm;
using CalmNews.Core.Review;
using CalmNews.Core.Triage;
using CalmNews.Infrastructure.Feeds;
using CalmNews.Infrastructure.Llm;

namespace CalmNews.Eval;

/// <summary>The steps of phase 0. Each reads its input from the workspace and can be run again.</summary>
public class Commands(Workspace workspace, TextWriter output)
{
    private const int ParallelTriages = 8;
    private const int ParallelReviews = 3;
    private const int MaxFailuresInRow = 5;
    private const int EventIdLength = 10;
    private const double MinScoredShare = 0.9;
    private static readonly TimeSpan FetchInterval = TimeSpan.FromMinutes(15);

    /// <summary>Feeds hold only the last few hours, so a whole day needs repeated fetching.</summary>
    public async Task FetchAsync(
        FeedClient client, IReadOnlyList<FeedSource> sources, TimeSpan window, TimeSpan duration, CancellationToken ct)
    {
        var end = DateTimeOffset.UtcNow + duration;
        while (true)
        {
            await FetchOnceAsync(client, sources, window, ct);
            if (DateTimeOffset.UtcNow + FetchInterval > end) return;
            await Task.Delay(FetchInterval, ct);
        }
    }

    public async Task EmbedAsync(EmbeddingClient client, CancellationToken ct)
    {
        var done = workspace.ReadVectors();
        var missing = workspace.ReadArticles().Where(article => !done.ContainsKey(article.Url)).ToList();
        var log = new ResultLog<EmbeddingRecord>(workspace.EmbeddingsPath);
        long tokens = 0;
        foreach (var chunk in missing.Chunk(EmbeddingClient.MaxBatchSize))
        {
            var batch = await client.EmbedAsync([.. chunk.Select(a => a.Title + "\n" + a.Perex)], ct);
            tokens += batch.Tokens;
            foreach (var (article, vector) in chunk.Zip(batch.Vectors)) log.Append(new EmbeddingRecord(article.Url, vector));
        }

        output.WriteLine($"Embedding: {missing.Count} new, {done.Count} already done, {tokens} tokens.");
    }

    public async Task TriageAsync(ILlmClient llm, ModelSettings settings, int? limit, CancellationToken ct)
    {
        var path = workspace.RunPath("triage", new RunName(settings.Model, settings.Effort, TriagePrompt.Version));
        var done = TriageRun.Load(path).Scores;
        var articles = workspace.ReadArticles()
            .OrderBy(a => StableHash.Of(a.Url), StringComparer.Ordinal)
            .Take(limit ?? int.MaxValue)
            .Where(article => !done.ContainsKey(article.Url));
        var triager = new Triager(llm, settings);
        var log = new ResultLog<TriageRecord>(path);

        await RunAllAsync(articles, ParallelTriages, async (article, token) =>
        {
            var outcome = await triager.TriageAsync(article, [], token);
            log.Append(new TriageRecord(article.Url, outcome.Value, outcome.Error, outcome.Usage));
            return outcome.IsApiFailure ? outcome.Error : null;
        }, ct);

        var run = TriageRun.Load(path);
        WriteSummary(path, run.Scores.Count, run.Errors, run.Name, run.Usage);
    }

    public async Task ReviewAsync(
        ILlmClient llm, IFullTextClient texts, ModelSettings settings, CancellationToken ct)
    {
        var events = Sheets.ReadEvents(workspace.EventSheet);
        if (events.Count == 0) throw new UserException($"There are no events in {workspace.EventSheet}. Run sample-events first.");

        var articles = workspace.ReadArticles().ToDictionary(a => a.Url);
        if (events.SelectMany(e => e.Urls).FirstOrDefault(url => !articles.ContainsKey(url)) is { } unknown)
        {
            throw new UserException($"{workspace.EventSheet}: article {unknown} is not in {workspace.ArticlesPath}.");
        }

        var path = workspace.RunPath("review", new RunName(settings.Model, settings.Effort, ReviewPrompt.Version));
        var done = ReviewRun.Load(path).Reviews;
        var reviewer = new Reviewer(llm, settings);
        var log = new ResultLog<ReviewRecord>(path);
        var pending = events.Where(e => e.Urls.Count > 0 && !done.ContainsKey(e.EventId));

        await RunAllAsync(pending, ParallelReviews, async (item, token) =>
        {
            Article[] members = [.. item.Urls.Select(url => articles[url])];
            var outcome = await reviewer.ReviewAsync(members, await texts.FetchForEventAsync(members, token), token);
            log.Append(new ReviewRecord(item.EventId, outcome.Value, outcome.Error, outcome.Usage));
            return outcome.IsApiFailure ? outcome.Error : null;
        }, ct);

        var run = ReviewRun.Load(path);
        WriteSummary(path, run.Reviews.Count, run.Errors, run.Name, run.Usage);
    }

    public void SampleArticles(int count)
    {
        var rows = workspace.ReadArticles()
            .OrderBy(a => StableHash.Of(a.Url), StringComparer.Ordinal)
            .Take(count)
            .Select(a => new ArticleRow { Source = a.Source, Title = a.Title, Perex = a.Perex, Url = a.Url })
            .ToList();
        WriteSheet(workspace.ArticleSheet, rows);
    }

    public void SamplePairs(int count)
    {
        var rows = PairSampler.Sample(workspace.ReadEmbeddedArticles(), count)
            .OrderBy(pair => StableHash.Of(pair.A.Url + pair.B.Url), StringComparer.Ordinal)
            .Select(pair => new PairRow
            {
                TitleA = pair.A.Title,
                PerexA = pair.A.Perex,
                UrlA = pair.A.Url,
                TitleB = pair.B.Title,
                PerexB = pair.B.Perex,
                UrlB = pair.B.Url,
            })
            .ToList();
        WriteSheet(workspace.PairSheet, rows);
    }

    public void SampleEvents(
        ModelSettings triage, double threshold, int count, IReadOnlyDictionary<string, double> sourceWeights)
    {
        var path = workspace.RunPath("triage", new RunName(triage.Model, triage.Effort, TriagePrompt.Version));
        var scores = TriageRun.Load(path).Scores;
        if (scores.Count == 0) throw new UserException($"There are no scores in {path}. Run triage first.");

        var articles = workspace.ReadEmbeddedArticles();
        var scored = articles.Count(a => scores.ContainsKey(a.Article.Url));
        if (scored < articles.Count * MinScoredShare)
        {
            throw new UserException($"Only {scored} of {articles.Count} articles have a score, so the choice of events would be random. Finish triage first.");
        }

        var rows = Clusterer.Cluster(articles, threshold)
            .Select(cluster => (Cluster: cluster, Scored: cluster.Where(a => scores.ContainsKey(a.Url)).ToList()))
            .Where(x => x.Scored.Count > 0)
            .Select(x => (x.Cluster, Top: x.Scored.MaxBy(a => scores[a.Url].Significance)!, Significance: EventSignificance.Calculate(
                [.. x.Scored.Select(a => (scores[a.Url].Significance, sourceWeights.GetValueOrDefault(a.Source, 1), a.Source))])))
            .OrderByDescending(x => x.Significance)
            .Take(count)
            .Select(x => new EventRow
            {
                EventId = EventId(x.Cluster),
                Title = scores[x.Top.Url].NeutralTitle,
                Significance = $"{x.Significance:0.0}",
                Sources = string.Join(", ", x.Cluster.Select(a => a.Source).Distinct()),
                Urls = string.Join(' ', x.Cluster.Select(a => a.Url)),
            })
            .ToList();
        WriteSheet(workspace.EventSheet, rows);
    }

    public void WriteReport()
    {
        var vectors = workspace.ReadVectors();
        var pairs = Sheets.ReadPairLabels(workspace.PairSheet);
        LabeledPair[] measured = [.. pairs
            .Where(p => vectors.ContainsKey(p.UrlA) && vectors.ContainsKey(p.UrlB))
            .Select(p => new LabeledPair(Similarity.Cosine(vectors[p.UrlA], vectors[p.UrlB]), p.IsSameEvent))];

        var report = string.Join('\n',
            "# Results of phase 0\n",
            Report.Triage(Sheets.ReadArticleLabels(workspace.ArticleSheet), [.. workspace.RunPaths("triage").Select(TriageRun.Load)]),
            Report.Deduplication(measured, pairs.Count - measured.Length),
            Report.Review(Sheets.ReadEvents(workspace.EventSheet), [.. workspace.RunPaths("review").Select(ReviewRun.Load)]));
        File.WriteAllText(workspace.ReportPath, report);
        output.WriteLine(report);
        output.WriteLine($"Saved to {workspace.ReportPath}.");
    }

    private async Task FetchOnceAsync(
        FeedClient client, IReadOnlyList<FeedSource> sources, TimeSpan window, CancellationToken ct)
    {
        var results = await Task.WhenAll(sources.Select(source => client.FetchAsync(source, ct)));
        foreach (var result in results)
        {
            output.WriteLine(result.Feed is { } feed
                ? $"{result.Source.Name}: {feed.Articles.Count} items, {feed.Skipped} skipped"
                : $"{result.Source.Name}: ERROR {result.Error}");
        }

        var known = workspace.ReadArticles(isRequired: false);
        var merged = ArticleMerge.Merge(
            known, results.SelectMany(r => r.Feed?.Articles ?? []), DateTimeOffset.UtcNow - window);
        workspace.WriteArticles(merged);
        output.WriteLine($"{DateTimeOffset.Now:HH:mm}: {merged.Count - known.Count} new, {merged.Count} articles in total.");
    }

    private void WriteSheet<T>(string path, IReadOnlyCollection<T> rows)
    {
        Sheets.Write(path, rows);
        output.WriteLine($"{rows.Count} rows to label: {path}");
    }

    private void WriteSummary(string path, int done, IReadOnlyList<string> errors, RunName name, LlmUsage usage)
    {
        foreach (var error in errors) output.WriteLine($"FAILED {error}");
        var cost = ModelPricing.CostUsd(name.Model, usage) is { } usd ? $"{usd:0.00} USD" : "price unknown";
        output.WriteLine($"Done {done}, failed {errors.Count}. Tokens {usage.InputTokens} in, {usage.OutputTokens} out, searches {usage.Searches}, {cost}. {path}");
    }

    /// <summary>
    /// A failed item does not stop the others. When the API keeps failing, no new calls are started,
    /// but those in flight finish and are logged, because they are already paid for.
    /// </summary>
    /// <param name="run">Returns the error if the API could not be used, otherwise null.</param>
    private static async Task RunAllAsync<T>(
        IEnumerable<T> items, int parallelism, Func<T, CancellationToken, Task<string?>> run, CancellationToken ct)
    {
        var failuresInRow = 0;
        string? lastError = null;
        var options = new ParallelOptions { MaxDegreeOfParallelism = parallelism, CancellationToken = ct };
        await Parallel.ForEachAsync(items, options, async (item, token) =>
        {
            if (Volatile.Read(ref failuresInRow) >= MaxFailuresInRow) return;
            if (await run(item, token) is { } error)
            {
                lastError = error;
                Interlocked.Increment(ref failuresInRow);
            }
            else if (Volatile.Read(ref failuresInRow) < MaxFailuresInRow)
            {
                Interlocked.Exchange(ref failuresInRow, 0);
            }
        });

        if (failuresInRow >= MaxFailuresInRow)
        {
            throw new UserException($"Stopped, the API keeps failing: {lastError} Finished results are saved.");
        }
    }

    // Derived from the content: a regenerated sheet must not match reviews of different events.
    private static string EventId(IEnumerable<Article> cluster) =>
        "e" + StableHash.Of(string.Join('\n', cluster.Select(a => a.Url).Order(StringComparer.Ordinal)))[..EventIdLength];
}
