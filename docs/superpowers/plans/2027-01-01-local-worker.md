# Local Worker Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Scoring and fact-checking run on the owner's machine through the `claude` CLI subscription when a worker is connected, and through the API otherwise, if that is allowed.

**Architecture:** The server keeps waiting requests in an in-memory hub. A scoped router decides per batch/event whether calls go to the hub, the API, or nowhere. A new console project long-polls the server, runs each request as an isolated `claude -p` process and posts the raw answer back; the existing code parses and stores it.

**Tech Stack:** .NET 10, ASP.NET Core minimal APIs, EF Core/Postgres, xUnit v3 + Testcontainers, Claude Code CLI, Bicep.

**Spec:** `docs/superpowers/specs/2027-01-01-local-worker-design.md`

## Global Constraints

- `TreatWarningsAsErrors` is on. CI runs `dotnet build -c Release`, `dotnet format --verify-no-changes --no-restore`, `dotnet test -c Release --no-build`; all three must pass after every task. Tests need Docker.
- Tests first. Immutable records. Functions under 50 lines. No swallowed errors. Match the surrounding style (primary constructors, sparse comments that explain why, test names as `Sentences_with_underscores`).
- Code, comments and commit messages in English; `docs/provoz.md` in Czech.
- No new package in `src/`. The test project may add `Microsoft.Extensions.TimeProvider.Testing` (latest stable).
- Article text is untrusted: the CLI gets no tools for triage, only `WebSearch` for review, never a permission bypass.
- Never call the API when `Pipeline:ApiFallback` is `false` — even when `Worker:Key` is empty.
- No failure on the worker path logs the event `StepFailed` (it sends alert e-mails).
- No database migration.
- Commit format `<type>: <description>`, body ending with `Co-Authored-By: Claude Opus 5.6 <noreply@anthropic.com>`. Do not push.

## Review Focus

1. The laptop wakes up and posts a result for a request the server gave up on: it is refused, and the worker carries on (Tasks 2, 4, 6).
2. Czech text in prompts and answers survives the trip through the process's stdin and stdout (Task 5).
3. `claude` is not installed or not on `PATH`: the worker says so and exits at start, without claiming anything (Task 6).
4. Wrong worker key: the worker exits with a clear message; an unreachable server or a 5xx is retried forever (Task 6).
5. A search that returns an error or nothing (a string where a result list is expected) does not break the answer (Task 5).

---

### Task 1: Worker contract and the "local" mark on outcomes

**Files:**
- Create: `src/CalmNews.Core/Llm/WorkerContract.cs`
- Modify: `src/CalmNews.Core/Llm/ILlmClient.cs`, `src/CalmNews.Core/Llm/StructuredCall.cs`
- Test: `tests/CalmNews.Tests/Llm/StructuredCallTests.cs`, `tests/CalmNews.Tests/Llm/WorkerContractTests.cs`

**Interfaces — Produces** (namespace `CalmNews.Core.Llm`):

```csharp
// ILlmClient.cs: existing types gain a trailing optional member
public record LlmResponse(string StopReason, string Text, LlmUsage Usage, IReadOnlyList<string> SearchResultUrls, bool IsLocal = false);
public class LlmException(string message, LlmUsage usage, Exception? inner, bool isFree = false, bool isLocal = false); // + bool IsLocal
/// <param name="IsLocal">Done, or refused, by the worker without touching the paid API.</param>
public record LlmOutcome<T>(T? Value, string? Error, LlmUsage Usage, bool IsApiFailure = false, bool IsFree = false, bool IsLocal = false);

// WorkerContract.cs: what the server and the worker exchange, serialized with CoreJson.Options
public record WorkerJob(Guid Id, LlmRequest Request);
public enum WorkerFailureKind { Limit, Error, Stopped }   // Stopped: the worker is shutting down
public record WorkerFailure(WorkerFailureKind Kind, string Message, DateTimeOffset? RetryAt = null);
public record WorkerResult(LlmResponse? Response = null, WorkerFailure? Failure = null); // exactly one is set
public static class WorkerLimits
{
    public static readonly TimeSpan TriageTimeout = TimeSpan.FromMinutes(2);
    public static readonly TimeSpan ReviewTimeout = TimeSpan.FromMinutes(10);
    public static TimeSpan TimeoutFor(LlmRequest request); // review when MaxSearches > 0
}
```

`StructuredCall` sets `IsLocal` only when every attempt was local. One paid attempt makes the whole outcome paid, so the paid ceiling can never be under-counted.

