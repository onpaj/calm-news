# calm-news: implementation plan

Status: proposal for approval · 2027-01-01

## 1. Goal

A news digest without sensationalism. The application continuously downloads the RSS feeds of major (primarily Czech) media, scores each article once, joins articles about the same event, has important events checked by a stronger model with web search, and presents the result as a short factual digest.

Success means:

- The daily digest has up to 3 events per category, typically 10–20 in total, and takes at most 5 minutes to read.
- No event is repeated in the digest.
- Each event shows how many sources confirm it and what is only a claim.
- It runs for a week without manual intervention.

Out of scope for the first version: native mobile apps, comments, original editorial content, an archive older than the retention period, full texts of articles in the UI.

## 2. Decisions

| # | Decision | Reason |
|---|---|---|
| R1 | The core is our own backend with a database, not a task in Claude or a standalone MCP server. | Only a backend can do periodic fetching, keep state for deduplication, score each article exactly once and be shared between people. |
| R2 | The unit of display is the **event** (a cluster of articles), not the article. | Deduplication is then a property of the data model, not an extra filter. The number of sources of an event is a free signal of significance. |
| R3 | Triage stores **scores**; thresholds are applied only when reading. | Every reader can have different thresholds, and tuning them costs no LLM call. |
| R4 | Review does not return a "percentage of truth" but a verification label and a breakdown into claims. | A model cannot recognise the truth of breaking news. It can compare sources, find the primary source and mark claims from a single source. |
| R5 | The full text of an article is downloaded only for review and is never displayed. | Less load on publishers' sites and less copyright risk. The UI shows our own summary and links to the sources. Photos are the exception: they are shown from the publisher's own address with a credit, to invited readers only, and belong to the legal consultation required before a public launch. |
| R6 | .NET 10, PostgreSQL with pgvector, a React PWA, one Docker image. | The same style as Heblo, only on the current LTS (.NET 8 has been out of support since November 2026). |
| R7 | The database runs on its own small PostgreSQL server (B1ms). Changed on 2027-01-01; it was originally meant to be on Heblo's server. | Heblo's server is at its limit: memory up to 96%, 36 of 50 connections. Another application would endanger Heblo. |
| R8 | Models are configuration, not a constant in the code. The model and the prompt version are stored with every score. | Prices and quality will be tuned (see chapter 9), and old scores must be distinguishable from new ones. |
| R9 | The first version has no user accounts. Access is through an invitation link, and the threshold profile is stored on the server under an anonymous ID. | Sharing with a few people without building a login. Accounts can be added later. |

## 3. Architecture

```
                 ┌───────────────────────────── one container ────────────────────────────┐
 RSS feeds ─────▶│ Ingest ─▶ Embedding ─▶ Clustering ─▶ Triage ─▶ Review ─▶ Digest        │
                 │   (Hangfire recurring jobs, each step reads its queue from the DB)     │
                 │                                                                        │
 browser/PWA ◀───│ ASP.NET Core API  +  static files of the React PWA  +  /feed.xml + MCP │
                 └───────────────┬───────────────────────────┬────────────────────────────┘
                                 │                           │
                        PostgreSQL + pgvector        Claude API, embedding API, e-mail
```

The steps of the pipeline do not communicate directly. Each step picks the rows in the state that belongs to it from the database, processes them and moves the state on. So a crash of any step loses nothing, and the step can be run again.

States of an article: `new` → `embedded` → `clustered` → `triaged` (or `failed`, with the number of attempts).

### Structure of the repo

```
src/
  CalmNews.Core/            domain, pipeline, interfaces (no dependency on infrastructure)
  CalmNews.Infrastructure/  EF Core, RSS client, Claude client, embedding client, e-mail
  CalmNews.Api/             host: API, Hangfire jobs, static files, MCP endpoint
  CalmNews.Eval/            console application for the prototype and prompt evaluation
web/                        React + Vite PWA
tests/
  CalmNews.Tests/           unit and integration tests (Testcontainers with pgvector)
eval/                       golden set: labelled articles and pairs for deduplication
infra/                      Bicep
docs/
```

## 4. Data model

