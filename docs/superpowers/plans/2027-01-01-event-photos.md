# Photos from the sources Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Show a small photo from the sources beside each event in the overview and a larger one in the detail.

**Architecture:** The feed parser reads the address of the photo and ingest stores it with the article. A pure function chooses one photo per event when events are read, so the overview, the detail and MCP agree. The browser loads the photo straight from the publisher.

**Tech Stack:** .NET 10, EF Core + PostgreSQL, AngleSharp, xUnit v3 with Testcontainers; React 19, Tailwind 4, Vitest, Playwright. No new dependencies.

**Spec:** `docs/superpowers/specs/2027-01-01-event-photos-design.md`

## Global Constraints

- **Start only after `feature/read-events` is merged to `main`**, in a new worktree and branch `feature/event-photos` from the updated `main`. This plan uses `web/src/components/EventItem.tsx` and `ListedEventDto` from that branch.
- Only absolute `https` addresses of at most 2,000 characters are stored. A missing or bad address never drops the article.
- The photo is not part of `content_hash` and never goes to a model.
- The e-mail digest and RSS do not change. No copies, resizing or proxying on our server.
- Code, comments, commits and docs are in English; texts for readers are in Czech.
- `TreatWarningsAsErrors` is on. After every task these pass: `dotnet build -c Release`, `dotnet format --verify-no-changes --no-restore`, `dotnet test -c Release --no-build` (needs Docker); in `web/`: `npm test`, `npm run build`.

## Review Focus

1. The publisher deleted the photo (404): the event shows as text, without a broken-image icon or an orphaned credit. Task 3.
2. The service worker still serves an event list saved before the release, without `image`: the page renders as text. Task 3.
3. The enclosure is audio or video: it is not taken for a photo. Task 1.
4. The address in the feed is broken or uses http: the article is still ingested, without a photo. Task 1.
5. A long source name ("The Guardian World") under a thumbnail on a phone: it wraps and the page does not scroll sideways. Task 3.

## Files

| File | Responsibility |
|---|---|
| Create `src/CalmNews.Infrastructure/Feeds/FeedImage.cs` | Finds the photo in one feed item |
| Create `src/CalmNews.Core/Articles/ArticlePhoto.cs` | A candidate photo and the rule that chooses one for an event |
| Create `web/src/components/Photo.tsx` | Thumbnail and detail photo with credit, loading and failure |
| Create migration `EventPhotos` | `articles.image_url`, `sources.has_tiny_images` |
| Create `web/e2e/photos.spec.ts` | Photos in a real browser under the real security headers |
| Modify | `Article.cs`, `FeedParser.cs`, `FeedClient.cs` (`FeedSource`), `Entities.cs`, `DatabaseSetup.cs`, `IngestStep.cs`, `EventQuery.cs`, `Dtos.cs`, `EventEndpoints.cs`, `McpTools.cs`, `Program.cs`, `eval/sources.json`, `api.ts`, `EventItem.tsx`, `Detail.tsx`, `docs/implementation-plan.md` |

---

### Task 1: Read the photo from the feed and store it

**Files:**
- Create: `src/CalmNews.Infrastructure/Feeds/FeedImage.cs`, migration `EventPhotos`
- Modify: `src/CalmNews.Core/Articles/Article.cs`, `src/CalmNews.Infrastructure/Feeds/FeedParser.cs`, `src/CalmNews.Infrastructure/Feeds/FeedClient.cs`, `src/CalmNews.Infrastructure/Data/Entities.cs`, `src/CalmNews.Infrastructure/Data/DatabaseSetup.cs`, `src/CalmNews.Infrastructure/Pipeline/IngestStep.cs`, `eval/sources.json`
- Test: `tests/CalmNews.Tests/Articles/FeedImageTests.cs` (new), `tests/CalmNews.Tests/Integration/PipelineTests.cs`, `tests/CalmNews.Tests/Integration/TestApp.cs`

**Interfaces:**
- Produces: `Article(..., IReadOnlyList<string> RssCategories, string? ImageUrl = null)`; `ArticleEntity.ImageUrl` (`string?`); `Source.HasTinyImages` (`bool`); `FeedSource(..., double Weight, bool HasTinyImages = false)`; `World.Publish(..., string category = "economy", string? image = null)`.

