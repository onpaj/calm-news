# Local worker for scoring and fact-checking — design

Date: 2027-01-01. Status: approved by the owner on 2027-01-01.

## Intent

Scoring (triage) and fact-checking (review) are the only parts of the pipeline that call Claude, and
today they can only be paid for through the API (a review on Opus costs about 0.34 USD). The owner
already pays for a Claude subscription. When a worker is running on the owner's machine, those two
kinds of calls should run there, on the subscription. When it is not running, the cloud does them
through the API as today — but only if that is allowed by a setting.

This is an addition. Everything else (collecting, embedding, clustering, merging, digests, retention,
the web app) stays in the cloud and does not change.

## Goals

- With the worker running, triage and review calls are executed on the owner's machine through the
  logged-in `claude` CLI, and their results are saved by the server exactly as API results are.
- With the worker not running and fallback allowed, behaviour is the same as today.
- With the worker not running and fallback not allowed, work waits quietly and is picked up when the
  worker comes back. Nothing is marked failed because of the wait. Accepted by the owner: events
  scored late can miss the e-mail digest, and events older than 24 hours are no longer fact-checked;
  an event scored later than 24 hours after its last article appears neither in the web overview nor
  in the digest. `docs/operations.md` must say so.
- With no worker key configured, the feature is off and the application behaves exactly as today.
- The owner can see whether the worker is connected and how much ran on which path.

## Non-goals

- Embeddings stay on the OpenAI API.
- No auto-start (launchd, login item). The worker is started by hand; documented in `docs/operations.md`.
- One worker, one owner. No worker registry, no per-worker keys, no multiple concurrent workers.
- The evaluation tool (`CalmNews.Eval`) is not changed.

## Anti-goals

- Text from feeds reaching anything on the owner's machine besides the model. Article text is
  untrusted; a worker that lets the model read files or run commands would be a failure even if
  everything else worked.
- Alert e-mails every 15 minutes because the laptop is asleep.
- A call silently going to the paid API when fallback is switched off.
- Database credentials or the admin key on the owner's machine.

## Approaches

**A. Worker as a remote model executor over HTTPS — chosen.** The server builds each request as
today; the worker only executes it and returns the raw answer; the server validates and saves it.
The machine holds one worker key. Prompts, schemas, parsing and storage stay in one place, so prompt
changes never need a worker update.

**B. Run the existing steps locally against the Azure database.** Less code, but the production
database password sits on a laptop, the firewall has to follow a home IP address, and the local build
has to match the deployed schema on every migration. Rejected as fragile and exposed.

**C. The cloud calls into the owner's machine.** Needs an inbound tunnel. Rejected.

Chosen by the owner on 2027-01-01.

## How it works

### The seam

`TriageStep` and `ReviewStep` use `ILlmClient` and nothing else. The change sits behind that
interface; the steps keep their shape.

A new `ILlmClient` implementation (working name `RoutedLlmClient`) is registered in place of
`ClaudeClient` and decides per call:

1. Worker available → hand the request to the worker and wait for its answer.
2. Otherwise, fallback allowed → `ClaudeClient` (today's path).
3. Otherwise → fail with a free `LlmException` (see "Waiting quietly").

If the worker could not do the work for a call, that call continues at step 2. If the CLI ran and
failed on the input, it does not (see "Failure meaning").

### Handing a request to the worker

The waiting caller and the worker's HTTP requests meet in the same server process, so the queue is
in memory: a singleton holding pending requests, each with a completion the caller awaits. No table.
If the server restarts, the callers are gone too, and the pipeline re-creates the work on its next
run from article and event states, as it already does after any failed run.

Worker endpoints, under `/api/worker`, authorised by an `X-Worker-Key` header compared in constant
time like the admin key (`Worker:Key`; empty means every request is refused and the feature is off):

- **Claim**: long-poll. Returns waiting requests (id, model, effort, system, user, schema, max
  searches) or an empty answer after roughly 25 seconds. Every claim marks the worker as seen.
- **Result**: for a request id, either the answer (text, stop reason, token usage, search result
  URLs) or a failure with a kind: `limit` (subscription limit reached) or `error`.
- **Stop**: the worker's last call when it ends. Every request still open is released as "could not
  do the work", so nothing waits for a timeout.
- **Heartbeat**: keeps the worker connected while all its slots are busy.

A request nobody claims within 60 seconds counts as "worker could not do the work"; a claimed
request that gets no result within its timeout counts as `error` (see "Failure meaning").
Timeouts: 2 minutes for triage, 10 minutes for review (constants; builder may tune).

**Worker available** means: a key is configured, a claim arrived within the last 90 seconds, and the
worker is not in a cool-down. A `limit` failure starts a cool-down, during which calls go to step 2
or 3. All times go through `TimeProvider`.

During a deployment two server instances briefly overlap and the worker may be polling the one that
is not running the pipeline. That instance's caller sees no worker and falls back or waits. Accepted:
it lasts a minute or two.

### Waiting quietly

With no worker and no fallback, `TriageStep` and `ReviewStep` must not start at all: each asks the
router whether any executor is available, and if not, logs at Information level and returns.
Articles stay `Clustered`, events stay due, nothing counts as an attempt or failure.

If a worker disappears mid-run, remaining calls fail as free API failures, which the steps already
treat as "says nothing about this article/event, try next run". These must not raise `StepFailed`
alerts; the builder adjusts the log level for the case "no executor" versus "executor broke".

One warning, so a forgotten worker does not go unnoticed: when fallback is off and the oldest
article still in state `Clustered` was fetched more than `Pipeline:MaxWaitHours` (default 12) ago,
the collect job logs a warning with its own event id, at most once per run. Only articles are
measured: new ones arrive all day, so a missing worker always shows up there, while reviews also
wait for ordinary reasons (the local ceiling) and would give false alarms. Nothing is persisted for
this. Alert wiring follows the existing events.

### Failure meaning

Worker failures come in two kinds, and the result contract carries which one it is:

- **The worker could not do the work** — request never claimed, worker unreachable, subscription
  limit (`limit`), the worker is
  shutting down (`stopped`), or the CLI failed before the model did any work (service down, unknown
  model, CLI broken; reported as `limit` without a time, so a 30-minute cool-down follows). A CLI
  that is not logged in stops the worker with a message, so healthy articles never pay for it. Says nothing about the input. With fallback: the call goes to the API. Without:
  free failure, not recorded as usage, not counted against the article/event; retried next run.
- **The CLI ran on this input and did not produce a usable answer** — an answer that fails parsing
  or validation, a CLI error that is not a limit, more than twice the allowed searches, or a claimed
  request that timed out (`error`). This is recorded as local usage (so it counts toward the local
  ceiling) and as a failure of that article/event, exactly like an unusable API answer: the event's
  `ReviewFailures` goes up and it stops after `MaxFailures`; an article's `Attempts` goes up. It is
  not sent to the API afterwards — the input is the suspect, and a paid retry of it would be the
  most expensive kind.

A laptop that falls asleep mid-call therefore costs the affected event one of its three failures.
Accepted; `ReviewFailures` resets on the next successful review.

### Usage and ceilings

Subscription calls are recorded in `llm_usage` under their own stages (`triage-local`,
`review-local`), so paid ceilings and cost figures keep meaning "API". The existing
`MaxReviewsPerDay` and `MaxTriagesPerDay` apply to API calls only.

Worker calls get their own ceilings, so a busy news day cannot eat the subscription the owner also
works with: `Pipeline:MaxLocalReviewsPerDay` (default 30) and `Pipeline:MaxLocalTriagesPerDay`
(default 3000). When a local ceiling is reached, the worker counts as unavailable for that stage —
so fallback, if allowed, takes over under the paid ceilings.

This means the router has to know which stage a call belongs to and whether it ended up local or
paid, and the steps have to record usage under the right stage. How that is passed (a field on the
request/response, or a stage-specific client) is the builder's call.

`ArticleScore.Model` and `ClusterReview.Model` keep holding the model name.

### Settings

| Setting | Default | Meaning |
|---|---|---|
| `Worker:Key` | empty | Secret for the worker. Empty = feature off. Key Vault + bicep + `deploy.sh`, like `Admin:Key`. |
| `Pipeline:ApiFallback` | `true` | Whether the cloud may use the API when the worker is not available. |
| `Pipeline:MaxLocalReviewsPerDay` | 30 | Ceiling on reviews run by the worker per UTC day. |
| `Pipeline:MaxLocalTriagesPerDay` | 3000 | Ceiling on triages run by the worker per UTC day. |
| `Pipeline:MaxWaitHours` | 12 | With fallback off: warn when work has waited this long. |

`GET /api/admin/status` additionally shows when the worker was last seen, whether it is in cool-down,
and whether fallback is on. Usage by stage is already there.

### The worker

A new console project `src/CalmNews.Worker`, referencing `CalmNews.Core` only. Configuration from
environment: server URL, worker key, concurrency (default 4). Started with
`dotnet run --project src/CalmNews.Worker`; works against the Azure site and against local compose.

Loop: claim → run each request through the CLI (up to the concurrency limit) → post result. Network
errors are retried with backoff; the worker never exits because the server is unreachable. Ctrl+C
stops claiming and lets running calls finish or cancels them; unfinished ones simply time out on the
server.

Each request is one `claude -p` process. Verified by a trial run on 2027-01-01 (CLI on this machine,
subscription login):

- `--json-schema` gives the validated answer in the final `result` message (`structured_output`).
- `--output-format stream-json --verbose` exposes each web search's results in
  `tool_use_result.results[].content[].url`. These become `SearchResultUrls`, so
  `EventReview.Parse` keeps checking links against what the search really returned.
- The final message carries token usage; `modelUsage.<model>.webSearchRequests` carries the search
  count.
- Without isolation flags the CLI loaded the owner's plugins, hooks and 260 tools into the call.

Hard requirements for the invocation:

- **Tools**: none for triage; `WebSearch` only for review (`--tools`). Never file, shell, fetch or
  MCP tools. No permission bypass.
- **Isolation**: no user/project settings, plugins, hooks, skills, MCP servers or session files
  (`--setting-sources ""`, `--strict-mcp-config`, `--disable-slash-commands`,
  `--no-session-persistence`); working directory is an empty temporary directory.
- **No file mentions**: the CLI expands `@/path` in the prompt into the file's content by itself,
  even with no tools (confirmed with a marker file). `CLAUDE_CODE_DISABLE_ATTACHMENTS=1` is always
  set, and `@` in the user text is escaped as well, so one CLI change cannot reopen the hole.
- **Nothing about the owner**: the CLI tells the model the account's e-mail address, the working
  directory and the operating system, even with its system prompt replaced (confirmed).
  `CLAUDE_CODE_DISABLE_ENVIRONMENT_INFO=1` removes the directory and the system (confirmed). Nothing
  documented removes the address, so the worker learns it from `claude auth status --json` and
  refuses an answer that contains it or the home directory.
- **No paid extra usage**: a rate-limit event with `isUsingOverage: true` counts as a reached limit,
  also when the run succeeded.
- **Not `--bare`**: it skips the keychain, which holds the subscription login.
- **Subscription, not a key**: `ANTHROPIC_API_KEY` and related variables are removed from the child
  environment, and the worker checks the `init` message's `apiKeySource`; if a key is in use it
  refuses to run and says why.
- **Prompt**: the request's system text replaces the default system prompt (`--system-prompt`);
  the user text goes in on stdin, not on the command line (size and process-list exposure).
- `--model` and `--effort` come from the request. `MaxTokens` has no CLI equivalent and is ignored.
- **Search limit**: the CLI has no `max_uses`. The worker appends one line to the system prompt
  stating the limit, and fails the call if the stream shows more than twice that many searches.
- A successful run maps to stop reason `end_turn`.
- **Limit detection** does not rely on error text. The stream contains `rate_limit_event` messages
  with `rate_limit_info.status` (`"allowed"` in the trial run) and `resetsAt` (Unix seconds). A
  failed run whose last such event has a status not starting with `allowed` maps to `limit`, and the
  cool-down lasts until `resetsAt` when present (30 minutes otherwise). What the CLI prints at a
  real limit could not be produced on demand, so as a safety net three `error` results in a row
  from different inputs also start a 30-minute cool-down.

The trial run's raw output is at
`/private/tmp/claude-501/s/951787210031/scratchpad/spike/out.jsonl` (temporary directory). The
first task of the plan copies a trimmed version into the test project as a fixture — without the
`thinking` signatures, hook output and the tool list — and captures a second one without search. If
the file is gone by then, the task re-runs the two calls on the owner's machine.

The CLI runner sits behind an interface so everything else is testable without the CLI.

## Constraints

- The site's rate limiter allows 120 requests per minute per IP. Worker traffic (claims plus results
  for bursts of triage) must stay under it or be exempted after the key check.