Tables in PostgreSQL, migrations through EF Core. Vectors have 512 dimensions (see 5.2).

| Table | Key columns | Note |
|---|---|---|
| `sources` | `id`, `name`, `feed_url`, `language`, `enabled`, `etag`, `last_modified`, `last_fetched_at`, `last_error`, `weight`, `has_tiny_images` | `weight` is the credibility of the source, 0–1, set by hand. |
| `articles` | `id`, `source_id`, `url_canonical` (unique), `guid`, `title`, `perex`, `image_url`, `published_at`, `fetched_at`, `content_hash`, `embedding vector(512)`, `cluster_id`, `status`, `attempts` | `perex` is the lead of the article. The full text is not stored. |
| `article_scores` | `article_id`, `categories jsonb`, `significance`, `sensationalism`, `negativity`, `content_type`, `geo_scope`, `neutral_title`, `one_line_summary`, `model`, `prompt_version`, `scored_at` | 1:1 with the article. A separate table, in case articles are rescored with a new prompt version. |
| `keywords` + `article_keywords` | `keyword` (lemma, lower case), `kind` (`topic`, `person`, `org`, `place`) | For filtering and for queries through MCP. |
| `clusters` | `id`, `first_seen_at`, `last_article_at`, `article_count`, `source_count`, `significance`, `sensationalism`, `negativity`, `categories jsonb`, `neutral_title`, `review_status`, `review_count`, `centroid vector(512)` | Aggregates are recalculated whenever an article is added. |
| `cluster_reviews` | `id`, `cluster_id`, `verdict`, `summary`, `context`, `claims jsonb`, `sources jsonb`, `primary_source_url`, `hype_score`, `confidence`, `unknowns`, `model`, `prompt_version`, `created_at`, `input_tokens`, `output_tokens`, `search_count` | The history of reviews is kept; the last one applies. |
| `profiles` | `id` (random UUID), `name`, `thresholds jsonb`, `digest_email`, `digest_hour`, `created_at`, `is_admin`, `admin_id` (unique), `invite_token` | `thresholds` holds the thresholds by category, the global minimum significance and the reader's order of categories. `id` is also the access key; `admin_id` names the reader to the admin and opens nothing. `invite_token` is empty when the origin is unknown. |
| `invites` | `token`, `note`, `created_at`, `revoked_at`, `uses`, `email`, `sent_at` | Invitation links. `email` is erased when the invitation is first accepted or is revoked; `sent_at` is when Azure last accepted the e-mail. |
| `event_reads` | `profile_id`, `cluster_id`, `verdict`, `read_at` | What a reader marked as read, with the label they saw. |
| `topic_preferences` | `profile_id`, `keyword`, `level`, `updated_at` | What a reader asked to see more or less of, one level per keyword. |
| `digests` | `id`, `profile_id`, `date`, `cluster_ids`, `sent_at` | Prevents sending twice and repeating events. |
| `llm_usage` | `day`, `stage`, `model`, `calls`, `input_tokens`, `output_tokens`, `searches` | The basis for the daily budget and cost tracking. |

Indexes: HNSW on `articles.embedding` (`vector_cosine_ops`), b-tree on `articles(status)`, `articles(published_at)`, `clusters(last_article_at)`, GIN on `clusters.categories`.

## 5. Pipeline

### 5.1 Ingest (every 15 minutes)

1. For each enabled source, send a conditional GET (`If-None-Match`, `If-Modified-Since`). A 304 response means the end.
2. Parse RSS 2.0 and Atom; from each item take the title, the lead (without HTML), the link, the GUID and the time of publication.
3. Canonicalise the URL: host in lower case, no fragment, no tracking parameters (`utm_*`, `fbclid`, `dop_*` and similar).
4. Insert with `ON CONFLICT (url_canonical) DO NOTHING`. The second safeguard against exact duplicates is `content_hash` of the normalised title and lead within a source.
5. Write errors of a source to `sources.last_error`. After five errors in a row the source is temporarily skipped and a warning is logged.

Rules of politeness: one connection per host, our own `User-Agent` with a link to the repo, a timeout of 20 s.

A window of 15 minutes is safe: the fastest measured feed (iROZHLAS) holds 20 items for about 4.5 hours.

