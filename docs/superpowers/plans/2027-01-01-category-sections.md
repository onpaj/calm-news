# Category Sections Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** The web overview and the e-mail digest show events in one section per category, up to 3 events each, in an order every reader sets in Settings.

**Architecture:** The order is a list of category keys inside the existing `Thresholds` record (the `thresholds` jsonb column). One pure function in Core groups already filtered events into sections. `EventQuery` exposes it for the API and the digest; the API still returns a flat array, ordered section by section, and the web starts a new section whenever `category` changes.

**Tech Stack:** .NET 10, ASP.NET Core minimal APIs, EF Core/Postgres, xUnit v3 + Testcontainers; React 19, TypeScript, Vite, Vitest + Testing Library, Playwright.

**Spec:** `docs/superpowers/specs/2027-01-01-category-sections-design.md`

## Global Constraints

- `TreatWarningsAsErrors` is on. CI runs `dotnet build -c Release`, `dotnet format --verify-no-changes --no-restore`, `dotnet test -c Release --no-build`, and in `web/`: `npm run build`, `npm test`. All must pass after every task. .NET tests need Docker.
- Tests first. Immutable records, no mutation of inputs. Functions under 50 lines. No swallowed errors. Match the surrounding style (primary constructors, sparse comments that explain why, test names as `Sentences_with_underscores`, Arrange-Act-Assert).
- Code, comments, documentation and commit messages in English. Texts readers see (web, e-mail, validation messages) and sample data in tests in Czech.
- No database migration. No new package.
- The cap is 3 events per category, as one named constant.
- Grouping adds no filter besides that cap: an event that passes the thresholds is dropped only for being 4th or later in its category.
- RSS, MCP, search results (`q`) and the `category` filter stay flat lists ordered as today.
- Hiding stays the weight 0 ("Skrýt"). No separate hide switch. No drag and drop.
- Commit format `<type>: <description>`, one commit per task. Work on a branch, not on `main`.

## Review Focus

1. A profile saved before this feature has no `categoryOrder` in its jsonb, and an old client sends a `PUT /api/profile` without it: both load and save, and behave as the default order (Tasks 1, 2).
2. An order that lists only some categories: the listed ones come first, the rest follow in the order of `TriageCategories.All`; nothing is lost (Task 1).
3. An event with no categories: it is in a last section with an empty key, titled "Ostatní" on the web and in the e-mail (Tasks 1, 3, 4).
4. A hidden category (weight 0) stays in the Settings list and can be moved, and has no section in the overview (Tasks 2, 5).
5. Moving the first category up or the last one down is not possible, and a move never drops or duplicates a key (Task 5).

---

### Task 1: Order in the profile, grouping and Czech labels (Core)

**Files:**
- Create: `src/CalmNews.Core/Profiles/CategorySections.cs`
- Modify: `src/CalmNews.Core/Profiles/Thresholds.cs`, `src/CalmNews.Core/Triage/TriageScore.cs`
- Test: `tests/CalmNews.Tests/Profiles/CategorySectionsTests.cs` (new), `tests/CalmNews.Tests/Profiles/ThresholdsTests.cs`

**Interfaces — produces:**

```csharp
// Thresholds.cs
public List<string> CategoryOrder { get; init; } = [];   // category keys, the reader's order; may be partial or empty

// CategorySections.cs
public record CategorySection<T>(string Category, IReadOnlyList<T> Events);

public static class CategorySections
{
    public const int MaxPerCategory = 3;

    /// Listed keys first, then the rest of TriageCategories.All in its own order.
    public static IReadOnlyList<string> FullOrder(IReadOnlyList<string> preferred);

    /// `events` come most significant first and keep that order inside a section.
    /// Sections follow FullOrder(order); a section with an empty key ("" or a key outside
    /// TriageCategories.All) is last. Empty sections are left out.
    public static IReadOnlyList<CategorySection<T>> Group<T>(
        IEnumerable<T> events, Func<T, string> mainCategory, IReadOnlyList<string> order, int perCategory = MaxPerCategory);
}

// TriageScore.cs, in TriageCategories
public static string Label(string category);   // Czech name; "Ostatní" for "" or an unknown key
```