- App Service closes idle requests after 230 seconds; long-poll stays well below.
- The pipeline holds the database advisory lock and the single Hangfire worker while waiting for the
  worker machine, as it does today while waiting for the API. CLI calls are slower (process start,
  subscription throughput), so a large backlog takes longer; other jobs wait meanwhile. Accepted.
- Project rules apply: tests first, immutable records, small files, no swallowed errors.

## Testing

- Router: unit tests with fake time for every branch (worker seen / stale / cool-down / local ceiling
  / fallback on and off / timeout then fallback).
- Stream parser: unit tests on captured CLI output (a trimmed fixture from a real run, with and
  without search, success and error).
- Endpoints and steps: integration tests through the existing `TestApp` — a test worker claims and
  answers; worker absent with fallback off leaves articles `Clustered` and logs no `StepFailed`;
  wrong or missing key is refused; empty `Worker:Key` refuses everything.
- Worker loop: tests with a fake CLI runner and a fake server.
- The real CLI is not run in CI. One manual end-to-end check against local compose is part of done:
  worker up → an article gets a score and an event gets a review with `*-local` usage and no API
  calls; worker stopped, fallback off → work waits; fallback on → API path.
- Recommended, not required: run a sample through both paths and compare scores, since the CLI wraps
  the model differently from the raw API.

## Left to the builder

Names, file layout, DTO shapes, how stage and path travel through `ILlmClient`, exact timeouts and
poll intervals, batching of claims/results, log event ids, and the wording of `docs/operations.md`.