### 5.2 Embedding

The text for the embedding is `title + "\n" + lead`. The model is `text-embedding-3-small` with the parameter `dimensions: 512`. It is called in batches of up to 100 articles. The Claude API has no embedding endpoint, hence the second vendor.

### 5.3 Deduplication and clustering

For each article in the state `embedded`:

1. Find the 5 nearest articles of the last 72 hours by cosine similarity.
2. Similarity ≥ `T_high`: add the article to the cluster of the nearest neighbour.
3. Similarity < `T_low`: create a new cluster.
4. Between the thresholds: the decision is left to triage. It gets up to 3 candidate clusters (neutral title and time) and returns which one the article belongs to, or that it belongs to none.
5. Recalculate the aggregates of the cluster (see 5.5).

The defaults are `T_high = 0.82` and `T_low = 0.62`. They come from reading 60 pairs in phase 0; labelling by hand may still move them (see 10).

After each ingest, merging runs: two clusters whose centroids are more similar than `T_high` and which overlap in time are joined. This handles the case when the first articles about the same event came out in the same minute.

### 5.4 Triage (one call per article)

Input: the title, lead, source, time, categories from RSS (if the feed has them) and any candidate clusters. The content of the article is inserted as data in a marked block, and the model ignores instructions in it.

The output is structured JSON (`output_config.format`):

| Field | Type | Meaning |
|---|---|---|
| `categories` | object, values 0–1 | `domestic_politics`, `world_politics`, `war_security`, `economy`, `business`, `crime_accidents`, `justice`, `health`, `science`, `tech`, `society`, `culture`, `sport`, `celebrity_lifestyle`, `weather_disasters`, `local`. `domestic_politics` means Czech politics only; the internal politics of any other country is `world_politics`. |
| `significance` | 0–10 | By a rubric: how many people it concerns, for how long, how reversible it is, whether it is new information. |
| `sensationalism` | 0–10 | The difference between what the headline promises and what the lead says. Emotive words, question marks, "shock", vague pronouns. |
| `negativity` | 0–10 | The degree of negative content regardless of significance. |
| `content_type` | enum | `news`, `analysis`, `commentary`, `interview`, `live`, `advertorial`, `other` |
| `geo_scope` | enum | `local`, `cz`, `europe`, `world` |
| `keywords` | array, 3–8 | In Czech, base form, with a kind (`topic`, `person`, `org`, `place`). |
| `neutral_title` | text | A factual title of up to 90 characters, without judgement and without a question. |
| `one_line_summary` | text | One sentence on what happened. |
| `cluster_choice` | ID or `null` | Only when the article was given candidates. |

The significance rubric in the prompt has anchored examples for the values 2, 5 and 8, so that scores do not drift between versions.

Behaviour on errors: the response is read only with `stop_reason = end_turn`. `schema_enforcement_failed`, `refusal` and `max_tokens` increase `attempts`; after three attempts the article goes to `failed` and counts towards the cluster without a score.

### 5.5 Aggregation of a cluster

- `significance` = the maximum of the article scores weighted by the credibility of the source, plus a bonus of `min(1.5, 0.5 × (source_count − 1))`.
- `sensationalism` and `negativity` = the median over the articles.
- `categories` = the average over the articles.
- `neutral_title` = the neutral title of the article from the source with the highest weight. After a review, the title from the review replaces it.

### 5.6 Review (important events only)

It runs every 30 minutes for clusters that meet at least one condition:

- `significance ≥ 6.5`,
- `source_count ≥ 4` and `significance ≥ 5`.

Repeated review: when the number of sources has doubled since the last review, or when the verdict is `developing` and 6 hours have passed. At most 3 reviews per cluster. Above all this there is a **daily ceiling on the number of reviews** (default 25), read from `llm_usage`. Once it is used up, the clusters with the highest significance have priority the next day.

Input: the titles, leads and links of all articles of the cluster. For at most 3 articles from different sources, the full text is downloaded (respecting `robots.txt`, without bypassing paywalls) and passed to the model. The model has the `web_search` tool available.

The task for the model: find the primary source (press release, authority, study, recording), compare what the sources agree and differ on, separate facts from claims and speculation, judge whether the headlines match the content, and add the context needed for understanding.

