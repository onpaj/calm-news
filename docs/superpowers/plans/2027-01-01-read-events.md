# Marking Events as Read Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** A reader swipes an event left on the overview to mark it as read; read events are hidden by default, per profile, on every device.

**Architecture:** A new table `event_reads` holds one mark per (profile, event) together with the verification label the reader saw. `EventQuery` hides an event while a mark with the event's current verdict exists, so a changed label brings the event back with no extra logic. The web app marks optimistically through two new endpoints, with a button on every item and a hand-written left-swipe on touch.

**Tech Stack:** .NET 10 minimal API, EF Core + PostgreSQL (snake_case naming), xUnit v3 with Testcontainers; React 19, Tailwind 4, Vitest + Testing Library, Playwright.

**Spec:** `docs/superpowers/specs/2027-01-01-read-events-design.md`

## Global Constraints

- Code, comments, commit messages and docs are English. Texts shown to readers are Czech, exactly as written in this plan.
- No new npm or NuGet packages.
- Web state is never mutated in place; build new objects and arrays.
- Thresholds and distances are named constants (`COMMIT_DISTANCE_PX = 96`, `LOCK_DISTANCE_PX = 10`).
- `dotnet format --verify-no-changes` and `npm run build` (runs `tsc`) must pass; CI runs both.
- Backend tests need Docker running (`dotnet test` from the repository root). Web tests: `npm test` in `web/`.
- The e-mail digest, RSS (`/feed.xml`) and MCP tools must behave exactly as before.
- Commit format: `<type>: <description>`, no attribution lines.

## Review Focus

1. The label changed between loading the list and swiping: the mark carries the old label, so the event must still be listed as unread. → Task 2, `Read_event_comes_back_when_its_label_changes`.
2. Two devices (or a double tap) mark the same event at the same moment: both requests succeed and one row remains. → Task 1, `Marking_twice_at_once_keeps_one_mark`.
3. A verdict that is not a known label, including a bare number such as `99`: refused with 400, nothing stored. → Task 1, `Unknown_label_or_event_is_refused`.
4. The server refuses or is unreachable while marking: the item returns to the list and the reader is told. → Task 3, `event returns when the server refuses`.
5. A vertical scroll that starts on an item, or a tap right after an abandoned drag: nothing is marked and the detail does not open. → Task 4, `vertical drag does not swipe` and `drag does not open the detail`.

---

### Task 1: Store read marks and the two endpoints

**Files:**
- Modify: `src/CalmNews.Infrastructure/Data/Entities.cs` (new class after `Invite`)
- Modify: `src/CalmNews.Infrastructure/Data/CalmDbContext.cs`
- Create: `src/CalmNews.Infrastructure/Data/Migrations/*_EventReads.cs` (generated)
- Modify: `src/CalmNews.Infrastructure/Pipeline/RetentionStep.cs` (add `event_reads` to the `VACUUM` list)
- Modify: `src/CalmNews.Api/Dtos.cs`, `src/CalmNews.Api/Endpoints/EventEndpoints.cs`
- Modify: `docs/implementation-plan.md` (one row in the table of tables, two rows in the API table)
- Test: `tests/CalmNews.Tests/Integration/ApiTests.cs`

**Interfaces:**
- Produces:
  - `public class EventRead { Guid ProfileId; long ClusterId; Verdict? Verdict; DateTimeOffset ReadAt; }` with `DbSet<EventRead> CalmDbContext.EventReads`, table `event_reads`, primary key `(ProfileId, ClusterId)`, `Verdict` stored as string (`HasConversion<string>()`), both foreign keys `OnDelete(DeleteBehavior.Cascade)` without navigation properties.
  - `public class ReadMarkDto { public Verdict? Verdict { get; set; } }`
  - `PUT /api/events/{id:long}/read` (body `ReadMarkDto`) → 204, 404, 400; `DELETE /api/events/{id:long}/read` → 204. Both inside the existing `/api/events` group, so `Access.RequireProfile` applies.

- [ ] **Step 1: Write the failing tests** in `ApiTests.cs`, using the existing `ReaderAsync`, `PublishAsync`, `GetAsync` helpers. Add a helper `private async Task<long> FirstEventIdAsync(HttpClient client)` returning `(long)(await GetAsync(client, "/api/events"))![0]!["id"]!`.

