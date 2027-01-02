# Scores and Keywords in the Event Detail Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** The event detail shows significance, sensationalism and negativity beside the verification label, and all keywords of the event in a row below, each with a pictogram.

**Architecture:** One pure function in Core merges the keywords of an event's articles. `EventDetailDto` returns them from the stored article scores. The web renders two new components in `Detail.tsx`; the three score values are already in the API.

**Tech Stack:** .NET 10, EF Core/Postgres, xUnit v3 + Testcontainers; React 19, TypeScript, Tailwind 4, Vitest + Testing Library, Playwright.

**Spec:** `docs/superpowers/specs/2027-01-01-detail-scores-design.md`

## Global Constraints

- Branch `feature/detail-scores` from **`origin/main`** (at least `c15481e`), not from a stale local `main`. Event photos are already there.
- `TreatWarningsAsErrors` is on. After every task these pass: `dotnet build -c Release`, `dotnet format --verify-no-changes --no-restore`, `dotnet test -c Release --no-build` (needs Docker); in `web/`: `npm test`, `npm run build`.
- Tests first. No mutation of inputs. Functions under 50 lines. Match the surrounding style.
- Code, comments, documentation and commits in English. Reader texts and sample data in Czech.
- No database migration, no new package, no change of the triage prompt, no new model call.
- Nothing new in the overview, e-mail or RSS. Keywords are not links. No colour coding of scores. Inline SVG in `currentColor`; no emoji, no icon library.
- Commit format `<type>: <description>`.

## Neighbouring branches

- `feature/topic-preferences` (unmerged) has its own event topics for "more/less": lower case, without places, at most 6, in lists only. They serve another purpose; do not reuse or change them. It already has a type named `EventKeyword`, so do not use that name. Task 2 copies its test helper signature, to keep the merge simple.
- `feature/return-to-event` changes the breadcrumb in `Detail.tsx`. Leave those lines alone.

## Review Focus

1. The service worker answers with a detail cached before this release, without `keywords`: the page shows, without the keyword row (Task 3).
2. An article in the event has no score yet, or has blank keywords: the detail still loads, with the other articles' keywords (Tasks 1, 2).
3. One article lists a keyword twice in different case: it counts as one article, so it does not outrank a keyword two articles share (Task 1).
4. An event with a long verdict hint ("Jádro je pravdivé, ale…"): the hint wraps and the scores stay beside it on a wide screen (Task 3).
5. Many keywords, or one very long one, on a phone: the row wraps and the page does not scroll sideways (Task 3).

---

### Task 1: Merge keywords (Core)

**Files:**
- Create: `src/CalmNews.Core/Triage/KeywordMerge.cs`
- Test: `tests/CalmNews.Tests/Triage/KeywordMergeTests.cs`

**Interfaces — produces:**

```csharp
public static class KeywordMerge
{
    /// <param name="articles">Keywords of each article, the earliest article first.</param>
    public static IReadOnlyList<Keyword> Merge(IEnumerable<IReadOnlyList<Keyword>> articles);
}
```

`Keyword(string Text, KeywordKind Kind)` exists in `TriageScore.cs`.

- [ ] **Step 1: Write the failing tests.** `private static Keyword K(string text, KeywordKind kind = KeywordKind.Topic) => new(text, kind);`

| Test | Input articles | Expected |
|---|---|---|
| `Keywords_shared_by_more_articles_come_first` | `[Praha, rozpočet]`, `[rozpočet]` | `rozpočet, Praha` |
| `Ties_keep_the_order_of_articles_and_keywords` | `[b, a]`, `[c]` | `b, a, c` |
| `Keywords_that_differ_in_case_or_spaces_are_one` | `[" Česko "]`, `[česko]` | `Česko` only |
| `The_most_frequent_spelling_wins_and_the_earliest_on_a_tie` | `[dsa]`, `[DSA]`, `[DSA]`; and `[dsa]`, `[DSA]` | `DSA`; and `dsa` |
| `The_most_frequent_kind_wins` | `DSA` as Topic, Org, Org | `DSA`, Org |
| `A_repeat_within_one_article_counts_once` | `[x, EU, eu]`, `[y]`, `[y]` | `y, x, EU` |
| `Blank_keywords_are_ignored` | `["", "  ", a]` | `a` |
| `No_articles_give_no_keywords` | none | empty |

- [ ] **Step 2: Run** `dotnet test`. Expected: does not compile (`KeywordMerge` unknown).

