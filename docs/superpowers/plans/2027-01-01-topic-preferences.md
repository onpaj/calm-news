# Topic Preferences Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** A reader chooses "Více takových" or "Méně takových" on an event; the keywords of that event move one small level in the reader's profile, and every list of events is filtered and ordered with those levels.

**Architecture:** A new table `topic_preferences` holds one whole-number level (−6…+6) per (profile, keyword). A pure piece in Core turns an event's keywords and the reader's levels into a topic factor (0.70–1.30) that multiplies significance inside `Thresholds.Accepts`; events of significance 6.5 or more ignore a factor below 1. `EventQuery` applies the factor to what is shown and to the order, so the web, the e-mail digest, RSS and MCP agree. The web gets the two actions behind a button and behind a swipe right, and a Settings section that lists and forgets what was learned.

**Tech Stack:** .NET 10 minimal API, EF Core + PostgreSQL (snake_case naming), xUnit v3 with Testcontainers; React 19, Tailwind 4, Vitest + Testing Library, Playwright.

**Spec:** `docs/superpowers/specs/2027-01-01-topic-preferences-design.md`

## Global Constraints

- Code, comments, commit messages and docs are English. Texts shown to readers are Czech, exactly as written in this plan.
- No new npm or NuGet packages. No change to triage, its prompt, or anything that costs model calls.
- Named constants, with these values: `MaxLevel = 6`, `StepWeight = 0.05`, `MaxTopicsPerEvent = 6`; the line for important events is the existing `ImportantFrom = 6.5`.
- Keywords of kind `place` never take part: not in what an action moves, not in an event's topic level.
- Category weights are never changed by an action.
- Web state is never mutated in place; build new objects and arrays.
- `dotnet format --verify-no-changes` and `npm run build` (runs `tsc`) must pass; CI runs both.
- Backend tests need Docker running (`dotnet test` from the repository root). Web tests: `npm test` in `web/`.
- Commit format: `<type>: <description>`, no attribution lines.

## Order of work and the gate in the middle

Two other features are being built on the branches `feature/read-events` and `feature/category-sections` (designs and plans beside this one in `docs/superpowers/`). Tasks 1–3 do not need them and are done first, on a branch from `main`. Tasks 5–8 change code those features rewrite (`EventQuery`, the list endpoint, `Overview.tsx`, the swipe component) and are written against their merged result.

**Task 4 is the gate.** Do not start Task 5 on a `main` that lacks either feature; stop and report instead.

Tasks 5–8 name types and files of those features as their plans describe them (`ListedEventDto`, `FindSectionsAsync`, `EventItem.tsx`, `SwipeLeft.tsx`). If what landed differs, follow what landed and keep the behaviour and the tests of this plan.

## Review Focus

1. Two devices act on the same event at the same moment: both steps count. → Task 2, `Actions_at_the_same_moment_all_count`.
2. A reader keeps tapping "less" past the limit: the level stays at −6 and nothing fails. → Task 2, `Levels_stop_at_the_limits`.
3. Saving Settings after an action: the levels are still there. → Task 2, `Saving_the_profile_keeps_what_was_learned`.
4. An event whose only keywords are places: the action changes nothing and the web offers neither the button nor the swipe. → Task 2, `Places_are_never_learned`; Task 6, `event without topics offers no actions`.
5. A keyword with a space, diacritics or `&` is forgotten from Settings: the right row is deleted. → Task 2, `Reader_sees_and_forgets_what_was_learned`; Task 3, `settings list learned topics and forget one`.

---

### Task 1: Topic factor and the decision (Core)

**Files:**
- Create: `src/CalmNews.Core/Profiles/TopicPreferences.cs`
- Modify: `src/CalmNews.Core/Profiles/Thresholds.cs`
- Test: `tests/CalmNews.Tests/Profiles/TopicPreferencesTests.cs` (new), `tests/CalmNews.Tests/Profiles/ThresholdsTests.cs`

**Interfaces:**
- Produces:

```csharp
namespace CalmNews.Core.Profiles;

/// <param name="Articles">How many articles of the event carry the keyword.</param>
public record EventKeyword(string Keyword, int Articles);

public record TopicLevel(string Keyword, int Level);

public static class TopicPreferences
{
    public const int MaxLevel = 6;
    public const double StepWeight = 0.05;
    public const int MaxTopicsPerEvent = 6;

    /// <summary>The keywords an action moves: carried by the most articles first, ties by ordinal order of the keyword.</summary>
    public static IReadOnlyList<string> Topics(IEnumerable<EventKeyword> keywords);

    /// <summary>The highest level above 0 plus the lowest below 0, over the keywords the reader has a level for; 0 when there is none.</summary>
    public static double Level(IEnumerable<string> keywords, IReadOnlyDictionary<string, int> levels);

    /// <summary>1 + StepWeight × level; a factor below 1 counts as 1 from Thresholds.ImportantFrom up.</summary>
    public static double Factor(double level, double significance);

    /// <summary>What lists are ordered by, highest first: important events by significance alone, then all others by significance × Factor.</summary>
    public static double Rank(double significance, double level);
}
```