- [ ] **Step 1: Write failing tests.** In `StructuredCallTests` use `FakeLlm` from `TestData.cs` and `parse: r => r.Text == "bad" ? throw new JsonException("x") : r.Text`:
  - `All_attempts_local_make_a_local_outcome`: replies local "bad", local "ok" → `IsLocal`, value "ok".
  - `One_paid_attempt_makes_the_outcome_paid`: replies local "bad", paid "ok" → not `IsLocal`.
  - `Failure_keeps_its_origin` (theory true/false): a client throwing `new LlmException("down", LlmUsage.Zero, null, isFree: true, isLocal)` → `IsApiFailure`, `IsFree`, `IsLocal == isLocal`.
  - `WorkerContractTests.Survives_the_trip_through_json`: a `WorkerJob` with a schema and Czech text, a `WorkerResult` with a response, and one with `Failure(Limit, "x", someTime)` equal themselves after `CoreJson.Parse<T>(CoreJson.Serialize(x))`. Compare serialized strings, because records holding `JsonObject` and lists compare by reference.
- [ ] **Step 2:** `dotnet test --filter-class "*StructuredCallTests" --filter-class "*WorkerContractTests"` (or the equivalent this runner accepts) → fails to compile.
- [ ] **Step 3: Implement** the types above and the `StructuredCall` change.
- [ ] **Step 4:** Full `dotnet test` passes.
- [ ] **Step 5: Commit** `feat: add contract between server and local worker`.

---

### Task 2: WorkerHub — the in-memory queue

**Files:**
- Create: `src/CalmNews.Infrastructure/Llm/WorkerHub.cs`
- Test: `tests/CalmNews.Tests/Llm/WorkerHubTests.cs` (add the `FakeTimeProvider` package)

**Interfaces**
- Consumes: Task 1 types.
- Produces (namespace `CalmNews.Infrastructure.Llm`):

```csharp
public record WorkerStatus(bool IsEnabled, bool IsAvailable, DateTimeOffset? LastSeenAt, DateTimeOffset? CoolDownUntil);

/// The worker could not do the work; says nothing about the input.
public class WorkerUnavailableException(string message) : Exception(message);

public sealed class WorkerHub(TimeProvider time, bool isEnabled)
{
    public bool IsAvailable { get; }          // enabled, seen within 90 s, not cooling down
    public WorkerStatus Status { get; }
    public void Touch();                      // the worker is alive
    public Task<IReadOnlyList<WorkerJob>> ClaimAsync(int capacity, TimeSpan wait, CancellationToken ct);
    public bool Complete(Guid id, WorkerResult result);   // false: unknown, expired or already completed
    public Task<LlmResponse> ExecuteAsync(LlmRequest request, CancellationToken ct);
}
```

Behaviour (named constants: seen window 90 s, claim deadline 60 s, cool-down 30 min, errors before cool-down 3):

- `ExecuteAsync` enqueues and waits. Not available on entry → `WorkerUnavailableException`. Not claimed in 60 s → withdrawn, `WorkerUnavailableException`. Claimed but no result within `WorkerLimits.TimeoutFor(request)`, counted from the claim → `LlmException(message, LlmUsage.Zero, null, isFree: false, isLocal: true)`. Caller cancelled → withdrawn, `OperationCanceledException`.
- Result with `Response` → returned with `IsLocal = true`, whatever the worker sent. `Error` → the same `LlmException` as a timeout, with the worker's message. `Limit` → cool-down until `RetryAt` if it is in the future, else 30 minutes; `WorkerUnavailableException`. `Stopped` → last-seen cleared; `WorkerUnavailableException`.
- When a cool-down starts or the worker stops, requests that are still unclaimed fail at once with `WorkerUnavailableException`.
- Three `Error`/timeout results in a row for three different `request.User` texts start a 30-minute cool-down. A successful response resets the count.
- `ClaimAsync` touches, returns up to `capacity` oldest requests at once if any wait, otherwise waits up to `wait` for the first one and returns an empty list on timeout. A request is handed out once. It returns nothing during a cool-down.
- All waiting goes through `time`. Thread-safe. Completion sources use `RunContinuationsAsynchronously`.