- [ ] **Step 3: Implement `Merge`.** Trim, drop blanks, `DistinctBy` text within each article, then group all with `StringComparer.OrdinalIgnoreCase`. LINQ `GroupBy` and `OrderByDescending` are stable, which gives the tie rules. Spelling and kind are each chosen by their own count.

- [ ] **Step 4: Run** `dotnet test` and `dotnet format --verify-no-changes`. Expected: PASS.

- [ ] **Step 5: Commit** `feat: merge the keywords of an event's articles`

---

### Task 2: Return keywords in the detail (API)

**Files:**
- Modify: `src/CalmNews.Api/Dtos.cs`, `src/CalmNews.Api/Endpoints/EventEndpoints.cs` (`FindDetailAsync`), `src/CalmNews.Api/McpTools.cs` (description), `docs/implementation-plan.md`
- Modify (test helpers): `tests/CalmNews.Tests/TestData.cs`, `tests/CalmNews.Tests/Integration/TestApp.cs`
- Test: `tests/CalmNews.Tests/Integration/ApiTests.cs`

**Interfaces:**
- Consumes: `KeywordMerge.Merge` from Task 1.
- Produces: in the JSON of `GET /api/events/{id}`, `keywords: [{ "text": "DSA", "kind": "org" }]`, kinds `topic | person | org | place`. In C#: `class KeywordDto { string Text; KeywordKind Kind; }` and `List<KeywordDto> Keywords` on `EventDetailDto` only.