- `Level` returns `max(0, highest level) + min(0, lowest level)`, so it stays within ±6 and no action moves it against what the reader asked.
- `Rank` returns the significance itself for an event of `Thresholds.ImportantFrom` or more, and `significance × Factor(level, significance)` minus a constant larger than the highest possible product (10 × 1.3 = 13) for any other event, so one number orders the list, topic levels never reorder important events, minor events keep their order by the product and none reaches an important one.
- `EventFacts` gains a last positional parameter `double TopicLevel = 0`.
- `Thresholds.ImportantFrom` becomes `public const`.
- `Thresholds.Accepts` compares `facts.Significance * weight * TopicPreferences.Factor(facts.TopicLevel, facts.Significance)` with `MinSignificance`; everything else in it is unchanged.

- [ ] **Step 1: Write the failing tests.**

`TopicPreferencesTests.cs`:

```csharp
[Fact]
public void Level_is_the_highest_wish_for_more_plus_the_lowest_wish_for_less()
{
    var levels = new Dictionary<string, int> { ["hokej"] = -2, ["sparta praha"] = -4, ["nhl"] = 1, ["olympiáda"] = 3 };

    Assert.Equal(-1, TopicPreferences.Level(["hokej", "sparta praha", "nhl", "olympiáda", "přestup"], levels));
    Assert.Equal(3, TopicPreferences.Level(["nhl", "olympiáda"], levels));
    Assert.Equal(-4, TopicPreferences.Level(["hokej", "sparta praha", "přestup"], levels));
    Assert.Equal(0, TopicPreferences.Level(["rozpočet"], levels));
    Assert.Equal(0, TopicPreferences.Level([], levels));
}

[Theory]
[InlineData(1)]
[InlineData(-1)]
public void An_action_never_moves_the_level_of_an_event_against_the_reader(int step)
{
    const int Combinations = 20_000;
    string[] keywords = ["a", "b", "c", "d", "e", "f", "g", "h"];
    var random = new Random(1);   // a fixed seed, so that every run checks the same combinations

    for (var i = 0; i < Combinations; i++)
    {
        string[] carried = keywords[..random.Next(1, keywords.Length + 1)];
        var before = carried.Where(_ => random.Next(2) == 0)
            .ToDictionary(k => k, _ => random.Next(-TopicPreferences.MaxLevel, TopicPreferences.MaxLevel + 1));
        string[] moved = carried[..random.Next(1, Math.Min(carried.Length, TopicPreferences.MaxTopicsPerEvent) + 1)];

        var change = TopicPreferences.Level(carried, Move(before, moved, step)) - TopicPreferences.Level(carried, before);

        Assert.True(change * step >= 0, $"{string.Join(", ", before)}; moved {string.Join(", ", moved)} by {step}: level changed by {change}");
    }
}

/// <summary>The levels after an action, as they are stored: within the limits and without those that returned to 0.</summary>
private static Dictionary<string, int> Move(Dictionary<string, int> levels, string[] moved, int step) =>
    levels.Keys.Union(moved)
        .Select(k => (Keyword: k, Level: levels.GetValueOrDefault(k) + (moved.Contains(k) ? step : 0)))
        .Where(x => x.Level != 0)
        .ToDictionary(x => x.Keyword, x => Math.Clamp(x.Level, -TopicPreferences.MaxLevel, TopicPreferences.MaxLevel));

[Theory]
[InlineData(-6, 5, 0.7)]
[InlineData(6, 5, 1.3)]
[InlineData(-1, 6.4, 0.95)]
[InlineData(-6, 6.5, 1)]
[InlineData(6, 6.5, 1.3)]
public void Factor_moves_five_percent_a_level_and_spares_important_events(double level, double significance, double expected) =>
    Assert.Equal(expected, TopicPreferences.Factor(level, significance), 6);

[Fact]
public void Rank_lifts_and_lowers_events_but_keeps_important_ones_ahead()
{
    Assert.True(TopicPreferences.Rank(5.8, 2) > TopicPreferences.Rank(6, 0));      // 6.38 > 6
    Assert.True(TopicPreferences.Rank(6.6, 0) > TopicPreferences.Rank(6.4, 6));    // 8.32 is held under 6.5
    Assert.Equal(7, TopicPreferences.Rank(7, -6), 6);                              // not lowered
}

[Theory]
[InlineData(-6)]
[InlineData(0)]
[InlineData(6)]
public void Rank_orders_important_events_by_significance_alone(double level)
{
    Assert.Equal(6.5, TopicPreferences.Rank(6.5, level), 6);
    Assert.Equal(8, TopicPreferences.Rank(8, level), 6);
    Assert.True(TopicPreferences.Rank(8, 0) > TopicPreferences.Rank(6.5, level));
    Assert.True(TopicPreferences.Rank(7, 0) > TopicPreferences.Rank(6.6, level));
}

[Fact]
public void An_action_moves_the_six_keywords_carried_by_the_most_articles()
{
    // eight keywords: "a" in 1 article, "b".."h" in 2, "i" in 3
    // expected: ["i", "b", "c", "d", "e", "f"]
}
```