```csharp
[Fact]
public async Task Marking_an_event_read_saves_the_label_the_reader_saw()
{
    await PublishAsync();
    var (client, _) = await ReaderAsync();
    var id = await FirstEventIdAsync(client);

    var first = await client.PutAsJsonAsync($"/api/events/{id}/read", new { verdict = "developing" }, Ct);
    var second = await client.PutAsJsonAsync($"/api/events/{id}/read", new { verdict = (string?)null }, Ct);

    Assert.Equal(HttpStatusCode.NoContent, first.StatusCode);
    Assert.Equal(HttpStatusCode.NoContent, second.StatusCode);
    var mark = Assert.Single(await _app.QueryAsync(db => db.EventReads.ToListAsync()));
    Assert.Equal(id, mark.ClusterId);
    Assert.Null(mark.Verdict);
    Assert.Equal(_app.World.Now, mark.ReadAt);
}

[Fact]
public async Task Marking_twice_at_once_keeps_one_mark()
{
    await PublishAsync();
    var (client, _) = await ReaderAsync();
    var id = await FirstEventIdAsync(client);

    var answers = await Task.WhenAll(Enumerable.Range(0, 8).Select(_ =>
        client.PutAsJsonAsync($"/api/events/{id}/read", new { verdict = "confirmed" }, Ct)));

    Assert.All(answers, a => Assert.Equal(HttpStatusCode.NoContent, a.StatusCode));
    Assert.Equal(1, await _app.QueryAsync(db => db.EventReads.CountAsync()));
}

[Fact]
public async Task Unknown_label_or_event_is_refused()
{
    await PublishAsync();
    var (client, _) = await ReaderAsync();
    var id = await FirstEventIdAsync(client);

    Assert.Equal(HttpStatusCode.NotFound, (await client.PutAsJsonAsync("/api/events/999999/read", new { verdict = "confirmed" }, Ct)).StatusCode);
    Assert.Equal(HttpStatusCode.BadRequest, (await client.PutAsJsonAsync($"/api/events/{id}/read", new { verdict = "nonsense" }, Ct)).StatusCode);
    Assert.Equal(HttpStatusCode.BadRequest, (await client.PutAsJsonAsync($"/api/events/{id}/read", new { verdict = 99 }, Ct)).StatusCode);
    Assert.Equal(HttpStatusCode.Unauthorized, (await _app.CreateClient().PutAsJsonAsync($"/api/events/{id}/read", new { verdict = "confirmed" }, Ct)).StatusCode);
    Assert.Equal(0, await _app.QueryAsync(db => db.EventReads.CountAsync()));
}

[Fact]
public async Task Unmarking_removes_the_mark_and_may_be_repeated()
{
    await PublishAsync();
    var (client, _) = await ReaderAsync();
    var id = await FirstEventIdAsync(client);
    (await client.PutAsJsonAsync($"/api/events/{id}/read", new { verdict = (string?)null }, Ct)).EnsureSuccessStatusCode();

    Assert.Equal(HttpStatusCode.NoContent, (await client.DeleteAsync($"/api/events/{id}/read", Ct)).StatusCode);
    Assert.Equal(HttpStatusCode.NoContent, (await client.DeleteAsync($"/api/events/{id}/read", Ct)).StatusCode);
    Assert.Equal(0, await _app.QueryAsync(db => db.EventReads.CountAsync()));
}

[Fact]
public async Task Marks_go_away_with_the_profile()
{
    await PublishAsync();
    var (client, _) = await ReaderAsync();
    var id = await FirstEventIdAsync(client);
    (await client.PutAsJsonAsync($"/api/events/{id}/read", new { verdict = (string?)null }, Ct)).EnsureSuccessStatusCode();

    (await client.DeleteAsync("/api/profile", Ct)).EnsureSuccessStatusCode();

    Assert.Equal(0, await _app.QueryAsync(db => db.EventReads.CountAsync()));
}
```

- [ ] **Step 2: Run `dotnet test`.** Expected: does not compile (`EventReads` unknown).

- [ ] **Step 3: Add `EventRead`, its `DbSet` and its configuration** as described under Interfaces. Doc comment on the class: the verdict is the label the reader saw, and the event counts as read only while it still has that label.

- [ ] **Step 4: Generate the migration.**