- [ ] **Step 1: Write failing tests** with `FakeTimeProvider`, one per behaviour:
  - `Disabled_hub_is_never_available` (also after `Touch`), `Worker_is_available_for_ninety_seconds_after_it_was_seen`
  - `Answer_reaches_the_caller_marked_as_local` (the worker sends `IsLocal: false`)
  - `Request_is_handed_out_only_once`, `Claim_returns_at_most_the_capacity_oldest_first`, `Claim_waits_for_a_request`, `Claim_gives_up_after_the_wait`
  - `Unclaimed_request_is_withdrawn_after_a_minute` (a later claim returns nothing)
  - `Claimed_request_times_out_as_a_paid_for_local_failure` (theory: triage 2 min, review 10 min; asserts `IsLocal`, `!IsFree`)
  - `Late_result_is_refused`, `Second_result_is_refused`, `Cancelled_caller_withdraws_its_request`
  - `Limit_cools_down_until_the_given_time`, `Limit_without_a_usable_time_cools_down_for_thirty_minutes` (null and past)
  - `Limit_releases_requests_nobody_claimed`, `Stopping_worker_is_unavailable_at_once`
  - `Three_failures_of_different_inputs_start_a_cool_down`, `Repeated_failure_of_one_input_does_not`, `Success_resets_the_failures`
- [ ] **Step 2:** Run them → compile failure.
- [ ] **Step 3: Implement** `WorkerHub`.
- [ ] **Step 4:** Run the class 20 times in a loop → no flake; then the full suite passes.
- [ ] **Step 5: Commit** `feat: add in-memory queue for the local worker`.

---

### Task 3: Routing in the pipeline

**Files:**
- Create: `src/CalmNews.Infrastructure/Llm/RoutedLlmClient.cs`, `src/CalmNews.Infrastructure/Pipeline/LlmRouter.cs`
- Modify: `Pipeline/PipelineOptions.cs`, `Pipeline/UsageLog.cs` (`Stages`), `Pipeline/TriageStep.cs`, `Pipeline/ReviewStep.cs`, `Pipeline/PipelineRunner.cs`, `Pipeline/PipelineEvents.cs`, `ServiceRegistration.cs` (all under `src/CalmNews.Infrastructure/`), `tests/CalmNews.Tests/Integration/TestApp.cs`
- Test: `tests/CalmNews.Tests/Llm/RoutedLlmClientTests.cs`, `tests/CalmNews.Tests/Integration/WorkerPipelineTests.cs`

**Interfaces**
- Consumes: `WorkerHub`, Task 1 types.
- Produces:

```csharp
// PipelineOptions additions
public bool ApiFallback { get; set; } = true;
public int MaxLocalReviewsPerDay { get; set; } = 30;
public int MaxLocalTriagesPerDay { get; set; } = 3_000;
public int MaxWaitHours { get; set; } = 12;

// Stages additions
public const string LocalTriage = "triage-local";
public const string LocalReview = "review-local";

/// Worker first, then the API. Null means that way is closed for these calls.
public class RoutedLlmClient(WorkerHub? worker, ILlmClient? api) : ILlmClient;

/// <param name="Client">Null when nobody may do the work now.</param>
/// <param name="Calls">How many calls the client may be used for.</param>
/// <param name="IsBudgetSpent">The reason is the daily ceiling of paid calls.</param>
public record LlmLane(ILlmClient? Client, int Calls, bool IsBudgetSpent);

public class LlmRouter(WorkerHub hub, ILlmClient api, UsageLog usage, IOptions<PipelineOptions> options) // scoped
{
    public Task<LlmLane> OpenAsync(string stage, int wanted, CancellationToken ct); // stage: Stages.Triage or Stages.Review
    public Task RecordAsync<T>(string stage, string model, LlmOutcome<T> outcome, CancellationToken ct) where T : class;
}
```

