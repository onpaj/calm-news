# Returning to the event in the overview — Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Going back from an event shows the same overview at the same place.

**Architecture:** Opening an event saves one snapshot of the overview in a module variable, together with the router's `location.key`. That key identifies a history entry, so going back finds the snapshot, while the header link creates a new entry and loads afresh.

**Tech Stack:** React 19, react-router 8 (`BrowserRouter`), Vitest with Testing Library, Playwright.

**Spec:** `docs/superpowers/specs/2027-01-01-return-to-event-design.md`

## Global Constraints

- Only files in `web/` change. No new dependencies.
- Code, comments and commit messages in English; reader-facing texts and sample data in Czech.
- The restored overview makes no request and has no entrance animation (`rise`).
- Nothing is stored outside memory.
- Never mutate objects; replace them.
- Based on `main` at 5c13fa4, which already has read marks (`useReadToggles`, `EventItem`) and the install offer.

## Review Focus

1. The reader saves changed settings, then goes back through history to the old overview: it must load again, not show the list from before the change. (Task 1)
2. The reader returns to search results: the field, the category and the results must all match. (Task 1)
3. The reader changes the filter after returning, then sets it back: events must load, not stay at "Načítám…". (Task 1)
4. The event is opened in a new tab with Ctrl or Cmd: nothing is saved, and the "Přehled" link there opens `/`. (Task 1)
5. The reader marks an event as read and opens another one: after returning, the marked one stays hidden. If the server refused the mark in the meantime, the overview loads again. (Task 1)
6. The page is reloaded on the event: "Přehled" must still lead to a fresh overview. (Task 2)

---

### Task 1: Remember and restore the overview

**Files:**
- Create: `web/src/overviewMemory.ts`, `web/src/returnToEvent.test.tsx`
- Modify: `web/src/useLoad.ts`, `web/src/useReadToggles.ts`, `web/src/components/EventItem.tsx`, `web/src/pages/Overview.tsx`, `web/src/pages/Detail.tsx`, `web/src/pages/Settings.tsx`

**Interfaces** produced:

```ts
// overviewMemory.ts
export interface OverviewSnapshot {
  /** The history entry it belongs to. */
  locationKey: string
  filter: { q: string; category: string; includeRead: boolean }
  /** Everything loaded, with the read marks applied. */
  events: EventSummary[]
  scrollY: number
}
export function rememberOverview(snapshot: OverviewSnapshot): void
export function recallOverview(locationKey: string): OverviewSnapshot | undefined // undefined for another key
export function forgetOverview(): void
/** False when the browser opens the link elsewhere: a modifier key or another button. */
export function isPlainClick(click: MouseEvent): boolean // React's MouseEvent

// useLoad.ts
export function useLoad<T>(key: string, load: () => Promise<T>, initial?: T): Loaded<T>
```

The link to an event carries the router state `{ fromOverview: true }`.

- [ ] **Step 1: Write the failing tests** in `returnToEvent.test.tsx`

Use `MemoryRouter` and a stubbed `fetch` that counts requests, like `open` in `App.test.tsx`. Stub `window.scrollTo`, set `window.scrollY` to 840 before opening an event, and call `forgetOverview()` in `afterEach`. In these tests "Přehled above the title" is the link inside `main`, and "in the header" the one inside `navigation`.

| Test | Assertions |
|------|------------|
| `link above the title returns to the same place without loading` | the event's link is there at once; `/api/events` was requested once; `scrollTo` was called with `(0, 840)`; no `.rise` element |
| `returning keeps the search and the category` | search field is `rozpočet`, category is `economy`, results are shown, no further request |
| `filter changed after returning and set back loads events` | after category `sport` and then the original one, the event is shown again |
| `link in the header loads a fresh overview` | `/api/events` was requested twice; `scrollTo` was not called |
| `event opened directly links to a fresh overview` | start at `/udalost/7`; the click shows the overview after one request to `/api/events` |
| `opening an event in a new tab remembers nothing` | `isPlainClick` is false for `ctrlKey`, `metaKey`, `shiftKey`, `altKey` and `button: 1`, and true for a plain click |
| `event marked as read stays hidden after returning` | mark one event, open another, return: the marked one is missing, the other is there, no further request for the list |
| `refused read mark loads the overview again` | the `PUT` fails only after another event was opened; after returning, `/api/events` was requested twice |
| `marking an event forgets an older snapshot` | after `rememberOverview(...)` and a click on `Přečteno`, `recallOverview` with the same key is `undefined` |
| `saving settings forgets the overview` | after `rememberOverview(...)` and a successful save at `/nastaveni`, `recallOverview` with the same key is `undefined` |