Run: `dotnet tool restore && dotnet ef migrations add EventReads --project src/CalmNews.Infrastructure`
Expected: a new migration that creates `event_reads` with the composite key and two cascading foreign keys, and nothing else. Migrations run by themselves at start-up; no deployment step is needed.

- [ ] **Step 5: Add `ReadMarkDto` and the two endpoints in `EventEndpoints.cs`.**

`MarkReadAsync(long id, ReadMarkDto dto, HttpContext http, CalmDbContext db, TimeProvider time, CancellationToken ct)`:
return 400 when `dto.Verdict` is set and not `Enum.IsDefined`. Otherwise run one statement, so that concurrent requests cannot collide and a missing event needs no second query; zero affected rows means 404:

```csharp
var label = dto.Verdict?.ToString();
var saved = await db.Database.ExecuteSqlAsync($"""
    INSERT INTO event_reads (profile_id, cluster_id, verdict, read_at)
    SELECT {profileId}, id, {label}::text, {now} FROM clusters WHERE id = {id} AND significance IS NOT NULL
    ON CONFLICT (profile_id, cluster_id) DO UPDATE SET verdict = excluded.verdict, read_at = excluded.read_at
    """, ct);
```

`UnmarkReadAsync(long id, HttpContext http, CalmDbContext db, CancellationToken ct)`: `ExecuteDeleteAsync` on the profile's mark, always 204.

- [ ] **Step 6: Add `event_reads` to the `VACUUM` list in `RetentionStep`** and the rows to `docs/implementation-plan.md` (table of tables: `event_reads` | `profile_id`, `cluster_id`, `verdict`, `read_at` | "What a reader marked as read, with the label they saw."; API table: the two new routes).

- [ ] **Step 7: Run `dotnet test` and `dotnet format --verify-no-changes`.** Expected: all pass.

- [ ] **Step 8: Commit.** `git commit -m "feat: let a reader mark an event as read"`

---

### Task 2: Hide read events in the list

**Files:**
- Modify: `src/CalmNews.Infrastructure/Pipeline/EventQuery.cs`
- Modify: `src/CalmNews.Api/Dtos.cs`, `src/CalmNews.Api/Endpoints/EventEndpoints.cs` (`ListAsync`)
- Modify: `docs/implementation-plan.md` (the `GET /api/events` row gains `includeRead`)
- Test: `tests/CalmNews.Tests/Integration/ApiTests.cs`

**Interfaces:**
- Consumes: `CalmDbContext.EventReads`, the two endpoints from Task 1.
- Produces:
  - `EventFilter` gains a last optional parameter `Guid? HideReadBy = null`. When set, `FindAsync` leaves out events read by that profile, in SQL, before thresholds and the limit are applied.
  - `Task<IReadOnlySet<long>> EventQuery.ReadIdsAsync(Guid profileId, IReadOnlyCollection<long> clusterIds, CancellationToken ct)`.
  - The rule "read = a mark of this profile exists whose verdict equals the event's verdict, null equal to null" is written once in `EventQuery` and used by both.
  - `public class ListedEventDto : EventSummaryDto { public bool IsRead { get; set; } public static ListedEventDto From(Cluster c, bool isRead) }` — returned only by `GET /api/events`. `EventSummaryDto` and the MCP tools stay unchanged.
  - `GET /api/events` gains `bool? includeRead`. Read events are hidden unless `includeRead` is true or `q` is not blank; items carry `isRead`.

- [ ] **Step 1: Write the failing tests.** Add a helper `private static Task MarkAsync(HttpClient client, long id, string? verdict = null)` that PUTs and calls `EnsureSuccessStatusCode`, and `private static long[] Ids(JsonNode? list)`.