`ThresholdsTests.cs` (extend the `Event` helper with `double topicLevel = 0`, passed as the new parameter):

```csharp
[Fact]
public void Topic_level_raises_or_lowers_the_bar_a_little()
{
    var thresholds = new Thresholds { MinSignificance = 5 };

    Assert.False(thresholds.Accepts(Event(5.2, topicLevel: -1)));
    Assert.True(thresholds.Accepts(Event(5.3, topicLevel: -1)));
    Assert.False(thresholds.Accepts(Event(3.8, topicLevel: 6)));
    Assert.True(thresholds.Accepts(Event(3.9, topicLevel: 6)));
}

[Fact]
public void Important_news_is_shown_whatever_the_topic_level()
{
    var thresholds = new Thresholds { MinSignificance = 5, Categories = new() { ["sport"] = 0 } };

    Assert.False(thresholds.Accepts(Event(6.4, topicLevel: -6)));
    Assert.True(thresholds.Accepts(Event(6.5, topicLevel: -6)));
    Assert.False(thresholds.Accepts(Event(9, main: "sport", topicLevel: 6)));
}
```

- [ ] **Step 2: Run** `dotnet test --filter "FullyQualifiedName~Profiles"` → the new tests FAIL (do not compile).
- [ ] **Step 3: Implement** the interfaces above.
- [ ] **Step 4: Run** the same command → PASS; then `dotnet format --verify-no-changes`.
- [ ] **Step 5: Commit** — `feat: turn a reader's topic levels into a factor on significance`

---

### Task 2: Stored levels, the action and the profile's topics (API)

**Files:**
- Modify: `src/CalmNews.Infrastructure/Data/Entities.cs` (new class after `Invite`), `src/CalmNews.Infrastructure/Data/CalmDbContext.cs`
- Create: `src/CalmNews.Infrastructure/Data/Migrations/*_TopicPreferences.cs` (generated)
- Create: `src/CalmNews.Infrastructure/Pipeline/TopicStore.cs`
- Modify: `src/CalmNews.Infrastructure/ServiceRegistration.cs` (scoped `TopicStore`, beside `EventQuery`)
- Modify: `src/CalmNews.Api/Dtos.cs`, `src/CalmNews.Api/Endpoints/EventEndpoints.cs`, `src/CalmNews.Api/Endpoints/ProfileEndpoints.cs`
- Modify: `tests/CalmNews.Tests/TestData.cs`, `tests/CalmNews.Tests/Integration/TestApp.cs`
- Test: `tests/CalmNews.Tests/Integration/ApiTests.cs`

**Interfaces:**
- Consumes: `EventKeyword`, `TopicLevel`, `TopicPreferences` from Task 1.
- Produces:
  - `public class TopicPreference { Guid ProfileId; required string Keyword; int Level; DateTimeOffset UpdatedAt; }`, `DbSet<TopicPreference> CalmDbContext.TopicPreferences`, table `topic_preferences`, primary key `(ProfileId, Keyword)`, foreign key to `Profile` with `OnDelete(DeleteBehavior.Cascade)` and no navigation property. No link to articles or events.
  - `TopicStore(CalmDbContext db)`:

```csharp
/// <summary>Keywords of each event that are not places, with the number of its articles that carry them. Events without any are missing.</summary>
public Task<IReadOnlyDictionary<long, IReadOnlyList<EventKeyword>>> KeywordsAsync(IReadOnlyCollection<long> clusterIds, CancellationToken ct);

public Task<IReadOnlyDictionary<string, int>> LevelsAsync(Guid profileId, CancellationToken ct);

/// <summary>Moves the event's topics by <paramref name="delta"/> and returns them with their new levels; null when there is no such shown event.</summary>
public Task<IReadOnlyList<TopicLevel>?> MoveAsync(Guid profileId, long clusterId, int delta, DateTimeOffset now, CancellationToken ct);

/// <summary>Forgets one keyword, or all of them when it is null.</summary>
public Task ForgetAsync(Guid profileId, string? keyword, CancellationToken ct);
```

  - `public class PreferenceDto { public string Direction { get; set; } = ""; }`
  - `POST /api/events/{id:long}/preference` (body `PreferenceDto`, `"more"` → +1, `"less"` → −1) → 200 with `TopicLevel[]` for the event's topics, including those now at 0; 404 for an event that is unknown or has no significance yet; 400 `Neznámý směr.` for any other direction. An event without topics → 200 with `[]`. Inside the `/api/events` group.
  - `GET /api/profile/topics` → `TopicLevel[]`, strongest level first (by absolute value), then by keyword. `DELETE /api/profile/topics?keyword=…` → 204, also when there was none; without `keyword` it forgets all. Both with `Access.RequireProfile`.
  - `World.Publish(..., (string Keyword, string Kind)[]? keywords = null)` and `TestData.TriageJson(..., (string Keyword, string Kind)[]? keywords = null)`; without it the keyword stays `rozpočet` / `topic` as today.