- [ ] **Step 2: Run them**

Run in `web/`: `npx vitest run src/returnToEvent.test.tsx`
Expected: FAIL, `./overviewMemory` cannot be resolved.

- [ ] **Step 3: Implement `overviewMemory.ts`** with one module-level variable.

- [ ] **Step 4: Add `initial` to `useLoad`**

It becomes the first state's `data`. The effect returns early when the state already holds data for the current key (`state.key === key && state.result.data !== undefined`). Do not use a "first run" ref: `StrictMode` runs effects twice.

- [ ] **Step 5: Save and restore in `Overview`**

Recall once, in a `useState` initializer, by `useLocation().key`. It fills the filter, the search field and `initial`. Scroll in `useLayoutEffect`, before the first paint. Leave out the `rise` class and its delay while `data` is the snapshot's own `events` array, so that results of a later filter animate again. Save in the event link's `onClick` if `isPlainClick`, using the current `location.key` and `data.map(read.apply)`, before read events are filtered out; pass one `onOpen` callback down to `EventItem`.

- [ ] **Step 6: Go back from `Detail`**

The "Přehled" link keeps `to="/"`. When `location.state?.fromOverview` is true and the click is plain, prevent the default and call `navigate(-1)`.

- [ ] **Step 7: Forget** in `Settings` right after `api.saveProfile` succeeds (deleting the profile already reloads the page), and in `useReadToggles` when `toggle` is called and again when its request fails.

- [ ] **Step 8: Run everything**

Run in `web/`: `npm test && npm run build`
Expected: all tests pass, including all existing ones, and the build succeeds.

- [ ] **Step 9: Commit** `feat: return to the opened event in the overview`

### Task 2: Check it in real browsers

**Files:**
- Create: `web/e2e/return.spec.ts`

**Interfaces** consumed: only the behaviour from Task 1.

- [ ] **Step 1: Write the tests**

Set `test.use({ serviceWorkers: 'block' })`, otherwise the service worker bypasses `page.route`. Route `/api/events` to 30 events with Czech sample texts and `/api/events/20` to a full `EventDetail`. Keep the install dialog from opening with the same `addInitScript` as in `install.spec.ts`. In each test, scroll event 20 into view, note `window.scrollY` (above 0) and click it.

| Test | Steps and assertions |
|------|------------|
| `browser back returns to the opened event` | `page.goBack()`; event 20 is in the viewport; `scrollY` is within 2 px of the noted value |
| `link above the title returns to the opened event` | the same after clicking "Přehled" inside `main` |
| `header opens the overview at the top` | click "Přehled" in the navigation; the list is visible; `scrollY` is 0 |
| `after a reload the link opens a fresh overview` | `page.reload()`, click "Přehled" inside `main`; URL is `/`; the list is visible; `/api/events` was requested twice |

- [ ] **Step 2: Run them against the changed application**

Start it as described in `docs/operations.md`, then run in `web/`: `npm run e2e`
Expected: PASS on `desktop` and `mobile`, including the existing reader test. If the header test does not end at 0, scroll to the top when `Overview` mounts without a snapshot, and change the `scrollTo` assertion in Task 1 to `(0, 0)`.

- [ ] **Step 3: Commit** `test: check returning to an event in browsers`

## Accepted limits

- Turning the phone while reading an event changes the height of the list, so the position can be off.
- A list left open for hours is still the old one after going back, as the spec says.