```csharp
[Fact]
public async Task Read_event_is_hidden_for_its_reader_until_asked_for()
{
    await PublishAsync();
    var (reader, _) = await ReaderAsync();
    var (other, _) = await ReaderAsync();
    var id = await FirstEventIdAsync(reader);

    await MarkAsync(reader, id);

    Assert.Empty((await GetAsync(reader, "/api/events"))!.AsArray());
    var all = (await GetAsync(reader, "/api/events?includeRead=true&minSignificance=1"))!.AsArray();
    Assert.Equal(2, all.Count);
    Assert.All(all, e => Assert.Equal((long)e!["id"]! == id, (bool)e["isRead"]!));
    Assert.Equal([id], Ids(await GetAsync(other, "/api/events")));
    Assert.False((bool)(await GetAsync(other, "/api/events"))![0]!["isRead"]!);
}

[Fact]
public async Task Read_event_makes_room_for_the_next_one()
{
    await PublishAsync();
    var (client, _) = await ReaderAsync();
    var top = await FirstEventIdAsync(client);

    await MarkAsync(client, top);

    var next = Assert.Single(Ids(await GetAsync(client, "/api/events?limit=1&minSignificance=1")));
    Assert.NotEqual(top, next);
}

[Fact]
public async Task Read_event_comes_back_when_its_label_changes()
{
    await PublishAsync();
    var (client, _) = await ReaderAsync();
    var id = await FirstEventIdAsync(client);
    await MarkAsync(client, id);

    await _app.Pipeline.ReviewAsync(Ct);   // the event becomes "confirmed"

    var listed = Assert.Single((await GetAsync(client, "/api/events"))!.AsArray());
    Assert.False((bool)listed!["isRead"]!);

    await MarkAsync(client, id, "developing");   // a label the reader saw before it changed
    Assert.Single((await GetAsync(client, "/api/events"))!.AsArray());

    await MarkAsync(client, id, "confirmed");
    Assert.Empty((await GetAsync(client, "/api/events"))!.AsArray());
}

[Fact]
public async Task Search_finds_read_events_too()
{
    await PublishAsync();
    var (client, _) = await ReaderAsync();
    var id = await FirstEventIdAsync(client);
    await MarkAsync(client, id);

    var found = Assert.Single((await GetAsync(client, "/api/events?q=povod"))!.AsArray());

    Assert.True((bool)found!["isRead"]!);
}

[Fact]
public async Task Digest_and_feed_ignore_read_marks()
```

For the last one follow `Feed_has_the_events_of_the_digest` in the same file: mark the event as read before the digest runs, then assert the feed (and the e-mail, if that test checks it) still contains it.

- [ ] **Step 2: Run `dotnet test`.** Expected: the new tests fail (`isRead` missing, read events still listed).

- [ ] **Step 3: Implement** the `EventFilter` parameter, the shared rule, `ReadIdsAsync`, `ListedEventDto`, and `ListAsync`: pass `HideReadBy` unless `includeRead == true` or `q` is not blank, then fill `IsRead` from `ReadIdsAsync` (skip that query when read events were hidden: all are unread). Update the API row in `docs/implementation-plan.md`.

- [ ] **Step 4: Run `dotnet test` and `dotnet format --verify-no-changes`.** Expected: all pass, including the untouched digest, feed and MCP tests.

- [ ] **Step 5: Commit.** `git commit -m "feat: hide read events from the overview list"`

---

### Task 3: Web — button, switch and optimistic list

**Files:**
- Modify: `web/src/api.ts`
- Create: `web/src/components/EventItem.tsx` (moved out of `Overview.tsx`, plus the button and the read look)
- Modify: `web/src/pages/Overview.tsx`
- Test: `web/src/App.test.tsx`

**Interfaces:**
- Consumes: the API of Tasks 1 and 2.
- Produces:
  - `EventSummary` gains `isRead: boolean`.
  - `api.events(filter: { q: string; category: string; includeRead: boolean })` — sends `includeRead=true` only when true (no parameter otherwise, so existing mocks of `GET /api/events` keep matching).
  - `api.markRead(id: number, verdict: Verdict | null): Promise<void>` → `PUT /api/events/{id}/read` with `{ verdict }`; `api.markUnread(id: number): Promise<void>` → `DELETE`.
  - `EventItem({ event, onToggleRead }: { event: EventSummary; onToggleRead: () => void })` — Task 4 wraps its content.