- [ ] **Step 1: Write the failing parser tests** in `FeedImageTests.cs`. Use a helper `Image(string xml)` that puts `xml` into an otherwise valid item, declares the prefixes `media` (`http://search.yahoo.com/mrss/`) and `szn` (`https://www.seznam.cz`), asserts that one article was parsed, and returns its `ImageUrl`.

```csharp
[Theory]
[InlineData("""<enclosure url="https://i.cz/a.jpg" type="image/jpeg"/>""")]
[InlineData("""<media:content url="https://i.cz/a.jpg"/>""")]
[InlineData("""<media:group><media:content url="https://i.cz/a.jpg" type="image/jpeg"/></media:group>""")]
[InlineData("""<media:thumbnail url="https://i.cz/a.jpg" width="240"/>""")]
[InlineData("""<szn:image><szn:url>https://i.cz/a.jpg</szn:url></szn:image>""")]
[InlineData("""<szn:image>https://i.cz/a.jpg</szn:image>""")]
[InlineData("""<description><![CDATA[<img src="https://i.cz/a.jpg"/>Text]]></description>""")]
public void Reads_every_form_the_feeds_use(string xml) => Assert.Equal("https://i.cz/a.jpg", Image(xml));

[Fact]
public void Takes_the_widest_declared_size() => Assert.Equal("https://i.cz/700.jpg", Image("""
    <media:content url="https://i.cz/140.jpg" width="140"/><media:content url="https://i.cz/700.jpg" width="700"/>
    <media:content url="https://i.cz/460.jpg" width="460"/>
    """));

[Fact]
public void Takes_the_first_when_no_size_is_declared() => Assert.Equal("https://i.cz/1.jpg", Image(
    """<media:content url="https://i.cz/1.jpg"/><media:content url="https://i.cz/2.jpg"/>"""));

[Fact]
public void Skips_a_bad_address_for_a_good_one() => Assert.Equal("https://i.cz/a.jpg", Image(
    """<enclosure url="/a.jpg" type="image/jpeg"/><media:content url="https://i.cz/a.jpg"/>"""));

[Theory]
[InlineData("""<enclosure url="https://i.cz/a.mp3" type="audio/mpeg"/>""")]
[InlineData("""<media:content url="https://i.cz/a.mp4" type="video/mp4"/>""")]
[InlineData("""<media:content url="https://i.cz/a" medium="video"/>""")]
[InlineData("""<enclosure url="http://i.cz/a.jpg" type="image/jpeg"/>""")]
[InlineData("""<enclosure url="/a.jpg" type="image/jpeg"/>""")]
[InlineData("""<enclosure url="data:image/png;base64,AA" type="image/png"/>""")]
[InlineData("""<enclosure url="javascript:alert(1)" type="image/png"/>""")]
[InlineData("")]
public void Article_without_a_usable_photo_is_kept(string xml) => Assert.Null(Image(xml));

[Fact]
public void Refuses_an_address_over_the_limit() =>
    Assert.Null(Image($"""<enclosure url="https://i.cz/{new string('a', 2_000)}" type="image/jpeg"/>"""));
```

- [ ] **Step 2: Write the failing ingest tests** in `PipelineTests.cs`. First add the `image` parameter to `World.Publish` and its `Item`; `World.Feed` prints `<enclosure url="…" type="image/jpeg"/>` when it is set.

```csharp
[Fact]
public async Task Photo_address_is_stored_with_the_article()
{
    World.Publish("ct24", "S fotkou", 0, image: "https://i.test/a.jpg");
    World.Publish("novinky", "Bez fotky", 1.5);
    await _app.Pipeline.CollectAsync(Ct);

    var images = await _app.QueryAsync(db => db.Articles.ToDictionaryAsync(a => a.Title, a => a.ImageUrl, Ct));
    Assert.Equal("https://i.test/a.jpg", images["S fotkou"]);
    Assert.Null(images["Bez fotky"]);
}

[Fact]
public async Task Sources_with_tiny_pictures_are_marked() =>
    Assert.Equal(["BBC World", "iROZHLAS"], (await _app.QueryAsync(db =>
        db.Sources.Where(s => s.HasTinyImages).Select(s => s.Name).ToListAsync(Ct))).Order(StringComparer.Ordinal));
```

- [ ] **Step 3: Run** `dotnet test`. Expected: does not compile (`ImageUrl`, `HasTinyImages` unknown).