Output (structured JSON):

| Field | Meaning |
|---|---|
| `verdict` | `confirmed` (several independent sources or a primary source), `single_source`, `developing`, `disputed`, `misleading` (true at its core, misleading presentation), `likely_false` |
| `neutral_title`, `summary` | A factual title and a summary of 3–5 sentences. |
| `claims[]` | Individual claims with the status `confirmed` / `reported` / `disputed` / `speculation` and links. |
| `primary_source_url` | If there is one. |
| `hype_score` | 0–10, how much the presentation of the news exaggerates its real impact. |
| `context`, `unknowns` | What is good to know and what is not known yet. |
| `confidence` | `low` / `medium` / `high` |
| `sources[]` | The URLs the model relied on. |

Two technical matters the implementation takes into account:

- When `web_search` is combined with structured output, the JSON contains no citations. So the model lists the links in the `sources[]` field and the code checks them against the URLs that were really returned in the `web_search_tool_result` blocks. A link that was not in the search results and is not among the articles of the cluster either is discarded.
- Server tools may end with `stop_reason = pause_turn`. The response is then added to the conversation unchanged and the request is sent again.

### 5.7 Delivery

- **Daily digest by e-mail** at the hour from the profile (default 7:00 Europe/Prague). It has a section per category, in the order from the profile, with at most 3 events each: the first ones, in the order of the lists below, of the last 24 hours that pass the thresholds of the profile and have not been in any digest yet.
- **Web/PWA**: a list of events with a filter by categories and thresholds, and the detail of an event with the verdict, claims and links to all sources.
- **RSS output** `/feed.xml?profile=…` with the same content as the digest, for feed readers.
- **MCP server** (phase 5): the tools `search_events`, `get_event`, `top_events` over the same database.

Wherever the thresholds apply, significance × category weight is also multiplied by the topic factor, 1 + 0.05 × the event's topic level. That level is the reader's highest level above 0 plus their lowest level below 0 among the event's keywords of kind `topic`, `person` and `org`; levels go from −6 to +6 and a missing one counts as 0. An event of significance 6.5 or more ignores a factor below 1, and lists put these events first, ordered by significance alone; all others follow, ordered by significance × factor.

### 5.8 Retention

A nightly job deletes articles, clusters, reviews and digests older than 30 days (by `last_article_at` of the cluster, so that running events do not break). Then `VACUUM (ANALYZE)` on the affected tables. The table `llm_usage` is not deleted.

Size estimate: about 1,000–1,500 articles a day, so up to 45,000 rows in the 30-day window. With vectors of 512 dimensions and the indexes, the database comes out at the low hundreds of MB.

## 6. API

| Method | Path | Purpose |
|---|---|---|
| GET | `/api/events?from&to&categories&minSignificance&maxSensationalism&q&includeRead` | A list of events; the thresholds from the profile can be overridden by parameters. Without a category and `q` it is ordered by category sections, at most 3 events each; otherwise it is one list. Inside a section or the list, events of significance 6.5 or more come first, ordered by significance alone, and all others follow, ordered by significance × topic factor. The reader's topic levels change what is listed and the order of events under 6.5. Events the reader marked as read are left out unless `includeRead` is true or there is a search text `q`; each item says `isRead` and carries `topics`, the keywords an action would move. |
| GET | `/api/events/{id}` | Detail: review, claims, articles, sources, keywords, and `isRead` for the reader who asks. |
| PUT | `/api/events/{id}/read` | Marks the event as read, with the label the reader saw. |
| DELETE | `/api/events/{id}/read` | Takes the mark back. |
| POST | `/api/events/{id}/preference` | Asks for more or less of the event: `{ "direction": "more" \| "less" }` moves the level of each of its topics by one and returns the new levels. |
| GET | `/api/profile/topics` | Every topic level of the profile. |
| DELETE | `/api/profile/topics?keyword` | Forgets one keyword, or all of them without the parameter. |
| GET / PUT | `/api/profile` | Thresholds and digest settings. The answer also says `isAdmin`, which cannot be changed here. |
| POST | `/api/invites/{token}/accept` | Creates a profile and sets a cookie. |
| GET | `/feed.xml` | RSS output. |
| GET | `/api/admin/status` | State of the sources, queues, today's usage. Like all of `/api/admin/*` except `admins`, it needs the admin key or the cookie of an admin profile; a bearer token is not enough. |
| GET / POST | `/api/admin/invites` | Lists the invitations, or creates one: `{ "note", "email" }`, and with `email` it is also sent there. |
| POST | `/api/admin/invites/{token}/send` | Sends the invitation again. |
| DELETE | `/api/admin/invites/{token}` | Revokes the invitation and erases its address. |
| GET | `/api/admin/profiles` | Lists the readers, named by `adminId`. |
| DELETE | `/api/admin/profiles/{adminId}?revokeInvite=true` | Removes a reader, optionally revoking their invitation. An admin cannot be removed. |
| PUT | `/api/admin/admins` | `{ "accessKey", "isAdmin" }` makes a profile an admin or clears it (only with the admin key). |
| POST | `/mcp` | MCP server (phase 5). |