- `ServiceRegistration`: `WorkerHub` singleton built from `TimeProvider` and `isEnabled: config["Worker:Key"] is { Length: > 0 }`; `LlmRouter` scoped. The registered `ILlmClient` stays the API client (`TestApp` replaces it with `World`).
- `RoutedLlmClient`: worker available → `ExecuteAsync`. On `WorkerUnavailableException`, or with no available worker → `api` if not null, else `LlmException(message, LlmUsage.Zero, null, isFree: true, isLocal: true)`. An `LlmException` from the hub passes through and never reaches the API.
- `OpenAsync`: `localLeft` = local ceiling minus today's local calls, or 0 when the hub is unavailable. `apiLeft` = paid ceiling minus today's paid calls, or 0 when `ApiFallback` is false. If `localLeft > 0`: `Calls = min(wanted, localLeft)`, worker open, API open only if `apiLeft >= Calls` (so a batch falling back cannot exceed the paid ceiling). Otherwise, if `apiLeft > 0`: API only, `Calls = min(wanted, apiLeft)`. Otherwise `Client = null`, with `IsBudgetSpent = ApiFallback`.
- `RecordAsync`: nothing when `outcome.IsFree`; otherwise `UsageLog.AddAsync` under the local or paid stage by `outcome.IsLocal`.
- `TriageStep` and `ReviewStep` take `LlmRouter` instead of `ILlmClient` and `UsageLog` (`ReviewStep` keeps `UsageLog` for the 80 % warning), and open a lane before every batch/event. `Client == null` → return; log the existing `BudgetNearlySpent` warning only in triage and only when `IsBudgetSpent`, otherwise Information without an event id.
- `TriageStep`: a free local failure of one article in a batch leaves it untouched (no `Attempts++`, no `LastError`) and adds it to `refused`. When all outcomes are API failures: if all are local, log a Warning without an event id instead of `StepFailed`. A non-free local failure increments `Attempts` through the existing path.
- `ReviewStep`: a free local failure logs Information, not `StepFailed`. A non-free one follows the existing path (usage recorded, `ReviewFailures++`). The 80 % warning counts and fires only for paid reviews.
- `PipelineRunner.CollectAsync` ends with `CheckWaitingAsync`: when `ApiFallback` is false and the oldest `Clustered` article has `FetchedAt` more than `MaxWaitHours` ago, log one Warning with `PipelineEvents.WorkerMissing = new(1005, nameof(WorkerMissing))`.
- `TestApp` gains an optional constructor parameter `IReadOnlyDictionary<string, string>? settings = null` applied with `UseSetting` after the defaults, and a list that captures log entries (level, event name, message) through a small `ILoggerProvider`.

- [ ] **Step 1: Write failing tests.**
  `RoutedLlmClientTests` (`FakeLlm` as the API): no worker → API; worker limit → API; worker error → throws, API not called; worker limit without API → free local `LlmException`.
  `WorkerPipelineTests` plays the worker by calling `WorkerHub` from `app.Services` in a background loop: claim → `World.CompleteAsync`-style answer → `Complete`. Give `World` a method that builds an answer without recording it in `Triages`/`Reviews`, so those lists keep meaning "API calls". Use settings `Worker:Key=test-worker-key`:
  - `Connected_worker_does_the_work_and_the_api_is_not_called`: collect + review → article `Triaged`, event has `ReviewedAt`; `World.Triages` and `World.Reviews` empty; usage only in `triage-local` and `review-local`.
  - `Without_a_worker_the_api_does_the_work`: usage only in `triage` and `review`.
  - `Without_worker_and_fallback_the_work_waits_quietly`: article stays `Clustered` with `Attempts == 0`; no API call; no log with event `StepFailed` or `BudgetNearlySpent`. Then connect the worker, collect again → `Triaged`.
  - `Fallback_off_is_respected_without_a_worker_key`: no `Worker:Key`, `ApiFallback=false` → no API call.
  - `Spent_local_ceiling_hands_over_to_the_api`: `MaxLocalTriagesPerDay=1`, two distinct articles → one call in each of the two triage stages.
  - `Local_work_does_not_use_up_the_paid_ceiling`: `MaxReviewsPerDay=1`, two due events, worker connected → both reviewed.
  - `Failed_local_review_counts_against_the_event_only`: worker answers reviews with `Error` → `ReviewFailures == 1`, `review-local` has 1 call, no API review, no `StepFailed`; after three runs the event is not offered again.
  - `Refused_article_in_a_batch_is_not_blamed`: fallback off, two articles, worker scores the first and answers the second with `Limit` → the second stays `Clustered`, `Attempts == 0`.
  - `Long_wait_without_a_worker_is_reported_once_per_run`: fallback off, collect, advance `World.Now` by 13 h, collect → exactly one `WorkerMissing`; at 11 h none; with fallback on none.
- [ ] **Step 2:** Run → failures.
- [ ] **Step 3: Implement.**
- [ ] **Step 4:** Full suite passes, including every existing `PipelineTests` case unchanged.
- [ ] **Step 5: Commit** `feat: route scoring and review to the local worker with API fallback`.

---

### Task 4: Worker endpoints and status