**Behaviour the signatures do not determine:**
- `MoveAsync` changes all levels in one SQL statement (`INSERT … SELECT unnest(…) … ON CONFLICT (profile_id, keyword) DO UPDATE SET level = GREATEST(-6, LEAST(6, topic_preferences.level + excluded.level))`, with the limits taken from `TopicPreferences.MaxLevel`), then deletes the profile's rows whose level is 0. No read-then-write in C#.
- The topics come from `TopicPreferences.Topics(KeywordsAsync(...))`.

- [ ] **Step 1: Write the failing tests** in `ApiTests.cs`, with the existing `ReaderAsync`, `PublishAsync`, `GetAsync` helpers. Add `private static Task<HttpResponseMessage> PreferAsync(HttpClient client, long id, string direction) => client.PostAsJsonAsync($"/api/events/{id}/preference", new { direction }, Ct);` and a helper that returns the id of the first listed event.

```csharp
[Fact]
public async Task More_and_less_move_the_levels_of_the_events_topics()
{
    // PublishAsync; reader; less, less → second answer is [{ keyword: "rozpočet", level: -2 }]
    // table holds one row: the reader's id, "rozpočet", -2, UpdatedAt == _app.World.Now
    // more, more → answer level 0, table empty
}

[Fact]
public async Task Levels_stop_at_the_limits()
{
    // eight times less → every answer is 200, the row has level -6
}

[Fact]
public async Task Actions_at_the_same_moment_all_count()
{
    // Task.WhenAll of four less → all 200, the row has level -4
}

[Fact]
public async Task Unknown_event_or_direction_is_refused()
{
    // less on id 999999 → 404; "sideways" and "" on a real id → 400; table empty
}

[Fact]
public async Task Places_are_never_learned()
{
    // Publish one event with keywords [("Praha", "place"), ("doprava", "topic")] and one with [("Brno", "place")]
    // less on the first → [{ "doprava", -1 }]; less on the second → 200 and []; the table holds only "doprava"
}

[Fact]
public async Task Reader_sees_and_forgets_what_was_learned()
{
    // event A keywords [("sparta praha", "org"), ("hokej", "topic")], event B [("daně & odvody", "topic")]
    // less twice on A, more once on B
    // GET /api/profile/topics → hokej -2, sparta praha -2, daně & odvody 1 (in this order)
    // DELETE ?keyword=daně%20%26%20odvody → 204; GET → two rows. DELETE again → 204.
    // DELETE without keyword → 204; GET → []
}

[Fact]
public async Task Saving_the_profile_keeps_what_was_learned()
{
    // less; PUT /api/profile with Profile(min: 4); GET /api/profile/topics still has rozpočet -1
}

[Fact]
public async Task Preferences_belong_to_one_reader_and_go_with_the_profile()
{
    // two readers; the first does less; the second's GET /api/profile/topics is []
    // the first deletes the profile → the table is empty
}
```

- [ ] **Step 2: Run** `dotnet test --filter "FullyQualifiedName~ApiTests"` → the new tests FAIL.
- [ ] **Step 3: Add the entity and the mapping, then generate the migration.**

Run: `dotnet tool restore && dotnet ef migrations add TopicPreferences --project src/CalmNews.Infrastructure`
Expected: a migration that creates `topic_preferences` with the composite key and one cascading foreign key, and nothing else.

- [ ] **Step 4: Implement** `TopicStore`, the endpoints and the test helpers.
- [ ] **Step 5: Run** `dotnet test` (all) → PASS; `dotnet format --verify-no-changes`.
- [ ] **Step 6: Commit** — `feat: let a reader ask for more or less of an event's topics`

---

### Task 3: Settings — what the overview has learned (web)

**Files:**
- Modify: `web/src/api.ts`
- Create: `web/src/pages/LearnedTopics.tsx`
- Modify: `web/src/pages/Settings.tsx`, `web/src/pages/settingsHelp.tsx`
- Test: `web/src/App.test.tsx`

**Interfaces:**
- Consumes: the three profile-topic calls of Task 2.
- Produces:
  - `export interface TopicLevel { keyword: string; level: number }`
  - `api.topics(): Promise<TopicLevel[]>`; `api.forgetTopic(keyword: string): Promise<void>` → `DELETE /api/profile/topics?keyword=<encodeURIComponent(keyword)>`; `api.forgetAllTopics(): Promise<void>` → `DELETE /api/profile/topics`.
  - `LearnedTopics()` — loads its own data with `useLoad`; rendered in `SettingsForm` after the "Kategorie" fieldset, inside an `ExplainedFieldset` (export it from `Settings.tsx` or move it to a shared file) titled `Co se přehled naučil` with `LEARNED_HELP`.