- [ ] **Step 4: Implement `internal static class FeedImage` with `static string? Find(XElement item, int maxUrlLength)`** and call it from `FeedParser.ToArticle`. Candidates, in this order:
  1. `enclosure` whose `type` starts with `image/`;
  2. descendants `content` and `thumbnail` in the namespace `http://search.yahoo.com/mrss/`, unless `type` is present and does not start with `image/`, or `medium` is present and is not `image`;
  3. `image` elements: the text of a child `url`, otherwise their own text;
  4. `img[src]` in the HTML of `description` or `summary`.

  Drop unusable addresses first, then take the widest `width` (missing or unreadable counts as 0; the first wins a tie). Return `Uri.AbsoluteUri` and check the length on that value.

- [ ] **Step 5: Store it.** Add the properties from Interfaces and `image_url` to the `INSERT` in `IngestStep`. In `eval/sources.json` add `"has_tiny_images": true` to iROZHLAS and BBC World, and copy the flag to new sources in `DatabaseSetup`. Leave `StableHash.Of(...)` and `TriageStep.ToArticle` as they are.

- [ ] **Step 6: Create the migration:** `dotnet tool restore`, then `dotnet ef migrations add EventPhotos --project src/CalmNews.Infrastructure --startup-project src/CalmNews.Api --output-dir Data/Migrations`. Startup never changes sources that are already in the database, so mark those at the end of `Up`:

```csharp
migrationBuilder.Sql("""
    UPDATE sources SET has_tiny_images = true
    WHERE feed_url IN ('https://www.irozhlas.cz/rss/irozhlas', 'https://feeds.bbci.co.uk/news/world/rss.xml')
    """);
```

- [ ] **Step 7: Run** the .NET checks from Global Constraints. Expected: all pass.

- [ ] **Step 8: Commit** `feat: store the address of the photo with each article`.

---

### Task 2: Choose one photo per event and return it from the API

**Files:**
- Create: `src/CalmNews.Core/Articles/ArticlePhoto.cs`
- Modify: `src/CalmNews.Infrastructure/Pipeline/EventQuery.cs`, `src/CalmNews.Api/Dtos.cs`, `src/CalmNews.Api/Endpoints/EventEndpoints.cs`, `src/CalmNews.Api/McpTools.cs`, `src/CalmNews.Api/Program.cs`, `docs/implementation-plan.md`
- Test: `tests/CalmNews.Tests/Articles/ArticlePhotoTests.cs` (new), `tests/CalmNews.Tests/Integration/ApiTests.cs`

**Interfaces:**
- Consumes: `ArticleEntity.ImageUrl`, `Source.HasTinyImages`, `World.Publish(..., image:)`.
- Produces:
  - `record ArticlePhoto(string Url, string Source, string ArticleUrl, DateTimeOffset PublishedAt, bool IsTiny)` with `static ArticlePhoto? Choose(IEnumerable<ArticlePhoto> photos)`;
  - `Task<IReadOnlyDictionary<long, ArticlePhoto>> EventQuery.PhotosAsync(IReadOnlyCollection<long> eventIds, CancellationToken ct)`;
  - in the JSON of every event in the list, the detail and MCP: `"image": null | { "url", "source", "articleUrl" }` (`ImageDto`).

- [ ] **Step 1: Write the failing unit tests.**

```csharp
private static ArticlePhoto Photo(string name, int hour, bool isTiny = false) =>
    new($"https://i.cz/{name}.jpg", name, $"https://a.cz/{name}", new DateTimeOffset(2027, 1, 4, hour, 0, 0, TimeSpan.Zero), isTiny);

[Fact]
public void Earliest_photo_wins() => Assert.Equal("first", ArticlePhoto.Choose([Photo("second", 9), Photo("first", 8)])!.Source);

[Fact]
public void Tiny_photo_gives_way_to_a_later_larger_one() =>
    Assert.Equal("large", ArticlePhoto.Choose([Photo("tiny", 7, isTiny: true), Photo("large", 9)])!.Source);

[Fact]
public void Tiny_photo_is_better_than_none() => Assert.Equal("tiny", ArticlePhoto.Choose([Photo("tiny", 7, isTiny: true)])!.Source);

[Fact]
public void Event_without_photos_has_none() => Assert.Null(ArticlePhoto.Choose([]));
```

- [ ] **Step 2: Write the failing API tests.**