**Behaviour to build:**
- `Overview` keeps `overrides: Readonly<Record<number, boolean>>` (event id → is read), cleared whenever the loaded list changes. Shown events are the loaded ones with overrides applied; read ones are dropped unless read events are being shown (`includeRead` on, or a search text is set).
- Toggling: set the override at once, call `api.markRead(event.id, event.verdict)` or `api.markUnread(event.id)`; on failure remove the override and show, in an element with `role="alert"` above the list, `Nepodařilo se to uložit. Zkus to znovu.` The message clears on the next successful toggle.
- No refetch after a toggle.
- Button in the item's metadata line, above the stretched link (`relative z-10`), `aria-describedby` pointing at the item's heading: `Přečteno` on an unread item, `Vrátit mezi nepřečtené` on a read one.
- A read item is visibly quieter (reduced opacity on the article) and its heading is followed by visually hidden text `(přečteno)`.
- Checkbox with the label `Zobrazit přečtené` in the filter form after the category select; part of the `filter` state.
- Empty texts, unfiltered: the server returned nothing → `Za posledních 24 hodin se nestalo nic nového, co by prošlo tvým nastavením.`; everything loaded has been marked read in this visit → `Všechno přečteno. Hezký den.` The filtered text stays as it is.

- [ ] **Step 1: Write the failing tests** in `App.test.tsx`. Add `isRead: false` to the `event` fixture.

```tsx
test('button marks an event read with the label seen and removes it', async () => {
  const fetchMock = open('/', { 'GET /api/events': [200, [event]], 'PUT /api/events/7/read': [204, null] })
  await userEvent.click(await screen.findByRole('button', { name: 'Přečteno' }))
  expect(screen.queryByRole('link', { name: event.title })).toBeNull()
  expect(await screen.findByText('Všechno přečteno. Hezký den.')).toBeTruthy()
  const [url, init] = fetchMock.mock.calls.at(-1)!
  expect([url, init!.method, JSON.parse(init!.body as string)]).toEqual(['/api/events/7/read', 'PUT', { verdict: 'disputed' }])
})

test('event returns when the server refuses', async () => {
  open('/', { 'GET /api/events': [200, [event]], 'PUT /api/events/7/read': [500, null] })
  await userEvent.click(await screen.findByRole('button', { name: 'Přečteno' }))
  expect((await screen.findByRole('alert')).textContent).toBe('Nepodařilo se to uložit. Zkus to znovu.')
  expect(screen.getByRole('link', { name: event.title })).toBeTruthy()
})

test('read events are shown on request and can be returned', async () => {
  const fetchMock = open('/', {
    'GET /api/events': [200, []],
    'GET /api/events?includeRead=true': [200, [{ ...event, isRead: true }]],
    'DELETE /api/events/7/read': [204, null],
  })
  await userEvent.click(await screen.findByLabelText('Zobrazit přečtené'))
  await userEvent.click(await screen.findByRole('button', { name: 'Vrátit mezi nepřečtené' }))
  expect(await screen.findByRole('button', { name: 'Přečteno' })).toBeTruthy()
  expect(screen.getByRole('link', { name: event.title })).toBeTruthy()
  expect(fetchMock.mock.calls.at(-1)![1]!.method).toBe('DELETE')
})

test('empty overview says nothing new happened', async () => {
  open('/', { 'GET /api/events': [200, []] })
  expect(await screen.findByText(/nestalo nic nového/)).toBeTruthy()
})
```

- [ ] **Step 2: Run `npm test` in `web/`.** Expected: the four new tests fail.
- [ ] **Step 3: Implement** as described above.
- [ ] **Step 4: Run `npm test` and `npm run build`.** Expected: all pass, no type errors.
- [ ] **Step 5: Commit.** `git commit -m "feat: mark events as read on the overview"`

---

### Task 4: Web — swipe left

**Files:**
- Create: `web/src/components/SwipeLeft.tsx`
- Modify: `web/src/components/EventItem.tsx`
- Modify: `web/e2e/reader.spec.ts`
- Test: `web/src/App.test.tsx`

**Interfaces:**
- Consumes: `EventItem` and its `onToggleRead` from Task 3.
- Produces: `SwipeLeft({ label, onSwipe, children }: { label: string; onSwipe: () => void; children: ReactNode })`. `EventItem` wraps its article in it with `label` equal to the button text and `onSwipe={onToggleRead}`.