**Behaviour to build:**
- Two lists with the headings `Více` (levels above 0) and `Méně` (below 0), in the order the server returns. A list with no rows is left out with its heading.
- A row: the keyword, the level as six marks of which `|level|` are filled, with the accessible name `stupeň <n> ze 6`, and a button `Zapomenout` whose accessible name is `Zapomenout <keyword>`. All buttons here are `type="button"`; the section acts at once and is not part of "Uložit nastavení".
- Forgetting removes the row at once. If the server refuses, the row comes back and an element with `role="alert"` says `Nepodařilo se to uložit. Zkus to znovu.`
- Under the lists `Zapomenout vše`; clicking it replaces it with the text `Přehled zapomene všechna témata. ` and the button `Opravdu zapomenout vše`.
- Nothing learned (also after forgetting the last one): one paragraph, `Zatím nic. V přehledu u události zvol „Více takových“ nebo „Méně takových“ a přehled se podle toho příště upraví.`
- Loading failed: `Naučená témata se nepodařilo načíst.` in place of the lists. The rest of Settings works as before.
- `LEARNED_HELP`, four paragraphs:
  - `Témata, která přehled zná z tvých voleb „Více takových“ a „Méně takových“ u událostí.`
  - `Každá volba posune témata události o jeden stupeň, nejvýš o šest na každou stranu. Šest stupňů působí stejně jako Méně nebo Více u kategorie.`
  - `Méně: událost s tím tématem musí být významnější, aby se ukázala. Události s významností od 6,5 tahle volba neskryje.`
  - `Více: ukážou se i méně významné události s tím tématem.`

- [ ] **Step 1: Write the failing tests** in `App.test.tsx`.

```tsx
const learned = [{ keyword: 'daně & odvody', level: -3 }, { keyword: 'hokej', level: 2 }]

test('settings list learned topics and forget one', async () => {
  const fetchMock = open('/nastaveni', {
    'GET /api/profile': [200, profile],
    'GET /api/profile/topics': [200, learned],
    'DELETE /api/profile/topics?keyword=dan%C4%9B%20%26%20odvody': [204, null],
  })
  await userEvent.click(await screen.findByRole('button', { name: 'Zapomenout daně & odvody' }))
  expect(screen.queryByText('daně & odvody')).toBeNull()
  expect(screen.getByText('hokej')).toBeTruthy()
  expect(screen.getByLabelText('stupeň 2 ze 6')).toBeTruthy()
  expect(screen.queryByRole('heading', { name: 'Méně' })).toBeNull()
  expect(fetchMock.mock.calls.at(-1)![1]!.method).toBe('DELETE')
})

test('a topic comes back when forgetting fails', async () => {
  // no DELETE route → 404; click 'Zapomenout hokej' → alert 'Nepodařilo se to uložit. Zkus to znovu.', 'hokej' still listed
})

test('forgetting everything asks first', async () => {
  // 'DELETE /api/profile/topics': [204, null]
  // click 'Zapomenout vše' → no DELETE yet; click 'Opravdu zapomenout vše' → text /Zatím nic/
})

test('settings explain how to teach the overview when nothing is learned', async () => {
  // 'GET /api/profile/topics': [200, []] → text /Zatím nic\. V přehledu u události zvol/
})
```

Check that the existing Settings tests, which have no route for `/api/profile/topics`, still pass unchanged.

- [ ] **Step 2: Run** `npm test` in `web/` → the new tests FAIL.
- [ ] **Step 3: Implement.**
- [ ] **Step 4: Run** `npm test` and `npm run build` → PASS.
- [ ] **Step 5: Commit** — `feat: show and forget learned topics in settings`

---

### Task 4: Gate — bring in read events and category sections

- [ ] **Step 1:** `git fetch origin` and look at `origin/main` and the local `main`. The gate is open when one of them has all of: `src/CalmNews.Core/Profiles/CategorySections.cs`, `web/src/components/SwipeLeft.tsx`, `web/src/components/EventItem.tsx`, `web/src/categoryOrder.ts`.
- [ ] **Step 2: If it is not open, stop here.** Report that Tasks 1–3 are done and committed, which of the four files are missing, and that Tasks 5–8 wait for both features to be merged. Do not merge the feature branches yourself and do not write Tasks 5–8 against `main` as it is.
- [ ] **Step 3: If it is open,** rebase this branch onto that `main`. Expected conflicts and how to settle them:
  - `TestApp.cs` / `TestData.cs`: `Publish` and `TriageJson` keep both new optional parameters, `category` first, `keywords` last.
  - `EventEndpoints.MapEvents`, `CalmDbContext`, `Entities.cs`, `Dtos.cs`: keep both sides.
  - The migrations: delete this branch's `*_TopicPreferences.cs`, its `.Designer.cs` and take `CalmDbContextModelSnapshot.cs` from `main`, then generate the migration again with the command of Task 2.
- [ ] **Step 4: Run** `dotnet test`, `dotnet format --verify-no-changes`, and `npm test` and `npm run build` in `web/` → PASS.

---

### Task 5: Lists follow the levels (API, digest, MCP)