`Label` uses the same Czech names as `web/src/labels.ts` (`CATEGORIES`), copied exactly.

- [ ] **Step 1: Write the failing tests**

`CategorySectionsTests.cs`, with events as `(string Category, double Significance)` tuples:

```csharp
[Fact] public void Sections_follow_the_readers_order_and_then_the_default_one()
// order ["sport", "economy"]; events of health, economy, sport
// → section keys: sport, economy, health

[Fact] public void A_section_keeps_only_its_most_significant_events()
// 4 economy events (9, 8, 7, 6) → one section with 9, 8, 7

[Fact] public void Event_without_a_category_is_in_the_last_section()
// events: ("", 9), ("sport", 5) → keys: sport, ""

[Fact] public void Categories_without_events_have_no_section()
// one sport event → exactly one section

[Fact] public void Full_order_lists_every_category_exactly_once()
// FullOrder(["sport"]) → starts with sport, has TriageCategories.All.Count distinct items
```

`ThresholdsTests.cs`:

```csharp
[Fact] public void Rejects_unknown_category_in_the_order() =>
    Assert.NotEmpty(new Thresholds { CategoryOrder = ["horoskopy"] }.Validate());

[Fact] public void Rejects_category_listed_twice_in_the_order() =>
    Assert.NotEmpty(new Thresholds { CategoryOrder = ["sport", "sport"] }.Validate());

[Fact] public void Accepts_a_partial_order() =>
    Assert.Empty(new Thresholds { CategoryOrder = ["sport", "economy"] }.Validate());

[Fact] public void Settings_saved_before_the_order_existed_have_the_default_order()
// JsonSerializer.Deserialize<Thresholds>("""{"MinSignificance":5,"Categories":{}}""", <the options CalmDbContext.Json uses>)
// → CategoryOrder is empty
```

And one test that `TriageCategories.Label` gives a non-empty name different from "Ostatní" for every key in `TriageCategories.All`, and "Ostatní" for `""`.

- [ ] **Step 2: Run and see them fail**

Run: `dotnet test --filter "FullyQualifiedName~CalmNews.Tests.Profiles"`
Expected: does not compile (`CategorySections` and `CategoryOrder` do not exist).

- [ ] **Step 3: Implement** the three interfaces above. New messages in `Validate()`: `Neznámá kategorie {key}.` (as today) and `Kategorie {key} je v pořadí víckrát.`

- [ ] **Step 4: Run and see them pass**

Run: `dotnet test --filter "FullyQualifiedName~CalmNews.Tests.Profiles"` → PASS. Then `dotnet format --verify-no-changes`.

- [ ] **Step 5: Commit** — `feat: keep a category order in the profile and group events by it`

---

### Task 2: Sectioned `GET /api/events`

**Files:**
- Modify: `src/CalmNews.Infrastructure/Pipeline/EventQuery.cs`, `src/CalmNews.Api/Endpoints/EventEndpoints.cs`
- Test: `tests/CalmNews.Tests/Integration/ApiTests.cs`; the fake world in `tests/CalmNews.Tests/Integration/TestApp.cs`

**Interfaces:**
- Consumes: `CategorySections.Group`, `CategorySection<T>`, `Thresholds.CategoryOrder` (Task 1).
- Produces, in `EventQuery`:

```csharp
/// Events that pass the filter and are not in `excluded`, as sections in the reader's order.
public async Task<IReadOnlyList<CategorySection<Cluster>>> FindSectionsAsync(
    EventFilter filter, IReadOnlySet<long> excluded, CancellationToken ct);

/// Groups events already chosen (for example a stored digest). Sorts them by significance first.
public static IReadOnlyList<CategorySection<Cluster>> Sections(
    IEnumerable<Cluster> events, IReadOnlyList<string> order, int perCategory = CategorySections.MaxPerCategory);
```