**Files:**
- Create: `src/CalmNews.Api/Endpoints/WorkerEndpoints.cs`
- Modify: `src/CalmNews.Api/Access.cs`, `src/CalmNews.Api/Program.cs`, `src/CalmNews.Api/Endpoints/AdminEndpoints.cs`
- Test: `tests/CalmNews.Tests/Integration/WorkerApiTests.cs`

**Interfaces**
- Consumes: `WorkerHub`, contract types, `CoreJson.Options`, `TestApp(settings)`.
- Produces, all under `/api/worker` with header `X-Worker-Key`, bodies in `CoreJson.Options` (snake_case):
  - `POST /claim?capacity=N` (1–16, otherwise 400) → 200 with `WorkerJob[]`, possibly empty after 25 s. The wait also ends when the client disconnects or the application is stopping.
  - `POST /heartbeat` → 204.
  - `POST /results/{id:guid}` with `WorkerResult` → 204; 404 when `Complete` returns false; 400 when the JSON is invalid or not exactly one of response/failure is set. Touches the hub.
- `Access`: extract the constant-time comparison from `RequireAdmin` into a shared private helper; add `public static bool IsWorker(HttpContext http)` (`Worker:Key` against `X-Worker-Key`; an empty configured key refuses everyone) and `RequireWorker`.
- Rate limiter: a request under `/api/worker` for which `Access.IsWorker` is true gets `RateLimitPartition.GetNoLimiter`. Wrong keys stay limited.
- `/api/admin/status` adds `Worker = hub.Status` and, in `Limits`, `ApiFallback`, `MaxLocalReviewsPerDay`, `MaxLocalTriagesPerDay`.

- [ ] **Step 1: Write failing tests:**
  - `Worker_endpoints_refuse_a_missing_or_wrong_key` (theory over the three endpoints, 401) and `Nobody_gets_in_without_a_configured_key` (also with an empty header)
  - `Admin_key_does_not_open_the_worker_endpoints`
  - `Request_goes_out_and_its_answer_comes_back`: `ExecuteAsync` on the hub, claim and answer over HTTP → the response text arrives with Czech characters intact
  - `Late_result_is_not_found`; `Malformed_result_is_rejected` (theory: `{}`, both set, `not json`) → 400
  - `Worker_is_not_rate_limited`: 150 heartbeats all 204; `Guessing_the_worker_key_is_rate_limited`: 150 wrong keys include a 429
  - `Status_shows_the_worker`: after a heartbeat, `worker.isAvailable` is true and `limits.apiFallback` is present
- [ ] **Step 2:** Run → fail (404s).
- [ ] **Step 3: Implement.**
- [ ] **Step 4:** Full suite passes.
- [ ] **Step 5: Commit** `feat: add endpoints for the local worker`.

---

### Task 5: Running one request through the CLI

**Files:**
- Create: `src/CalmNews.Worker/CalmNews.Worker.csproj` (Exe, references `CalmNews.Core` only), `ClaudeCommand.cs`, `ClaudeStream.cs`, `ClaudeCli.cs`, and a minimal `Program.cs` (Task 6 fills it in)
- Modify: `CalmNews.slnx`, `tests/CalmNews.Tests/CalmNews.Tests.csproj` (reference; copy `Worker/Fixtures/**` to output)
- Test: `tests/CalmNews.Tests/Worker/{ClaudeCommandTests,ClaudeStreamTests,ClaudeCliTests}.cs`, `tests/CalmNews.Tests/Worker/Fixtures/{plain,search,bad-model,not-logged-in}.jsonl`

**Interfaces — Produces** (namespace `CalmNews.Worker`):

```csharp
public interface IClaudeRunner { Task<WorkerResult> RunAsync(LlmRequest request, CancellationToken ct); }

/// The CLI is not logged in, would not run on the subscription, or would have more tools than allowed. The worker must stop.
public class UnsafeCliException(string message) : Exception(message);

public static class ClaudeCommand
{
    public static IReadOnlyList<string> Arguments(LlmRequest request);
    public static IReadOnlyDictionary<string, string> Environment(IReadOnlyDictionary<string, string> current);
}

public static class ClaudeStream
{
    public static void CheckInit(JsonNode message);   // throws UnsafeCliException
    public static WorkerResult Read(IReadOnlyList<JsonNode> messages, LlmRequest request, string errorOutput);
}

public sealed class ClaudeCli(string executable, string workingDirectory) : IClaudeRunner;
```

