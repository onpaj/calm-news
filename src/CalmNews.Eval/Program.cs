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

var dir = new Option<string>("--dir") { Description = "Složka s jedním měřeným dnem", DefaultValueFactory = _ => "data/day" };
var sourcesFile = new Option<string>("--sources") { Description = "Seznam zdrojů", DefaultValueFactory = _ => "eval/sources.json" };
var effort = new Option<string>("--effort") { Description = "low, medium, high, xhigh, max", DefaultValueFactory = _ => "medium" };
var triageModel = new Option<string>("--model") { Description = "Model triáže", DefaultValueFactory = _ => TriageModel };
var reviewModel = new Option<string>("--model") { Description = "Model revize", DefaultValueFactory = _ => ReviewModel };
var limit = new Option<int?>("--limit") { Description = "Jen prvních N článků, na zkoušku" };
var window = new Option<double>("--window-hours") { Description = "Jak staré články ještě vzít", DefaultValueFactory = _ => 24 };
var duration = new Option<double>("--for-hours") { Description = "Jak dlouho sbírat po 15 minutách; 0 = jednou", DefaultValueFactory = _ => 0 };
var threshold = new Option<double>("--threshold") { Description = "Podobnost pro spojení do události (T_high)", DefaultValueFactory = _ => ClusteringThresholds.High };
var articleCount = Count(200);
var pairCount = Count(60);
var eventCount = Count(15);

var root = new RootCommand("calm-news: prototyp a měření (fáze 0)")
{
    Step("fetch", "Stáhne články ze všech zdrojů a přidá je k už staženým", [sourcesFile, window, duration], (commands, args, ct) =>
        commands.FetchAsync(new FeedClient(HttpClients.Web()), Sources(args), TimeSpan.FromHours(args.GetValue(window)), TimeSpan.FromHours(args.GetValue(duration)), ct)),
    Step("embed", "Spočítá embeddingy (OPENAI_API_KEY)", [], (commands, _, ct) =>
        commands.EmbedAsync(new EmbeddingClient(HttpClients.OpenAi(), Key("OPENAI_API_KEY")), ct)),
    Step("triage", "Ohodnotí články (ANTHROPIC_API_KEY)", [triageModel, effort, limit], (commands, args, ct) =>
        commands.TriageAsync(Claude(), Settings(args, triageModel), args.GetValue(limit), ct)),
    Step("sample-articles", "Připraví tabulku článků k ručnímu označení", [articleCount], (commands, args, _) =>
        Run(() => commands.SampleArticles(args.GetValue(articleCount)))),
    Step("sample-pairs", "Připraví tabulku párů k ručnímu označení", [pairCount], (commands, args, _) =>
        Run(() => commands.SamplePairs(args.GetValue(pairCount)))),
    Step("sample-events", "Připraví nejvýznamnější události pro revizi", [eventCount, threshold, sourcesFile, triageModel, effort], (commands, args, _) =>
        Run(() => commands.SampleEvents(
            Settings(args, triageModel), args.GetValue(threshold), args.GetValue(eventCount),
            Sources(args).ToDictionary(s => s.Name, s => s.Weight)))),
    Step("review", "Ověří události s vyhledáváním na webu (ANTHROPIC_API_KEY)", [reviewModel, effort], (commands, args, ct) =>
        commands.ReviewAsync(Claude(), new FullTextClient(HttpClients.Web()), Settings(args, reviewModel), ct)),
    Step("report", "Porovná výsledky se zlatou sadou a spočítá náklady", [], (commands, _, _) =>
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
    Console.Error.WriteLine("Přerušeno. Hotové výsledky zůstaly uložené, další spuštění naváže.");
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
        : throw new UserException($"Chybí seznam zdrojů {path}. Spouštěj z kořene repozitáře, nebo použij --sources.");
}

ClaudeClient Claude() => new(HttpClients.Anthropic(), Key("ANTHROPIC_API_KEY"));

static string Key(string variable) => Environment.GetEnvironmentVariable(variable) is { Length: > 0 } key
    ? key
    : throw new UserException($"Chybí proměnná prostředí {variable}.");

static Option<int> Count(int value) => new("--count") { Description = "Počet řádků", DefaultValueFactory = _ => value };

static Task Run(Action action)
{
    action();
    return Task.CompletedTask;
}