**Files:**
- Modify: `src/CalmNews.Infrastructure/Pipeline/EventQuery.cs`, `src/CalmNews.Infrastructure/Pipeline/DigestStep.cs`
- Modify: `src/CalmNews.Api/Endpoints/EventEndpoints.cs`, `src/CalmNews.Api/McpTools.cs`, `src/CalmNews.Api/Dtos.cs`
- Test: `tests/CalmNews.Tests/Integration/TopicListTests.cs` (new; it shares `ApiCalls.cs` with `ApiTests.cs`), `tests/CalmNews.Tests/Integration/ApiTests.cs`, `tests/CalmNews.Tests/Integration/PipelineTests.cs`

**Interfaces:**
- Consumes: `TopicStore`, `TopicPreferences`, `EventFacts.TopicLevel`.
- Produces:
  - `EventFilter` gains a last parameter `IReadOnlyDictionary<string, int>? TopicLevels = null`.
  - `EventQuery` takes `TopicStore` in its constructor.
  - `ListedEventDto` gains `List<string> Topics` (the keywords an action would move, from `TopicPreferences.Topics`). `EventSummaryDto`, which MCP returns, does not change.

**Behaviour to build:**
- `FindAsync`: when `TopicLevels` has any entry, load the keywords of the candidate events with one `KeywordsAsync` call and give each event `TopicPreferences.Level(its keywords, TopicLevels)`; otherwise every level is 0 and no keywords are loaded. The level goes into `EventFacts`. After the thresholds and the category filter, order by `TopicPreferences.Rank(significance, level)` descending, then `LastArticleAt` descending, then apply the limit.
- Sections keep that order inside a category: nothing between `FindAsync` and `CategorySections.Group` may sort by plain significance again. A stored digest is rendered in the order its ids were stored.
- `ListAsync`, `DigestStep.CreateAsync` and `McpTools.FindAsync` pass `await topics.LevelsAsync(profile.Id, ct)` in the filter. `ListAsync` fills `Topics` from one `KeywordsAsync` call for the events it returns.
- RSS needs no change: it repeats the digests.

- [ ] **Step 1: Write the failing tests.** Significance of a single-source event equals the published number; the default bar is 5.

`TopicListTests.cs`:

```csharp
[Fact]
public async Task Less_of_a_topic_hides_its_minor_events_and_keeps_the_important_ones()
{
    // sport: "Přestup" 5.5 [("hokej","topic")], "Zlato" 8 [("hokej","topic")]; economy: "Rozpočet" 5.5 (default keyword)
    // less twice on Přestup (5.5 × 0.90 = 4.95)
    // GET /api/events → titles contain Zlato and Rozpočet, not Přestup
    // GET /api/events?q=Přestup → [] as well
}

[Fact]
public async Task More_of_a_topic_brings_in_events_under_the_bar()
{
    // sport: "Derby" 6 [("hokej","topic")], "Přípravný zápas" 4.5 [("hokej","topic")]
    // before: only Derby. more three times on Derby (4.5 × 1.15 = 5.175) → both
}

[Fact]
public async Task A_preferred_topic_comes_first_within_its_category()
{
    // sport: "Fotbal" 6 [("fotbal","topic")], "Hokej" 5.8 [("hokej","topic")]
    // before: Fotbal, Hokej. more twice on Hokej (5.8 × 1.10 = 6.38) → Hokej, Fotbal
    // the same order with ?category=sport
}

[Fact]
public async Task Lifted_minor_events_do_not_push_an_important_one_out_of_its_section()
{
    // sport: "Zlato" 6.6 [("hokej","topic")] and three events of 6.4 with [("fotbal","topic")]
    // insert the level ("fotbal", 6) for the reader → GET /api/events: the sport section is Zlato and two of the others
}

[Fact]
public async Task Less_of_an_event_with_new_topics_does_not_raise_it()
{
    // sport: "Přestup" 6.4 with "hokej" and five new keywords, "Fotbal" 5.6 [("fotbal","topic")]
    // insert the level ("hokej", -3): Fotbal, Přestup (6.4 × 0.85 = 5.44)
    // less on Přestup (6.4 × 0.80 = 5.12) → the same order
}

[Fact]
public async Task Lifted_important_events_do_not_overtake_a_more_important_one()
{
    // sport: "Zlato" 8 [("hokej","topic")] and three events of 6.5 with [("fotbal","topic")]
    // insert the level ("fotbal", 6) → the sport section has 3 events and Zlato is the first
}

[Fact]
public async Task Every_listed_event_names_the_topics_an_action_would_move()
{
    // event with [("Praha","place"), ("doprava","topic"), ("dopravní podnik","org")]
    // its "topics" is ["doprava", "dopravní podnik"]; an event with only a place has []
}
```

`PipelineTests.cs`:

```csharp
[Fact]
public async Task Digest_follows_what_the_reader_asked_for_less_of()
{
    // a profile with an e-mail; events as in the first test above; two TopicPreference rows are not needed —
    // insert one row ("hokej", -2) for the profile with ChangeAsync
    // run the digest → the e-mail has Zlato and Rozpočet, not Přestup
}
```