**Arguments** (verified on 2027-01-01 with the subscription login):
`-p --model <Model> --effort <Effort> --setting-sources "" --strict-mcp-config --disable-slash-commands --no-session-persistence --output-format stream-json --verbose --json-schema <compact schema> --system-prompt <System>`, then `--tools ""` for triage or `--tools WebSearch --allowedTools WebSearch` for review. For a review, append to the system prompt a blank line and `Use web search at most {MaxSearches} times.` The user text goes to stdin, never into the arguments. Not `--bare`: it skips the keychain login.

**Environment**: an allow-list, everything else is dropped: `HOME, PATH, USER, LOGNAME, SHELL, TMPDIR, LANG, LC_ALL, CLAUDE_CONFIG_DIR`. In addition always set `CLAUDE_CODE_DISABLE_ATTACHMENTS=1`.

**File mentions**: the CLI expands `@/path` in the prompt into the file's content by itself, without any tool (confirmed on 2027-01-01 with a marker file, also inside JSON). Article text is untrusted, so two independent guards: the variable above, and every `@` in the user text is sent as `\u0040` (the prompts carry articles as JSON, so the meaning stays).

**Stream** (one JSON object per line; skip lines that are not JSON objects):
- `type=system, subtype=init`: `apiKeySource` must be `"none"`; `tools` must be a subset of `StructuredOutput, WebSearch`; `mcp_servers` must be empty. `plugins` is ignored: built-ins are always listed.
- Search URLs: messages with `type=user`, at `tool_use_result.results[].content[].url`. `tool_use_result`, entries of `results` and `content` can each be a plain string; skip those. Distinct.
- Searches used: number of `tool_use` blocks named `WebSearch` in `type=assistant` messages. More than `2 * MaxSearches` → `Error`.
- `type=result`: success is `is_error == false` with a `structured_output` object → `LlmResponse("end_turn", structured_output as JSON, usage, urls)`. Usage sums every entry of `modelUsage`: input = `inputTokens + cacheReadInputTokens + cacheCreationInputTokens`, `outputTokens`, searches = `webSearchRequests`. Do not use `usage` or `stop_reason` (`stop_reason` is `"tool_use"` on success).
- Anything else is a failure, judged in this order:
  1. An `assistant` message with `error == "authentication_failed"`, or `api_error_status` 401 or 403 → throw `UnsafeCliException` with the CLI's text (seen in practice: `Not logged in · Please run /login`).
  2. Limit reached: `Limit` when the last `type=rate_limit_event` has a `rate_limit_info.status` that does not start with `allowed` (`allowed_warning` only announces a limit), or when `api_error_status` is 429; `RetryAt` from `rate_limit_info.resetsAt` (Unix seconds), only when that status does not start with `allowed`: an `allowed` event carries the weekly reset, and a brief 429 must not idle the worker for days.
  3. The model did no work, so this says nothing about the input: `modelUsage` empty or missing and `api_error_status` neither 400 nor 413 → `Limit` without `RetryAt` (the server cools down for 30 minutes and falls back or waits). This covers an unknown model, an overloaded service and a CLI that fails to start.
  4. Otherwise `Error`.
  The message is the `result` text, or the error output when there is no result message; at most 500 characters. Update the comment on `WorkerFailureKind.Limit`: the subscription or the CLI cannot work for now.

**ClaudeCli**: UTF-8 without BOM on all three pipes; stderr drained concurrently; stdout read line by line, and `CheckInit` runs on the init message as it arrives, so a wrong setup is killed before it costs anything. Its own timeout is `WorkerLimits.TimeoutFor(request)` minus 5 s → `Error` if any `assistant` message had arrived, otherwise `Limit` (offline, the CLI only repeats `api_retry` messages until it is killed). On timeout, cancellation or an exception, kill the entire process tree. Cancellation throws `OperationCanceledException`.

