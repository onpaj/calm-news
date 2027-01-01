using System.CommandLine;
using CalmNews.Core;
using CalmNews.Core.Clustering;
using CalmNews.Core.Llm;
using CalmNews.Eval;
using CalmNews.Infrastructure;
using CalmNews.Infrastructure.Feeds;
using CalmNews.Infrastructure.Llm;
using Polly;

const string TriageModel = "claude-haiku-5-5";
const string ReviewModel = "claude-opus-5-6";

var dir = new Option<string>("--dir") { Description = "Folder with the one measured day", DefaultValueFactory = _ => "data/day" };
var sourcesFile = new Option<string>("--sources") { Description = "List of sources", DefaultValueFactory = _ => "eval/sources.json" };
var effort = new Option<string>("--effort") { Description = "low, medium, high, xhigh, max", DefaultValueFactory = _ => "medium" };
var triageModel = new Option<string>("--model") { Description = "Triage model", DefaultValueFactory = _ => TriageModel };
var reviewModel = new Option<string>("--model") { Description = "Review model", DefaultValueFactory = _ => ReviewModel };
var limit = new Option<int?>("--limit") { Description = "Only the first N articles, for a trial" };
var window = new Option<double>("--window-hours") { Description = "How old articles may be, in hours", DefaultValueFactory = _ => 24 };
var duration = new Option<double>("--for-hours") { Description = "How many hours to keep fetching every 15 minutes; 0 = once", DefaultValueFactory = _ => 0 };
var threshold = new Option<double>("--threshold") { Description = "Similarity that joins articles into an event (T_high)", DefaultValueFactory = _ => ClusteringThresholds.High };
var articleCount = Count(200);
var pairCount = Count(60);
var eventCount = Count(15);

var root = new RootCommand("calm-news: prototype and measurements (phase 0)")
{
    Step("fetch", "Downloads articles from all sources and adds them to those already downloaded", [sourcesFile, window, duration], (commands, args, ct) =>
        commands.FetchAsync(new FeedClient(HttpClients.Web()), Sources(args), TimeSpan.FromHours(args.GetValue(window)), TimeSpan.FromHours(args.GetValue(duration)), ct)),
    Step("embed", "Computes embeddings (OPENAI_API_KEY)", [], (commands, _, ct) =>
        commands.EmbedAsync(new EmbeddingClient(HttpClients.OpenAi(), Key("OPENAI_API_KEY")), ct)),
    Step("triage", "Scores the articles (ANTHROPIC_API_KEY)", [triageModel, effort, limit], (commands, args, ct) =>
        commands.TriageAsync(Claude(), Settings(args, triageModel), args.GetValue(limit), ct)),
    Step("sample-articles", "Prepares a sheet of articles to label by hand", [articleCount], (commands, args, _) =>
        Run(() => commands.SampleArticles(args.GetValue(articleCount)))),
    Step("sample-pairs", "Prepares a sheet of pairs to label by hand", [pairCount], (commands, args, _) =>
        Run(() => commands.SamplePairs(args.GetValue(pairCount)))),
    Step("sample-events", "Prepares the most significant events for review", [eventCount, threshold, sourcesFile, triageModel, effort], (commands, args, _) =>
        Run(() => commands.SampleEvents(
            Settings(args, triageModel), args.GetValue(threshold), args.GetValue(eventCount),
            Sources(args).ToDictionary(s => s.Name, s => s.Weight)))),
    Step("review", "Fact-checks the events with web search (ANTHROPIC_API_KEY)", [reviewModel, effort], (commands, args, ct) =>
        commands.ReviewAsync(Claude(), new FullTextClient(HttpClients.Web()), Settings(args, reviewModel), ct)),
    Step("report", "Compares the results with the golden set and computes the costs", [], (commands, _, _) =>
        Run(commands.WriteReport)),
};

try
{
    return await root.Parse(args).InvokeAsync(new InvocationConfiguration { EnableDefaultExceptionHandler = false });
}
catch (Exception e) when (e is UserException or HttpRequestException or ExecutionRejectedException)
{
    Console.Error.WriteLine(e.Message);
    return 1;
}
catch (OperationCanceledException)
{
    Console.Error.WriteLine("Interrupted. Finished results are saved and the next run continues from them.");
    return 1;
}

Command Step(string name, string description, Option[] options, Func<Commands, ParseResult, CancellationToken, Task> run)
{
    var command = new Command(name, description) { dir };
    foreach (var option in options) command.Options.Add(option);
    command.SetAction((args, ct) => run(new Commands(new Workspace(args.GetValue(dir)!), Console.Out), args, ct));
    return command;
}

ModelSettings Settings(ParseResult args, Option<string> model) => new(args.GetValue(model)!, args.GetValue(effort)!);

IReadOnlyList<FeedSource> Sources(ParseResult args)
{
    var path = args.GetValue(sourcesFile)!;
    return File.Exists(path)
        ? CoreJson.Parse<List<FeedSource>>(File.ReadAllText(path))
        : throw new UserException($"The list of sources {path} is missing. Run from the root of the repository, or use --sources.");
}

ClaudeClient Claude() => new(HttpClients.Anthropic(), Key("ANTHROPIC_API_KEY"));

static string Key(string variable) => Environment.GetEnvironmentVariable(variable) is { Length: > 0 } key
    ? key
    : throw new UserException($"The environment variable {variable} is missing.");

static Option<int> Count(int value) => new("--count") { Description = "Number of rows", DefaultValueFactory = _ => value };

static Task Run(Action action)
{
    action();
    return Task.CompletedTask;
}