If `ApiTests.cs` has a test that lists events through MCP, add one assertion to it that an event hidden by a level is missing there too; if it has none, add `Mcp_lists_follow_the_levels` in the style of the nearest MCP test.

- [ ] **Step 2: Run** `dotnet test` → the new tests FAIL.
- [ ] **Step 3: Implement.**
- [ ] **Step 4: Run** `dotnet test` → PASS, including every test of the two merged features; `dotnet format --verify-no-changes`.
- [ ] **Step 5: Commit** — `feat: filter and order events by the reader's topic levels`

---

### Task 6: Overview — the two actions behind a button (web)

**Files:**
- Modify: `web/src/api.ts`
- Create: `web/src/components/TopicActions.tsx`
- Modify: `web/src/components/EventItem.tsx`
- Test: `web/src/App.test.tsx`

**Interfaces:**
- Consumes: `POST /api/events/{id}/preference`, `topics` on listed events.
- Produces:
  - `EventSummary` gains `topics: string[]` (add `topics: ['hokej', 'sparta praha']` to the `event` fixture).
  - `export type Direction = 'more' | 'less'`; `api.prefer(id: number, direction: Direction): Promise<TopicLevel[]>`.
  - `useTopicActions(event: EventSummary)` in `TopicActions.tsx` → `{ state, open, close, choose, undo }` where `state` is `{ step: 'idle' } | { step: 'menu' } | { step: 'done'; direction: Direction; keywords: string[] } | { step: 'failed' }`. Task 7 opens the same menu from the swipe, so the state lives in this hook, called once per item in `EventItem`.
  - `TopicActions({ actions })` renders what the state asks for, in the item's metadata line beside the read button.

**Behaviour to build:**
- `idle`: a text button `Více nebo méně takových` with `aria-expanded="false"`, above the stretched link like the read button.
- `menu`: the same button with `aria-expanded="true"`, followed by the buttons `Více takových` and `Méně takových`. Clicking the first button again closes the menu.
- Choosing calls `api.prefer`. On success → `done`: the text `Příště více: hokej, sparta praha.` or `Příště méně: …` (keywords from the answer, in its order) and a button `Zpět`. `Zpět` calls `api.prefer` with the opposite direction and returns to `idle`.
- On failure of either call → `failed`: an element with `role="alert"`, `Nepodařilo se to uložit. Zkus to znovu.`, and the `idle` button under it. Nothing is claimed.
- The list is not reloaded and the item stays where it is.
- An event with `topics.length === 0` renders none of this.

- [ ] **Step 1: Write the failing tests.**

```tsx
test('reader asks for less of an event and takes it back', async () => {
  const answer = [{ keyword: 'hokej', level: -1 }, { keyword: 'sparta praha', level: -1 }]
  const fetchMock = open('/', { 'GET /api/events': [200, [event]], 'POST /api/events/7/preference': [200, answer] })
  await userEvent.click(await screen.findByRole('button', { name: 'Více nebo méně takových' }))
  await userEvent.click(screen.getByRole('button', { name: 'Méně takových' }))
  expect(await screen.findByText('Příště méně: hokej, sparta praha.')).toBeTruthy()
  expect(JSON.parse(fetchMock.mock.calls.at(-1)![1]!.body as string)).toEqual({ direction: 'less' })
  expect(screen.getByRole('link', { name: event.title })).toBeTruthy()

  await userEvent.click(screen.getByRole('button', { name: 'Zpět' }))
  expect(await screen.findByRole('button', { name: 'Více nebo méně takových' })).toBeTruthy()
  expect(JSON.parse(fetchMock.mock.calls.at(-1)![1]!.body as string)).toEqual({ direction: 'more' })
  expect(screen.queryByText(/Příště/)).toBeNull()
})

test('nothing is claimed when the server refuses the action', async () => {
  // 'POST /api/events/7/preference': [500, null]; choose 'Více takových'
  // alert 'Nepodařilo se to uložit. Zkus to znovu.'; no text /Příště/; the button 'Více nebo méně takových' is back
})

test('event without topics offers no actions', async () => {
  // event with topics: [] → no button 'Více nebo méně takových'; the read button is still there
})
```

- [ ] **Step 2: Run** `npm test` in `web/` → the new tests FAIL.
- [ ] **Step 3: Implement.**
- [ ] **Step 4: Run** `npm test` and `npm run build` → PASS.
- [ ] **Step 5: Commit** — `feat: ask for more or less of an event on the overview`

---

### Task 7: Overview — swipe right opens the actions (web)

**Files:**
- Modify: `web/src/components/SwipeLeft.tsx` → rename to `web/src/components/Swipe.tsx` (component `Swipe`), `web/src/components/EventItem.tsx`
- Test: `web/src/App.test.tsx`