DTOs are classes, not records, because of the OpenAPI client generator.

## 7. Web / PWA

React + Vite + Tailwind, an installable PWA with an offline cache of the last loaded digest. On the first run on a phone a dialog offers installing; after it is dismissed, the offer stays at the end of the overview and in settings. When a newer version of the app has been downloaded, a bar at the top of every page offers to switch to it.

Screens:

1. **Digest**: today's events in sections by category, in the reader's order, as cards (neutral title, one sentence, verification label, number of sources, scores with pictograms). On cards that have topics, a swipe to the left or a button asks for more or less of them. A swipe to the right marks the event as read, or returns a read one among the unread. An action moves at most 6 topics, the ones carried by the most articles, and never places.
2. **Event detail**: scores with pictograms, summary, context, claims with their status, what is not known, a list of source articles with the original headlines, and keywords with pictograms at the end. Buttons above the title mark the event as read, which goes on to the next one, and step to the previous and next event of the overview it was opened from.
3. **Settings**: a slider for the minimum significance, the maximum sensationalism, weighting or switching off individual categories, the order of categories, the e-mail and hour of the digest. The section "Co se přehled naučil" lists the learned topics and lets the reader forget them.

The list is finite on purpose. No endless scrolling and no notification for every new story.

## 8. Infrastructure and operations

- **Resource group** `rg-calmnews`: its own B1 plan, Web App for Containers (Linux, Always On), PostgreSQL, Container Registry, Key Vault, Application Insights, Azure Communication Services for e-mail.
- **Database**: its own PostgreSQL Flexible Server B1ms with the `vector` extension. Without an HNSW index: the search covers only the last 72 hours, which is a few thousand rows, and an exact search there is fast and misses nothing.
- **Secrets** only in Key Vault (`ConnectionStrings--Default`, `Anthropic--ApiKey`, `OpenAI--ApiKey`, `Email--ConnectionString`, `Admin--Key`). The application reads them through a managed identity.
- **Image**: Azure Container Registry. The application pulls from it through a managed identity, so no password is needed.
- **CI/CD** (GitHub Actions): on a PR, build, tests, lint. On `main`, build of the image and deployment. Login to Azure through OIDC, without stored passwords.
- **Migrations** are applied when the application starts. There is one instance, so there is no risk of concurrency.
- **IaC**: Bicep in `infra/`, the resource group is deployed with one command.
- **Monitoring**: a health endpoint, an alert for "no new article for 2 hours", for a failing source and for 80% of the daily review budget.

[operations.md](operations.md) describes how to operate it.

## 9. Models and costs

Prices per million tokens (input / output) as of December 2026: Haiku 5.5 0.10 / 0.50 USD, Sonnet 5.6 2 / 10 USD, Opus 5.6 4 / 20 USD.

Assumptions of the estimate: 1,200 articles a day, triage with about 1,900 input and 500 output tokens per article, 25 reviews a day with about 30,000 input and 2,000 output tokens each. The usage of a review with search is the biggest unknown, and the price of the searches themselves is not in the estimate.