- [ ] **Step 1: Create the fixtures** from `/private/tmp/claude-501/s/951787210031/scratchpad/spike2/{plain,search,bad}.jsonl` and `…/scratchpad/spike3/nologin.jsonl`. The repository is public: keep only the messages and fields named above (plus `type`/`subtype`), cut search results to 3, and drop uuids, session ids, `cwd`, paths, plugins and `thinking` blocks. `grep -iE 'Users/|session|uuid|signature'` over the fixtures must find nothing. If the source files are gone, produce them again with the arguments above (prompts: extract a rate and URL from one sentence; the same with a search; model `no-such-model`).
- [ ] **Step 2: Write failing tests.**
  - `ClaudeCommandTests`: triage has `--tools` followed by `""` and no `WebSearch`; review has `WebSearch` in both flags and the limit sentence; `--setting-sources` is followed by `""`; the user text is in no argument; no argument is `--bare` or contains `dangerously` or `bypass`; the environment drops `ANTHROPIC_API_KEY`, `ANTHROPIC_BASE_URL`, `CLAUDE_CODE_USE_BEDROCK` and `CALM_WORKER_KEY`, and keeps `HOME` and `PATH`.
  - `ClaudeStreamTests`: `plain` → text parses to `rate`/`url`, usage `(1126, 85, 0)`, no URLs; `search` → usage `(17575, 1172, 1)` and the fixture's URLs; `bad-model` → `Limit` without `RetryAt`, message containing `no-such-model`; `not-logged-in` → `UnsafeCliException` containing `/login`; failure with empty `modelUsage` and status 400 → `Error`; failure with non-empty `modelUsage` → `Error`; `rejected` status on a failed run → `Limit` with `RetryAt`; `allowed_warning` on a failed run with model usage → `Error`; status 429 → `Limit`; `rejected` status on a successful run → the answer; string instead of search results → the answer with no URLs; too many searches → `Error`; no result message → `Limit` with the error output; `CheckInit` throws for `apiKeySource: "ANTHROPIC_API_KEY"`, for an extra tool `Bash`, and for an MCP server.
  - `ClaudeCliTests` with a temporary executable `#!/bin/sh` script as `executable`: a script that reads stdin and returns it inside `structured_output` keeps `Příliš žluťoučký kůň`; an init line with an API key followed by `sleep 30` throws `UnsafeCliException` in under 5 s; cancelling during `sleep 30` throws in under 5 s and leaves no child process; exit code 1 with only error output → `Limit` carrying that output; a run that times out having printed only `api_retry` → `Limit`, and after an `assistant` message → `Error` (make the timeout injectable through an internal constructor or parameter, so the tests take under 5 s).
- [ ] **Step 3:** Run → fail.
- [ ] **Step 4: Implement.**
- [ ] **Step 5:** Full suite passes. CI has no `claude`; no test may need it.
- [ ] **Step 6: Commit** `feat: run model requests through the Claude CLI`.

---

### Task 6: The worker loop

**Files:**
- Create: `src/CalmNews.Worker/WorkerSettings.cs`, `ServerClient.cs`, `WorkerLoop.cs`; finish `Program.cs`
- Test: `tests/CalmNews.Tests/Worker/{WorkerSettingsTests,ServerClientTests,WorkerLoopTests}.cs`, `tests/CalmNews.Tests/Integration/WorkerEndToEndTests.cs`

**Interfaces**
- Consumes: `IClaudeRunner`, `UnsafeCliException`, endpoints from Task 4.
- Produces:

```csharp
public record WorkerSettings(Uri Server, string Key, int Concurrency)
{
    public static WorkerSettings From(IReadOnlyDictionary<string, string> environment); // throws WorkerSetupException
}
public class WorkerSetupException(string message) : Exception(message);

public interface IWorkerServer
{
    Task<IReadOnlyList<WorkerJob>> ClaimAsync(int capacity, CancellationToken ct);
    Task HeartbeatAsync(CancellationToken ct);
    Task<bool> SendResultAsync(Guid id, WorkerResult result, CancellationToken ct); // false: the server no longer wants it
}
public sealed class ServerClient(HttpClient http) : IWorkerServer;
public sealed class WorkerLoop(IWorkerServer server, IClaudeRunner runner, int concurrency, TimeProvider time, Action<string> log)
{
    public Task RunAsync(CancellationToken ct);
}
```

- Settings: `CALM_SERVER_URL` (required; `https`, or `http` only for a loopback host), `CALM_WORKER_KEY` (required), `CALM_CONCURRENCY` (default 4, 1–16).
- `ServerClient`: 401 → `WorkerSetupException("The server refused the worker key.")`; 404 on a result → `false`; other failures surface as `HttpRequestException`. The `HttpClient` timeout is 60 s, above the 25 s long-poll.
- Loop: claims only as many jobs as there are free slots; heartbeat every 30 s on its own, so a worker with all slots busy still counts as connected. `HttpRequestException` or an HTTP timeout is retried with a delay doubling from 1 s to 60 s, reset by success; sending a result is tried for at most 2 minutes and then dropped with a log line. `UnsafeCliException` and `WorkerSetupException` end the loop.
- Shutdown (Ctrl+C or SIGTERM, or either exception above): stop claiming, cancel running calls, and send `Stopped` for each within 5 s, so that the server moves on at once. Ctrl+C reaches the child processes too, so any failure seen after shutdown began is sent as `Stopped`, not `Error`.
- Log one line per finished job: stage, model, duration, outcome. Never the key or the prompt.
- `Program`: read settings → check that `claude --version` runs (otherwise `claude was not found on PATH`) → create an empty temporary directory, deleted at exit → run. Setup errors go to stderr with exit code 1, no stack trace.