```csharp
[Fact]
public async Task Event_has_the_same_photo_in_the_list_and_in_the_detail()
{
    var at = _app.World.Now;
    _app.World.Publish("irozhlas", "Povodně na Moravě", 0, 8, at: at.AddHours(-3), image: "https://i.test/tiny.jpg");
    _app.World.Publish("ct24", "Povodně", 0.05, 8, at: at.AddHours(-2));
    _app.World.Publish("novinky", "Velká voda", 0.1, 8, at: at.AddHours(-1), image: "https://i.test/large.jpg");
    await _app.Pipeline.CollectAsync(Ct);
    var (client, _) = await ReaderAsync();

    var listed = Assert.Single((await GetAsync(client, "/api/events"))!.AsArray())!;
    var detail = (await GetAsync(client, $"/api/events/{listed["id"]}"))!;

    Assert.Equal("https://i.test/large.jpg", (string?)listed["image"]!["url"]);
    Assert.Equal("Novinky.cz", (string?)listed["image"]!["source"]);
    Assert.StartsWith("https://www.novinky.cz/", (string?)listed["image"]!["articleUrl"]);
    Assert.True(JsonNode.DeepEquals(listed["image"], detail["image"]));
}

[Fact]
public async Task Event_without_a_photo_says_so()
{
    await PublishAsync();
    var (client, _) = await ReaderAsync();

    var listed = (await GetAsync(client, "/api/events"))![0]!.AsObject();
    Assert.True(listed.ContainsKey("image"));
    Assert.Null(listed["image"]);
}

[Fact]
public async Task Pages_may_show_pictures_from_https_only()
{
    using var response = await _app.CreateClient().GetAsync("/health", Ct);

    Assert.Contains("img-src 'self' data: https:;", Assert.Single(response.Headers.GetValues("Content-Security-Policy")));
    Assert.Equal("no-referrer", Assert.Single(response.Headers.GetValues("Referrer-Policy")));
}
```

- [ ] **Step 3: Run** `dotnet test`. Expected: does not compile (`ArticlePhoto` unknown).

- [ ] **Step 4: Implement `Choose`:** order by `IsTiny`, `PublishedAt`, then `Url` (ordinal), and take the first.

- [ ] **Step 5: Implement `PhotosAsync`** with a single query over `db.Articles`, filtered by `ClusterId` and `ImageUrl != null` and projected to what `ArticlePhoto` needs. Group by event in memory and call `Choose`. Events without a photo are not in the dictionary.

- [ ] **Step 6: Return it.** Add `ImageDto? Image` to `EventSummaryDto` and an `ArticlePhoto? photo` parameter to `Fill` and to the three factories: `EventSummaryDto.From(Cluster c, ArticlePhoto? photo)`, `ListedEventDto.From(Cluster c, bool isRead, ArticlePhoto? photo)` and `EventDetailDto.From(...)`. `ListAsync` and `McpTools.FindAsync` call `PhotosAsync` once for all events found. `FindDetailAsync` calls `Choose` on the articles it has already loaded, without another query.

- [ ] **Step 7: Change the security header** in `Program.cs` to `img-src 'self' data: https:`. Add a comment: photos load from the publishers, whose image hosts are many and change.

- [ ] **Step 8: Update `docs/implementation-plan.md`:** `image_url` in the `articles` row and `has_tiny_images` in the `sources` row of chapter 4, and this sentence at the end of the R5 reason: "Photos are the exception: they are shown from the publisher's own address with a credit, to invited readers only, and belong to the legal consultation required before a public launch."

- [ ] **Step 9: Run** the .NET checks from Global Constraints. Expected: all pass, with the digest, feed and MCP tests unchanged.

- [ ] **Step 10: Commit** `feat: return one photo for each event`.

---

### Task 3: Show the photos

**Files:**
- Create: `web/src/components/Photo.tsx`, `web/e2e/photos.spec.ts`
- Modify: `web/src/api.ts`, `web/src/components/EventItem.tsx`, `web/src/pages/Detail.tsx`
- Test: `web/src/App.test.tsx`

**Interfaces:**
- Consumes: the `image` JSON from Task 2.
- Produces: `interface EventImage { url: string; source: string; articleUrl: string }`; `EventSummary.image?: EventImage | null` (optional because of lists cached before the release); components `Thumbnail({ image })` and `DetailPhoto({ image })`, where `image` is `EventImage | null | undefined`.

- [ ] **Step 1: Write the failing tests.** The photos have an empty `alt`, so tests find them by selector. Import `fireEvent` from `@testing-library/react`.