- [ ] **Step 1: Let tests choose keywords.** Add a last optional parameter `(string Keyword, string Kind)[]? keywords = null` to `TestData.TriageJson` (default: today's `rozpočet`, `topic`) and to `World.Publish`, carried through `Item` to `TriageReply`. Existing tests stay unchanged.

- [ ] **Step 2: Write the failing tests** in `ApiTests`:

```csharp
[Fact]
public async Task Detail_has_the_keywords_of_all_articles_in_their_original_spelling()
{
    var earlier = _app.World.Now.AddHours(-2);
    _app.World.Publish("ct24", "Povodně", 0, 8, at: earlier, keywords: [("Praha", "place"), ("DSA", "org")]);
    _app.World.Publish("novinky", "Velká voda", 0, 8, at: earlier.AddHours(1), keywords: [("dsa", "org"), ("povodeň", "topic")]);
    await _app.Pipeline.CollectAsync(Ct);
    var (client, _) = await ReaderAsync();
    var id = (long)Assert.Single((await GetAsync(client, "/api/events"))!.AsArray())!["id"]!;

    var keywords = (await GetAsync(client, $"/api/events/{id}"))!["keywords"]!.AsArray();

    Assert.Equal([("DSA", "org"), ("Praha", "place"), ("povodeň", "topic")], keywords.Select(k => ((string)k!["text"]!, (string)k["kind"]!)));
}
```

`Detail_without_the_score_of_one_article_has_the_keywords_of_the_others`: the same two articles, then delete the `ArticleScores` row of "Velká voda" through `_app.ChangeAsync`. Expect `Praha`, `DSA` in that order.

- [ ] **Step 3: Run** `dotnet test`. Expected: both new tests FAIL (`keywords` is missing).

- [ ] **Step 4: Implement.** `FindDetailAsync` also includes `a.Score` and orders by `PublishedAt`, then `Id`. `EventDetailDto.From` merges `a.Score.Value.Keywords` of the articles that have a score. Its signature does not change. Do not read `article_keywords`: it holds lower case only.

- [ ] **Step 5: Document.** `get_event` description: "…context, keywords and links to the source articles…". In `docs/implementation-plan.md`: the API row becomes "Detail: review, claims, articles, sources, keywords."; the event detail screen in section 7 starts with "scores and keywords with pictograms, summary, …".

- [ ] **Step 6: Run** `dotnet test` and `dotnet format --verify-no-changes`. Expected: PASS, including the MCP tests.

- [ ] **Step 7: Commit** `feat: return the keywords of an event in its detail`

---

### Task 3: Show scores and keywords (web)

**Files:**
- Create: `web/src/components/Pictogram.tsx`, `web/src/components/Scores.tsx`, `web/src/components/Keywords.tsx`
- Modify: `web/src/api.ts`, `web/src/labels.ts`, `web/src/pages/Detail.tsx`
- Test: `web/src/pages/Detail.test.tsx` (new), `web/e2e/detail.spec.ts` (new); add the new required fields to the `EventDetail` fixtures in `web/src/App.test.tsx` and `web/e2e/photos.spec.ts`

**Interfaces:**
- Consumes: the JSON from Task 2.
- Produces:

```ts
// api.ts
export type KeywordKind = 'topic' | 'person' | 'org' | 'place'
export interface Keyword { text: string; kind: KeywordKind }
// EventDetail gains:
sensationalism: number
negativity: number
/** Missing in details cached before keywords were added. */
keywords?: Keyword[]

// labels.ts
export const KEYWORD_KINDS: Record<KeywordKind, string> // topic 'Téma', person 'Osoba', org 'Organizace', place 'Místo'
export const score = (value: number): string            // Czech format, at most 1 decimal: 6.25 → '6,3', 3 → '3'

// components
Pictogram({ name }: { name: KeywordKind | 'significance' | 'sensationalism' | 'negativity' })
Scores({ event }: { event: EventDetail })
Keywords({ keywords }: { keywords: Keyword[] | undefined })
```

| Score | Word under it | For screen readers |
|---|---|---|
| significance | `význam` | `Významnost 6,2 z 10` |
| sensationalism | `senzace` | `Míra senzace 3 z 10` |
| negativity | `negativita` | `Míra negativity 5 z 10` |

- [ ] **Step 1: Write the failing tests** in `Detail.test.tsx`. Render `Detail` in a `MemoryRouter` with a `Route` at `/udalost/:id` and a stubbed `fetch`. Fixture: significance 6.2, sensationalism 3, negativity 5.25, keywords `Donald Trump` (person), `DSA` (org), `USA` (place), `komunismus` (topic).
  - `detail shows the three scores in words`: `getByText` finds `Významnost 6,2 z 10`, `Míra senzace 3 z 10`, `Míra negativity 5,3 z 10`.
  - `detail lists keywords with their kind`: the items of `getByRole('list', { name: 'Klíčová slova' })` have the text `Osoba: Donald Trump`, `Organizace: DSA`, `Místo: USA`, `Téma: komunismus`, in this order; the list contains no link.
  - `test.each([[], undefined])` `detail without keywords has no keyword row`: the title is shown and `queryByRole('list', { name: 'Klíčová slova' })` is null.

- [ ] **Step 2: Run** `npm test` in `web/`. Expected: the first two tests FAIL.

- [ ] **Step 3: Implement the components.**
  - `Pictogram`: 24×24 view box, no fill, stroke `currentColor` 1.5 wide like the circle in `Moon.tsx`, shown at 16 px, `aria-hidden`. Shapes: significance = concentric ripples, sensationalism = megaphone, negativity = rain cloud, topic = tag, person = head and shoulders, org = building with columns, place = map pin.
  - `Scores`: a `ul` named `Hodnocení`. In each item the pictogram, value and word are `aria-hidden`, next to one `sr-only` sentence from the table.
  - `Keywords`: a `ul` named `Klíčová slova`, `flex-wrap`, small text, thin `border-line` border, `break-words` and `max-w-full` on items. The kind is `sr-only` text (`Osoba: `) before the keyword. Returns null for an empty or missing list.

- [ ] **Step 4: Place them in `Detail.tsx`.** Wrap the verdict block and `Scores` in `grid gap-4 sm:grid-cols-[minmax(0,1fr)_auto] sm:gap-8`: beside each other from `sm`, below each other on a phone. Not `flex-wrap`, which would push the scores down whenever the hint is long. `Keywords` follows, before `DetailPhoto`.

- [ ] **Step 5: Run** `npm test` and `npm run build`. Expected: PASS.

- [ ] **Step 6: Write the e2e test** `detail.spec.ts`, with `serviceWorkers: 'block'` and `page.route` mocks as in `photos.spec.ts`. The event has verdict `misleading` (the longest hint), `image: null`, and 20 keywords, one of them 60 letters without a space. In both projects:
  - horizontal overflow is at most 0 and there are no console errors;
  - with `hint` and `scores` the bounding boxes of the hint text and of the list `Hodnocení`: on `desktop`, `scores.x >= hint.x + hint.width` and `scores.y < hint.y + hint.height`; on `mobile`, `scores.y >= hint.y + hint.height`;
  - save a screenshot `detail-hodnoceni.png`.

- [ ] **Step 7: Run** `docker compose up --build --detach`, then `npm run e2e` in `web/`. Expected: PASS in both projects. Open both screenshots, and repeat with `colorScheme: 'dark'` once by hand: the pictograms are recognisable at 16 px and the headline and the summary still dominate. Adjust shapes or spacing if not. If Docker is not available, say in the final report that this step was not run.

- [ ] **Step 8: Commit** `feat: show scores and keywords in the event detail`
