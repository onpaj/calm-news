# Desktop overview implementation plan

> **For agentic workers:** use superpowers:executing-plans to implement this plan task by task.

**Goal:** On desktop, show the news in one roomier column with a list of categories to jump to on its left.

**Architecture:** `Layout` gets wider from `lg`; a layout route keeps every page but the overview narrow. A new
`CategoryNav` component lies in the empty space left of the news, takes the sections that are drawn and finds the
one being read from their positions. Nothing goes through the URL.

**Tech stack:** React 19, React Router, Tailwind 4, Vitest, Playwright. No new dependencies.

**Spec:** `docs/superpowers/specs/2027-01-01-desktop-overview-design.md`

## Global constraints

- Everything applies from `lg` (1024 px). Below it the page does not change.
- News up to 800 px, list 160 px, gap 48 px, thumbnails 192 px, other pages 608 px.
- Texts of the app are Czech, everything else English.

## Review focus

- A jump to a short section near the end highlights that section, not the last one.
- Opening an event after a jump and going back restores the position.
- 16 categories in a low window: the last one can still be reached.
- Marking the last event of a section as read removes the category from the list.
- No horizontal overflow at exactly 1024 px.

### Task 1: Widths

**Files:** modify `web/src/App.tsx`, `web/src/components/Layout.tsx`, `web/src/components/Photo.tsx`,
`web/src/components/EventItem.tsx`, `web/src/pages/Overview.tsx`; test `web/e2e/desktop.spec.ts`

**Produces:** `NarrowPage()` in `Layout.tsx`, a layout route around all pages but the overview.

- [x] Write failing e2e tests: the news are 800 px wide at 1280 px; the header is equally wide and in the same place on
  the overview and on an event; the detail is 608 px wide; thumbnails are 192 px; at 1023 px the news are 608 px and
  the list is hidden; no overflow at 1024 px.
- [x] Implement with `lg:` classes and run them.

### Task 2: Category list

**Files:** create `web/src/components/CategoryNav.tsx`; modify `web/src/pages/Overview.tsx`; test
`web/src/categoryNav.test.tsx`, `web/e2e/desktop.spec.ts`

**Produces:** `CategoryNav({ categories }: { categories: string[] })`, `sectionId(category: string): string`.

- [x] Write failing unit tests: the list has the categories in the order of the sections, "Ostatní" included; it is
  missing with a search or a category filter; a category leaves with its last unread event; a jump focuses the heading.
- [x] Write failing e2e tests for the review focus, for the list staying in view and for the highlight following scrolling.
- [x] Implement, then run `npm test`, `npm run build` and `npm run e2e`.