**Interfaces:**
- Consumes: `useTopicActions` of Task 6; the swipe component of the read-events feature and its test helper `drag`.
- Produces: `Swipe({ label, onSwipe, onOpenActions, actions, isActionsOpen, onCloseActions, children })` — the first two as in `SwipeLeft`; `onOpenActions?: () => void` is called when a right swipe is released past the commit distance; `actions?: ReactNode` is the content of the strip on the left, shown while `isActionsOpen`.

**Behaviour to build** (everything `SwipeLeft` does to the left stays as it is):
- A drag that locks as horizontal and goes right makes the content follow the finger, never further than the width of the strip. Touch and pen only.
- Release at `COMMIT_DISTANCE_PX` or more → `onOpenActions`, and the content rests beside the open strip. A shorter release and `pointercancel` return it.
- The strip holds the buttons `Více takových` and `Méně takových`, wired to `choose` of the item's `useTopicActions`; `EventItem` passes `isActionsOpen = state.step === 'menu'`, `onOpenActions = open`, `onCloseActions = close`. While the strip is open the button row of Task 6 does not render its own copies of the two buttons, so each exists once in the page.
- While open: a pointer down outside the strip, or a drag to the left, closes it. That left drag only closes; it does not mark the event as read.
- After choosing, the strip closes and the line of Task 6 shows.
- The click the browser sends after a drag is swallowed, as for the left swipe, so the detail never opens.
- Without `actions` (an event with no topics) a right drag does nothing.
- The strip is not reachable or announced while closed.

- [ ] **Step 1: Write the failing tests,** with the `drag(element, moves, pointerType)` helper the read-events tests added (pointer down at x 300, y 100).

```tsx
test('swipe right opens the actions and one of them is sent', async () => {
  const fetchMock = open('/', { 'GET /api/events': [200, [event]], 'POST /api/events/7/preference': [200, [{ keyword: 'hokej', level: 1 }]] })
  drag(await screen.findByRole('article'), [[320, 100], [420, 100]])
  await userEvent.click(await screen.findByRole('button', { name: 'Více takových' }))
  expect(await screen.findByText('Příště více: hokej.')).toBeTruthy()
  expect(fetchMock.mock.calls.filter(([, init]) => init?.method === 'PUT')).toEqual([])
})

test.each([
  ['short swipe right', [[320, 100], [360, 100]], 'touch'],
  ['vertical drag', [[305, 160], [310, 260]], 'touch'],
  ['mouse drag right', [[320, 100], [420, 100]], 'mouse'],
] as const)('%s opens nothing', async (_name, moves, pointerType) => {
  // after the drag there is no button 'Více takových'
})

test('swiping back closes the actions without marking the event read', async () => {
  // open with a right swipe, then drag [[280, 100], [180, 100]]
  // no button 'Více takových'; the link to the event is still listed; no PUT was sent
})

test('swipe right never opens the detail', async () => {
  // right swipe, then fireEvent.click on the article → the heading of the overview is still shown
})

test('event without topics does not swipe right', async () => {
  // topics: [] → a full right swipe shows no button 'Více takových'
})
```

The read-events tests of the left swipe must pass unchanged, including its case `swipe to the right`, which asserts that nothing is marked as read.

- [ ] **Step 2: Run** `npm test` in `web/` → the new tests FAIL.
- [ ] **Step 3: Implement.**
- [ ] **Step 4: Run** `npm test` and `npm run build` → PASS.
- [ ] **Step 5: Check by hand on a phone-sized touch emulation** (`npm run dev`, browser device toolbar): a right swipe opens the two actions, a left swipe on a closed item still marks as read, scrolling with a finger on an item works, a tap still opens the detail.
- [ ] **Step 6: Commit** — `feat: swipe an event right for more or less of it`

---

### Task 8: Documentation, the reader flow and the whole check

**Files:**
- Modify: `docs/implementation-plan.md`, `web/e2e/reader.spec.ts`

- [ ] **Step 1: `docs/implementation-plan.md`.** One row in the table of tables: `topic_preferences` — `profile_id`, `keyword`, `level`, `updated_at` — "What a reader asked to see more or less of, one level per keyword." Three rows in the API table: `POST /api/events/{id}/preference`, `GET /api/profile/topics`, `DELETE /api/profile/topics?keyword`. In the row of `GET /api/events`, add that each item carries `topics` and that the reader's topic levels change what is listed and its order. Where the document describes how thresholds are applied, add two sentences on the topic factor and the 6.5 rule.
- [ ] **Step 2: `reader.spec.ts`.** Inside the existing `if (await first.isVisible())` flow, before opening the detail: if the button `Více nebo méně takových` is there, click it, choose `Méně takových`, expect the text `/Příště méně:/`. After the Settings step, when that happened, expect the heading `Co se přehled naučil` and at least one `Zapomenout` button. Keep the checks for console errors and horizontal overflow.
- [ ] **Step 3: Run everything.** `dotnet format --verify-no-changes`, `dotnet test`, and in `web/`: `npm test`, `npm run build`, and `npm run e2e` the way `docs/operations.md` describes running it locally. All pass.
- [ ] **Step 4: Commit** — `docs: describe topic preferences`