```tsx
const image = { url: 'https://i.test/a.jpg', source: 'iDNES.cz', articleUrl: 'https://idnes.test/clanek' }
const photo = () => document.querySelector<HTMLImageElement>('article img')

test('overview shows a thumbnail with its source', async () => {
  open('/', { 'GET /api/events': [200, [{ ...event, image }]] })
  expect(await screen.findByText('iDNES.cz')).toBeTruthy()
  expect(photo()?.getAttribute('src')).toBe(image.url)
  expect(photo()?.getAttribute('alt')).toBe('')
  expect(photo()?.getAttribute('loading')).toBe('lazy')
})

test('detail shows the photo with a link to its article', async () => {
  open('/udalost/7', { 'GET /api/events/7': [200, { ...event, image }] })
  expect((await screen.findByRole('link', { name: 'iDNES.cz' })).getAttribute('href')).toBe(image.articleUrl)
  expect(photo()?.getAttribute('src')).toBe(image.url)
})

test.each([
  ['/', 'GET /api/events', [{ ...event, image }]],
  ['/udalost/7', 'GET /api/events/7', { ...event, image }],
])('photo that fails to load disappears with its credit on %s', async (path, route, body) => {
  open(path, { [route]: [200, body] })
  await screen.findByText('iDNES.cz')
  fireEvent.error(photo()!)
  expect(photo()).toBeNull()
  expect(screen.queryByText('iDNES.cz')).toBeNull()
  expect(screen.getByText(event.title)).toBeTruthy()
})

test.each([null, undefined])('event whose image is %s is only text', async (missing) => {
  open('/', { 'GET /api/events': [200, [{ ...event, image: missing }]] })
  expect(await screen.findByText(event.title)).toBeTruthy()
  expect(photo()).toBeNull()
})
```

- [ ] **Step 2: Run** `npm test` in `web/`. Expected: the tests that expect a photo fail.

- [ ] **Step 3: Implement `Photo.tsx`.** Both components render a `<figure>` and return `null` without an image or after `onError`. Set `draggable={false}`, so that dragging the photo does not get in the way of the swipe.
  - `Thumbnail`: `w-24 sm:w-32`, the image in a fixed `aspect-[3/2]` box with `object-cover` and `loading="lazy"`; the source below in `text-xs text-slate`, allowed to wrap.
  - `DetailPhoto`: its own proportions, never enlarged, centred on `bg-haze` in a full-width `aspect-[3/2] max-h-96` box that stays the same before and after loading so that the text below does not jump. Caption: `Foto: ` and a link to `articleUrl`. Move `ExternalLink` from `Detail.tsx` to `web/src/components/ExternalLink.tsx` and use it in both places.

- [ ] **Step 4: Place them.** In `EventItem`, a third grid column `auto` holds `Thumbnail`; an event without a photo must keep the full text width (give the text column `minmax(0,1fr)` and put the column gap on the figure, not on the grid). The stretched title link still covers the thumbnail. In `Detail`, `DetailPhoto` goes between the verification label and the summary.

- [ ] **Step 5: Run** `npm test` and `npm run build`. Expected: pass.

- [ ] **Step 6: Write `web/e2e/photos.spec.ts`.** Set `test.use({ serviceWorkers: 'block' })`, otherwise the worker bypasses the mocks. Mock `**/api/events` with two events, the first with a photo from "The Guardian World" and the second with `image: null`, and `**/api/events/7` with the detail of the first. Fulfil `https://i.test/**` with `web/public/icon-512.png`. Collect console errors as `reader.spec.ts` does. Assert:
  - the thumbnail has `naturalWidth > 0`, which proves that the security header allows it;
  - the text of the second event is wider than that of the first;
  - `scrollWidth - innerWidth <= 0` in the overview and in the detail;
  - a click on the thumbnail opens `/udalost/7`, where the photo is visible;
  - there are no console errors.

  Take screenshots of both pages.

- [ ] **Step 7: Run the e2e** against the built application: `docker compose up --build --detach`, then `npm run e2e` in `web/`. Expected: pass on desktop and mobile. Look at the screenshots: headlines must still dominate the photos.

- [ ] **Step 8: Check real feeds.** With the same application running, trigger a collection as described in `docs/operations.md` and confirm that photos from Novinky.cz load; they are the one source whose files were not checked during design. If no API keys are available locally, say in the final report that this was not checked.

- [ ] **Step 9: Commit** `feat: show photos from the sources`.