| Step | Model | Estimate per month |
|---|---|---|
| Triage | Haiku 5.5 | ~15 USD |
| Triage | Opus 5.6 | ~630 USD |
| Review | Sonnet 5.6 | ~60 USD |
| Review | Opus 5.6 | ~120 USD |
| Embedding | text-embedding-3-small | under 1 USD |

Proposed defaults: triage on Haiku 5.5, review on Opus 5.6. Phase 0 will measure the real usage and the quality of both review variants, and the decision will follow from that. Opus 5.6 requires the organisation to allow 30-day data retention.

Safeguards against a surprise on the invoice: a daily ceiling on reviews, `max_uses` for search (default 5 per review), usage recorded in `llm_usage`, and an alert.

### Measured on 2027-01-01

Triage of 369 articles and 15 reviews by each model over the same events:

| Step | Model | Tokens (input / output) | Price per item | Per month |
|---|---|---|---|---|
| Triage | Haiku 5.5 | 2,970 / 470 | 0.0005 USD | ~20 USD at 1,200 articles a day |
| Review | Opus 5.6 | 58,760 / 3,306, 3.9 searches | 0.34 USD | ~255 USD at 25 a day, **~102 USD at 10 a day** |
| Review | Sonnet 5.6 | 78,470 / 3,955, 3.7 searches | 0.23 USD | ~175 USD at 25 a day, ~70 USD at 10 a day |

Reviews are about twice as expensive as estimated, mainly because of the texts from the search. That is why the default ceiling is **10 reviews a day** instead of 25: it keeps the costs at the original estimate. The digest can have more events than that, and the least significant ones then stay unverified. The model stays Opus 5.6. Which variant is more accurate will only be known once the golden set is labelled by hand.

Ways to lower the costs further if needed: the Batch API for triage (half the price, a delay of up to an hour), several articles in one triage call, a higher review threshold.

## 10. Quality evaluation

Without measuring there is no way to tell whether a change of a prompt helped. So a small golden set is created in `eval/`:

- 200 articles from one day with significance (low / medium / high), the main category and a sensationalism flag entered by hand,
- 60 pairs of articles labelled "same event" / "different event" for setting the deduplication thresholds,
- 15 events with an expected review verdict written by hand.

`CalmNews.Eval` goes through the set and prints the agreement. It is run by hand before every change of a prompt or model, not in CI, because it costs money.

Target values: agreement on the significance band ≥ 80%, main category ≥ 90%, deduplication precision ≥ 95% at recall ≥ 85%.

## 11. Phases

Every phase ends with something that can be run and checked.

### Phase 0: prototype and measurements

1. Skeleton of the solution, `CalmNews.Eval`, an RSS client with tests on saved samples of feeds.
2. Downloading one day from all sources into a file.
3. The triage prompt and structured output, a run over the downloaded day.
4. Labelling the golden set by hand (200 articles, 60 pairs). This is work for a person, about 2 hours.
5. Embedding and setting `T_high` / `T_low` by the pairs.
6. The review prompt, a run over 15 events on both Sonnet 5.6 and Opus 5.6, usage measured.

Done when: there is a table of agreement with the golden set, the target values of chapter 10 are met or it is clear why not, and chapter 9 has real numbers instead of estimates.

### Phase 1: the pipeline without review

1. Database, migrations, the source entity with the seed from chapter 12.
2. Jobs for ingest, embedding, clustering, triage and retention in Hangfire.
3. `/api/admin/status`, logging, `llm_usage`.
4. Infrastructure in Bicep, CI/CD, deployment.
5. A daily digest by e-mail for one hard-coded profile.

Done when: the application runs for 7 days without intervention, a digest arrives every day and it contains no duplicate event.

### Phase 2: review

1. Downloading full texts while respecting `robots.txt`.
2. The review job with search, verification of `sources[]`, handling of `pause_turn`.
3. The daily ceiling, repeated reviews, a budget alert.
4. The verdict and claims in the e-mail digest.

Done when: every event in the digest has a verification label and at least one verified link, and the daily costs stay under the ceiling.

### Phase 3: web and profiles

1. API for events and the profile, invitations.
2. PWA: digest, detail, settings.
3. The e-mail digest by profile, RSS output.