`FindSectionsAsync` calls the existing `FindAsync(filter, int.MaxValue, ct)`, so thresholds are applied in one place.

**Endpoint behaviour** (`ListAsync`): when `q` is blank and `category` is null, return the sections flattened in order, `Take(limit ?? MaxEvents)` with `limit` clamped as today. Otherwise exactly as today. The DTO does not change.

- [ ] **Step 1: Write the failing tests** in `ApiTests.cs`. `World.Publish` may have no way to choose the main category of the triage answer; if so, add an optional `category` parameter to it (default as today). Extend the local `Profile(...)` helper with `string[]? order = null` → `categoryOrder`.

```csharp
[Fact] public async Task Overview_is_grouped_by_category_in_the_readers_order()
// publish: 4 economy events (significance 9, 8, 7, 6), 1 sport event (5.5)
// reader saves order ["sport", "economy"]
// GET /api/events → categories in order: sport, economy, economy, economy; economy significances 9, 8, 7

[Fact] public async Task Hidden_category_has_no_section()
// same events, categories { sport = 0 } → only economy events

[Fact] public async Task Search_stays_one_list_by_significance()
// same events and order; GET /api/events?q=<word shared by all titles> → first item is the 9 economy event, all 5 returned

[Fact] public async Task Settings_without_an_order_are_saved_and_use_the_default_order()
// PUT /api/profile with thresholds lacking categoryOrder → 200; GET /api/profile → categoryOrder is []
// GET /api/events → economy section before sport (order of TriageCategories.All)
```

Add `Profile(order: ["x"])` and `Profile(order: ["sport", "sport"])` to the cases in `Invalid_settings_are_refused`.

- [ ] **Step 2: Run and see them fail**

Run: `dotnet test --filter "FullyQualifiedName~ApiTests"` → the new tests FAIL (flat order, 400 not returned).

- [ ] **Step 3: Implement** `FindSectionsAsync`, `Sections` and the endpoint branch.

- [ ] **Step 4: Run** `dotnet test --filter "FullyQualifiedName~ApiTests"` → PASS, including the existing `Two_readers_see_events_by_their_own_thresholds`.

- [ ] **Step 5: Commit** — `feat: return the overview as category sections`

---

### Task 3: Digest and e-mail by category

**Files:**
- Modify: `src/CalmNews.Infrastructure/Pipeline/DigestStep.cs`, `src/CalmNews.Infrastructure/Email/Email.cs`, `src/CalmNews.Infrastructure/Pipeline/EventQuery.cs` (remove `MaxDigestEvents` if nothing uses it any more; `EventEndpoints` used it as the default limit)
- Test: `tests/CalmNews.Tests/Integration/PipelineTests.cs`

**Interfaces:**
- Consumes: `EventQuery.FindSectionsAsync`, `EventQuery.Sections`, `TriageCategories.Label`.
- Produces: `DigestEmail.Render(DateOnly date, IReadOnlyList<CategorySection<Cluster>> sections)` replaces the overload taking a flat list.

**Behaviour:**
- `CreateAsync`: `ClusterIds` = the ids of `FindSectionsAsync(filter, seen, ct)` flattened in section order. No total cap.
- `DeliverAsync`: render `EventQuery.Sections(await events.ByIdsAsync(...), profile.Thresholds.CategoryOrder, int.MaxValue)`, so an event already stored in the digest is never dropped at sending time.
- `Render`: before each section's events, a heading with `TriageCategories.Label(section.Category)`. HTML: `<h2 style="margin:32px 0 0;font-size:13px;font-weight:normal;letter-spacing:.08em;text-transform:uppercase;color:#5d6b65">`; plain text: a blank line and the label in upper case. Items as today.
- The RSS feed reads the stored ids and needs no change.

- [ ] **Step 1: Write the failing tests** in `PipelineTests.cs` (`AddProfileAsync` already takes thresholds):