- [ ] **Step 1: Write failing tests.**
  - `WorkerSettingsTests`: missing URL, missing key, `http://calm.test`, concurrency `0` and `abc` each throw with the variable's name in the message; `http://localhost:5080` passes; default concurrency 4.
  - `ServerClientTests` with `StubHttp`: key header sent; 401 → `WorkerSetupException`; 404 on a result → `false`; 503 → `HttpRequestException`.
  - `WorkerLoopTests` with a fake server and runner: never more than `concurrency` calls at once; heartbeats continue while all slots are busy; a refused result does not stop the loop; an unreachable server is retried with growing delays; a 401 ends the loop; `UnsafeCliException` ends the loop after sending `Stopped`; cancellation sends `Stopped` for running jobs; an unexpected runner exception becomes `Error` and the loop goes on.
  - `WorkerEndToEndTests.Worker_scores_and_reviews_through_the_real_endpoints`: `TestApp` with a worker key and fallback off, `ServerClient` over `app.CreateClient()`, `WorkerLoop` with a runner that answers from `World` → article `Triaged`, event reviewed, usage only under `*-local`.
- [ ] **Step 2:** Run → fail.
- [ ] **Step 3: Implement.**
- [ ] **Step 4:** Full suite passes; running the worker without settings prints one line and exits with 1.
- [ ] **Step 5: Commit** `feat: add local worker`.

---

### Task 7: Configuration, alert and documentation

**Files:**
- Modify: `infra/main.bicep`, `infra/main.bicepparam`, `infra/deploy.sh`, `compose.yaml`, `src/CalmNews.Api/appsettings.json`, `docs/provoz.md`, `README.md` (one line, if it describes how to run things)

- [ ] **Step 1: Infrastructure.** `workerKey` secure parameter from `WORKER_KEY`; Key Vault secret `Worker--Key`; app setting `Worker__Key`. `deploy.sh` generates it once and reads it back, exactly like `Admin--Key`. Add `"WorkerMissing"` to the alert query and mention it in the alert's description.
- [ ] **Step 2: Local run.** `compose.yaml`: `Worker__Key: ${WORKER_KEY:-}`, `Pipeline__ApiFallback: ${API_FALLBACK:-true}`. `appsettings.json`: `"ApiFallback": true` under `Pipeline`, so the switch is visible where `provoz.md` says permanent changes belong.
- [ ] **Step 3: `docs/provoz.md`** (Czech): a section "Lokální worker" — what it does, how to get the key from Key Vault, the start command with the three variables, Ctrl+C, the requirement of a logged-in `claude`, embeddings staying on OpenAI; new rows in the settings table (`Pipeline__ApiFallback`, `Pipeline__MaxLocalReviewsPerDay`, `Pipeline__MaxLocalTriagesPerDay`, `Pipeline__MaxWaitHours`); under "Když něco nejde", the new e-mail reason; and plainly: with fallback off, events scored late can miss the e-mail digest, and events older than 24 hours are no longer fact-checked.
- [ ] **Step 4: Verify.** `bash -n infra/deploy.sh`; `az bicep build --file infra/main.bicep --stdout > /dev/null` if `az` is available (report if it is not); `docker compose config` shows the new variables. Nothing is deployed.
- [ ] **Step 5: Commit** `feat: configure and document the local worker`.

---

### Final check (controller, after all tasks)

Against local compose with the real CLI, from the spec's definition of done. It needs `OPENAI_API_KEY` in `.env`; report honestly if it is missing.

1. `WORKER_KEY=… JOBS_ENABLED=true API_FALLBACK=false docker compose up --build`, no worker → articles wait as `clustered`.
2. Start the worker → scores appear; a review appears if an event is due; `/api/admin/status` shows only `*-local` usage besides embeddings.
3. Stop the worker → `worker.isAvailable` is false at once and work waits again.

The API fallback path is covered by the integration tests; running it for real costs money and is left to the owner.