Done when: a second person sets their own thresholds through an invitation and gets a different digest than I do.

### Phase 4: tuning

Merging of clusters, adjusting the weights of sources by experience, feedback "this does not interest me / this was missing" as a basis for extending the golden set.

### Phase 5: MCP server

The tools `search_events`, `get_event`, `top_events` over the existing API, access with the same token as the profile.

## 12. Sources

Verified on 2027-01-01. The volume was measured on a public holiday and will be higher on a normal day. The total is about 550 articles a day, so the plan counts on 1,000–1,500.

| Source | Feed | Items/day (measured) | Lead (characters) |
|---|---|---|---|
| ČT24 | `https://ct24.ceskatelevize.cz/rss` | ~24 | ~410 |
| iROZHLAS | `https://www.irozhlas.cz/rss/irozhlas` | ~109 | ~350 |
| Seznam Zprávy | `https://www.seznamzpravy.cz/rss` | ~28 | ~185 |
| Novinky.cz | `https://www.novinky.cz/rss` | ~64 | ~290 |
| iDNES.cz | `https://servis.idnes.cz/rss.aspx?c=zpravodaj` | ~45 | ~200 |
| Lidovky.cz | `https://servis.lidovky.cz/rss.aspx` | ~28 | ~190 |
| Deník N | `https://denikn.cz/feed/` | ~13 | ~220 |
| Hospodářské noviny | `https://hn.cz/?m=rss` | ~19 | ~250 |
| E15 | `https://www.e15.cz/rss` | ~19 | ~310 |
| Deník.cz | `https://www.denik.cz/rss/zpravy.html` | ~60 | ~320 |
| České noviny (ČTK) | `https://www.ceskenoviny.cz/sluzby/rss/zpravy.php` | ~50 | ~200 |
| Forum24 | `https://www.forum24.cz/feed` | ~35 | ~1,600 |
| Echo24 | `https://echo24.cz/rss/s/homepage` | ~23 | ~350 |
| Respekt | `https://www.respekt.cz/api/rss` | ~13 | ~145 |
| BBC World | `https://feeds.bbci.co.uk/news/world/rss.xml` | ~17 | ~110 |
| The Guardian World | `https://www.theguardian.com/world/rss` | ~11 | ~580 |

Not working or to be checked: Aktuálně.cz (`https://www.aktualne.cz/rss/` returns items half a year old), Reuters (offers no public RSS), Politico Europe (the feed could not be parsed).

The choice of sources and their credibility weights are an editorial decision for a person to make. The list above is a technically verified starting point, not a recommendation.

## 13. Risks

| Risk | Impact | Measure |
|---|---|---|
| A review marks true news as disputed, or the other way round. | Loss of trust in the whole digest. | Labels instead of percentages, visible sources for every claim, the `confidence` field, the golden set. |
| The negativity filter hides important bad news. | The reader does not learn about something essential. | Significance has priority: an event above the significance threshold passes regardless of negativity. |
| A publisher changes or cancels a feed. | The source silently drops out. | `last_error`, an alert, a status page. |
| Copyright in public operation. | A legal dispute. | Our own summaries and links, no full texts, access by invitation only. A public launch only after legal consultation. |
| The text of an article contains instructions for the model. | A manipulated score or summary. | The content is separated as data in the prompt, the output is structured, and the model has no tool with side effects. |
| The costs of reviews shoot up. | A higher bill. | A daily ceiling, `max_uses`, an alert at 80%. |
| A shared database server. | The load of calm-news slows Heblo down. | A limited connection pool, small batches, retention. In case of trouble, a move to its own server. |

## 14. Open questions

1. **Model for review**: for now Opus 5.6 with a ceiling of 10 reviews a day. Labelling the golden set will decide for good (chapter 9).
2. **Hosting**: decided, its own B1 plan. Heblo's plan has memory at 80% on average.
3. **Sources**: is the list in chapter 12 the right starting selection? Should regional or specialist sites be added?
4. **Language of the digest** for foreign news: translate summaries into Czech (the plan counts on it), or keep the original?
5. **E-mail**: is Azure Communication Services enough, or should the provider already used by Heblo be used?