```csharp
[Fact] public async Task Digest_has_three_events_per_category_under_headings_in_the_readers_order()
// 4 economy events (9, 8, 7, 6) and 1 sport event (6); profile order ["sport", "economy"]
// one e-mail; in content.Text: "SPORT" comes before "EKONOMIKA";
// the three most significant economy titles are there, the fourth is not

[Fact] public async Task Event_left_out_of_a_full_section_comes_the_next_day()
// same setup; the next day's digest contains the fourth economy event and none of the first three
```

- [ ] **Step 2: Run** `dotnet test --filter "FullyQualifiedName~PipelineTests"` → the new tests FAIL.

- [ ] **Step 3: Implement.**

- [ ] **Step 4: Run** `dotnet test -c Release` (everything; `Digest_goes_out_once_a_day…`, `Feed_has_the_events_of_the_digest` and `Event_split_in_two_is_merged_and_digest_remembers_it` must still pass) and `dotnet format --verify-no-changes`.

- [ ] **Step 5: Commit** — `feat: group the e-mail digest by category`

---

### Task 4: Overview in sections (web)

**Files:**
- Modify: `web/src/pages/Overview.tsx`, `web/src/api.ts` (`Thresholds` gets `categoryOrder: string[]`), `web/src/App.test.tsx` (the `profile` fixture gets `categoryOrder: []`)
- Test: `web/src/App.test.tsx`

**Behaviour:**
- Not filtered (`q` and `category` empty): consecutive events with the same `category` form a `<section>` with an `<h2>` of `CATEGORIES[category] ?? 'Ostatní'`; event titles inside are `<h3>`; the line under an event is `verdict · sources`, without the category.
- Filtered: the flat list as today, titles stay `<h2>`, the category stays in the line.
- Section heading style: small caps label in the existing palette (`text-sm uppercase tracking-widest text-slate`, a `border-t border-line` above, generous top margin), so the serif event titles stay the loudest thing on the page. The stagger animation keeps running per event across sections.
- The closing footer and the empty states do not change.

- [ ] **Step 1: Write the failing tests**

```tsx
test('overview groups events under category headings in the order they arrive', async () => {
  // events: sport, economy, economy (three objects from `event` with different id, title, category)
  // headings level 2, in order: ['Sport', 'Ekonomika']
  // both economy links are inside the region/section headed 'Ekonomika'
  // the text /3 zdroje · Ekonomika/ is NOT in the document
})

test('event without a category is under Ostatní', async () => { /* category: '' → heading 'Ostatní' */ })

test('search results stay one list with the category on each event', async () => {
  // type into 'Hledat v událostech', submit; route 'GET /api/events?q=rozpočet'
  // no level-2 heading 'Ekonomika'; text /3 zdroje · Ekonomika/ present
})
```

Update `overview lists events with verdict and ends`: it now expects the heading `Ekonomika` instead of `/3 zdroje · Ekonomika/`.

- [ ] **Step 2: Run** `npm test` in `web/` → the new tests FAIL.

- [ ] **Step 3: Implement.** Keep grouping a small pure function in `Overview.tsx` (`sections(events): { category: string; events: EventSummary[] }[]`).

- [ ] **Step 4: Run** `npm test` and `npm run build` → PASS.

- [ ] **Step 5: Commit** — `feat: show the overview in category sections`

---

### Task 5: Order of categories in Settings (web)

**Files:**
- Create: `web/src/categoryOrder.ts`, `web/src/categoryOrder.test.ts`
- Modify: `web/src/pages/Settings.tsx`, `web/src/pages/settingsHelp.tsx`, `web/src/App.test.tsx`, `web/e2e/reader.spec.ts`

**Interfaces — produces** (`categoryOrder.ts`):

```ts
/** Listed keys first, then the rest of CATEGORIES in its own order. Unknown keys are dropped. */
export const fullOrder = (preferred: string[]): string[]
/** A new array with `key` one place up (-1) or down (1). Unchanged at either end. */
export const move = (order: string[], key: string, by: -1 | 1): string[]
```