**Behaviour to build** (pointer events on the wrapper, which has `touch-action: pan-y` so the browser keeps vertical scrolling):
- Only `pointerType` `touch` or `pen` starts a drag; mouse is ignored.
- The drag is undecided until the pointer has moved `LOCK_DISTANCE_PX = 10` from the start. If the move is then more horizontal than vertical and to the left, it becomes a swipe; otherwise it is abandoned until the next pointer down.
- During a swipe the content follows the finger with `translateX` (never to the right of its place), and `label` is visible in the strip uncovered on the right. The strip is `aria-hidden`.
- Release at `COMMIT_DISTANCE_PX = 96` or more to the left calls `onSwipe` once. A shorter release and `pointercancel` return the content to its place.
- After any drag that became a swipe, the click that the browser sends on release is swallowed (capture phase), so the stretched link does not open the detail.
- Call `setPointerCapture` only if it exists (jsdom does not have it).
- The return animation is skipped under `prefers-reduced-motion`.

- [ ] **Step 1: Write the failing tests** in `App.test.tsx`. Add a helper:

```tsx
function drag(element: Element, moves: [number, number][], pointerType = 'touch') {
  fireEvent.pointerDown(element, { pointerId: 1, pointerType, clientX: 300, clientY: 100 })
  for (const [x, y] of moves) fireEvent.pointerMove(element, { pointerId: 1, pointerType, clientX: x, clientY: y })
  const [x, y] = moves.at(-1)!
  fireEvent.pointerUp(element, { pointerId: 1, pointerType, clientX: x, clientY: y })
}
const markRoutes = { 'GET /api/events': [200, [event]], 'PUT /api/events/7/read': [204, null] } as const
const wasMarked = (fetchMock: ReturnType<typeof open>) => fetchMock.mock.calls.some(([, init]) => init?.method === 'PUT')
```

```tsx
test('swiping left marks an event read', async () => {
  const fetchMock = open('/', { ...markRoutes })
  drag(await screen.findByRole('article'), [[280, 102], [190, 104]])
  expect(await screen.findByText('Všechno přečteno. Hezký den.')).toBeTruthy()
  expect(wasMarked(fetchMock)).toBe(true)
})

test.each([
  ['short swipe', [[280, 100], [250, 100]], 'touch'],
  ['swipe to the right', [[320, 100], [420, 100]], 'touch'],
  ['vertical drag', [[296, 160], [150, 240]], 'touch'],
  ['mouse drag', [[280, 100], [150, 100]], 'mouse'],
] as const)('%s does not swipe', async (_name, moves, pointerType) => {
  const fetchMock = open('/', { ...markRoutes })
  drag(await screen.findByRole('article'), moves.map(([x, y]) => [x, y]), pointerType)
  expect(screen.getByRole('link', { name: event.title })).toBeTruthy()
  expect(wasMarked(fetchMock)).toBe(false)
})

test('drag does not open the detail', async () => {
  const fetchMock = open('/', { ...markRoutes, 'GET /api/events/7': [200, event] })
  drag(await screen.findByRole('article'), [[280, 100], [250, 100]])
  fireEvent.click(screen.getByRole('link', { name: event.title }))
  expect(fetchMock.mock.calls.some(([url]) => url === '/api/events/7')).toBe(false)
})
```

If the pointer events must be fired on the `SwipeLeft` wrapper rather than the article for them to be seen, fire them on the article and let them bubble; do not change the tests to reach for the wrapper.

- [ ] **Step 2: Run `npm test`.** Expected: the new tests fail.
- [ ] **Step 3: Implement `SwipeLeft` and use it in `EventItem`.**
- [ ] **Step 4: Run `npm test` and `npm run build`.** Expected: all pass.

- [ ] **Step 5: Extend the end-to-end test** `web/e2e/reader.spec.ts`, inside the existing `if (await first.isVisible())` pattern (the e2e database may have no events): before opening the settings, go back to `/`, remember the first item's title, click its `Přečteno` button, expect that title to be gone, take a screenshot `precteno.png`; after the `phone` context opens the overview, expect the title to be absent there too, tick `Zobrazit přečtené` and expect it visible.

Run: `npm run e2e` in `web/` (needs the stack from `compose.yaml`, as CI starts it). Expected: PASS.

- [ ] **Step 6: Check by hand on a phone-sized touch emulation** (`npm run dev`, browser device toolbar): swipe marks, a short swipe springs back, scrolling the list with a finger on an item works, a tap still opens the detail.

- [ ] **Step 7: Commit.** `git commit -m "feat: swipe an event left to mark it as read"`