**Behaviour:**
- The "Kategorie" list is one column, in `fullOrder(profile.thresholds.categoryOrder)`.
- Each row: the existing `<label>` with the weight `<select>` (its accessible name stays exactly the category name, existing tests and the e2e find it by `getByLabelText('Sport')`), and outside the label two `type="button"` buttons `↑` `↓` with `aria-label` `Posunout {label} výš` / `Posunout {label} níž`. The first row's ↑ and the last row's ↓ are `disabled`.
- A click saves nothing by itself: it sets `thresholds.categoryOrder` to the moved full order in the form state; "Uložit nastavení" sends it.
- A row whose weight is 0 has its label in `text-slate`, and still moves.
- Buttons are at least 44 px tall touch targets and show a visible focus ring.
- `CATEGORIES_HELP` gets a first paragraph: `Šipkami určíš, v jakém pořadí kategorie v přehledu a v e-mailu půjdou za sebou.`
- `DIGEST_HELP`, first sentence: `Jednou denně ti přijdou nejvýš 3 události z každé kategorie, o kterých se psalo za posledních 24 hodin a které prošly nastavením nahoře. Kategorie jdou v pořadí, které máš nastavené.` (The test table in `App.test.tsx` expects `/nejvýš 10 událostí/`; change it to `/nejvýš 3 události z každé kategorie/`.)

- [ ] **Step 1: Write the failing tests**

`categoryOrder.test.ts`:

```ts
test('full order puts the chosen categories first and keeps every category once')   // fullOrder(['sport']) → [0] === 'sport', length === Object.keys(CATEGORIES).length, all unique
test('full order ignores a category that no longer exists')                          // fullOrder(['horoskopy', 'sport'])[0] === 'sport'
test('move swaps a category with its neighbour and does not change the input')      // frozen input array
test('move at either end changes nothing')
```

`App.test.tsx`:

```tsx
test('settings move a category up and save the order', async () => {
  // open settings with the default profile; click 'Posunout Sport výš' twice; save
  // sent.thresholds.categoryOrder: 'sport' is two places earlier than in Object.keys(CATEGORIES),
  // and the array has every category exactly once
})

test('first category cannot go up and the last cannot go down', async () => {
  // 'Posunout Domácí politika výš' and 'Posunout Z regionů níž' are disabled
})

test('hidden category stays in the list and can be moved', async () => {
  // profile with categories { sport: 0 }; 'Posunout Sport výš' is enabled
})
```

`settings save the changed category and show server validation` must keep passing unchanged.

- [ ] **Step 2: Run** `npm test` → FAIL.

- [ ] **Step 3: Implement.**

- [ ] **Step 4: Extend the e2e** `reader.spec.ts`: before saving, click `Posunout Sport výš`; on the second device, assert the button `Posunout Sport výš` is directly after where it was moved to (compare the list of row labels: Sport comes before Kultura). Run `npm test` and `npm run build`; run `npm run e2e` if the environment in `web/playwright.config.ts` is available, otherwise say in the final report that it was not run.

- [ ] **Step 5: Commit** — `feat: let readers order the categories in settings`

---

### Task 6: Documentation and the whole check

**Files:**
- Modify: `docs/implementation-plan.md` (the `profiles` row: thresholds also hold the category order; the "Digest" and "Settings" screen lines: sections by category, order of categories), `docs/superpowers/specs/2027-01-01-category-sections-design.md` only if the implementation had to differ from it — say where and why.

- [ ] **Step 1:** Update the documentation.
- [ ] **Step 2:** Run everything CI runs: `dotnet build -c Release`, `dotnet format --verify-no-changes --no-restore`, `dotnet test -c Release --no-build`; in `web/`: `npm run build`, `npm test`. All PASS.
- [ ] **Step 3:** Start the app (see `docs/operations.md`) and look at the overview and Settings at a phone width and a desktop width: headings readable, no horizontal scroll, arrows reachable by keyboard.
- [ ] **Step 4: Commit** — `docs: describe category sections and the order setting`
