# A roomier overview on desktop, with a list of categories — design

Date: 2027-01-01. Status: the owner chose the direction (one roomier column plus a category list on
the left), saw the proposals below and handed the remaining decisions to the author.

## Goal

On desktop, the overview should use the space it has: a more generous layout of the news, and a
"jump to category" list to the left of it. The owner's words: "on desktop view, we can make it more
generous, we have plenty of space, we can have some sort of 'jump to category' list on the left of
those news".

## Current state

Nothing of this is built. Paths and facts are from `origin/main` at 2824161.

- `web/src/components/Layout.tsx` puts every page, header and footer included, in one column:
  `mx-auto max-w-2xl px-5 sm:px-8` (672 px with padding, 608 px of content).
- `web/src/pages/Overview.tsx` renders the date, the search form (text, category dropdown,
  "Zobrazit přečtené") and `EventList`. Without a search or category filter, `sections()` groups the
  events and `CategorySection` renders each group as a labelled `<section>` with an `h2`. Sections
  have no stable `id` to link to; the heading id comes from `useId`.
- The server sends up to 3 events per category in the reader's order, for 16 categories. Events of
  an unknown category are in a section with an empty key, shown as "Ostatní" (`categoryLabel` in
  `web/src/labels.ts`).
- With a search or a category filter the list is flat, without sections. The dropdown filters; nothing
  jumps.
- Marking an event as read hides it unless read events are shown, so a section can disappear while
  the reader is on the page. This is animated with view transitions
  (`web/src/viewTransition.ts`, `viewTransitionName` on rows, sections, the end and the version).
- `web/src/components/EventItem.tsx` is the row: verdict moon, text, thumbnail.
  `web/src/components/Photo.tsx` sets the thumbnail to 96 px, 128 px from the `sm` breakpoint.
- `web/src/overviewMemory.ts` restores the list, filters and scroll position after going back from an
  event. The snapshot is matched by the router's `location.key`.
- End-to-end tests run on a desktop and a mobile profile (`web/playwright.config.ts`).

## Design

Chosen by the owner:

```
Domácí   | EKONOMIKA
Ekonomika| Title         [photo]
Sport    | Summary…      [     ]
         | Title         [photo]
```

- The news stays in one column, which is roomier than today.
- A list of categories to jump to is on its left.

The rest was settled by the author, with the owner's permission. It applies from a window width of
1024 px (`lg`); below that, phones included, everything stays as it is.

- **News:** the column is up to 800 px wide, with more space between events and sections. The date and
  the search are in the same column.
- **Photos:** thumbnails are 192 px wide. iROZHLAS photos (160 px) are enlarged by a fifth, which is
  accepted; 160 px thumbnails would avoid it for little gain.
- **Category list:** 160 px wide, 48 px from the news. It starts beside the first section, stays in view while
  scrolling and highlights the section being read. It follows the order of the sections, so the
  reader's own, and contains only categories with events on the page. When it is taller than the
  window, it scrolls by itself.
- **Search or category filter:** the list is hidden, the news stays in place.
- **A section that disappears** because its last event was marked as read leaves the list too.
- **A jump** scrolls at once, without animation, and moves the focus to the heading of the section. It
  does not touch the URL or the history, so the return to an event works as before. Back does not
  undo a jump.
- **The highlighted section** is the last one that has reached the top of the window; at the end of the page
  it is the last one. After a jump it is the chosen one until the reader scrolls, because a short section
  near the end cannot reach the top.
- **The entrance of events** is staggered only for the first few, on all widths. Otherwise an early jump would land on
  a section that is still empty.
- **Header and footer** are as wide as the overview on every page, so the navigation does not shift.
- **The event detail, Nastavení and other pages** keep their content 608 px wide, in the middle.

## Decisions

- **One roomier column for the news.** The owner picked it over two columns. The recommendation they
  accepted gave these reasons: one calm top-to-bottom order suits the digest, and the category list
  already helps with the long page.
- **The category list is on the left of the news, on desktop.** The owner's own request, because there
  is plenty of unused space.

## Rejected options

- **Two columns of events inside each section.** Much less scrolling, but it feels more like a news
  portal, and sections with one or three events leave gaps.

- **A header that follows the width of each page.** It would shift when an event is opened.
- **A header with today's width.** It would line up with nothing on the overview.
- **Jumping through a URL hash.** It creates a history entry, which the return to an event would not match.

## Constraints

- Everything public in the repository is in English; texts of the web app are in Czech (`CLAUDE.md`).
- Returning from an event must still restore the list, filters and scroll position. Jumping through a
  URL hash creates a new history entry and `location.key`, so check it against `overviewMemory.ts`.
- `docs/superpowers/specs/2027-01-01-event-photos-design.md` rules out photos that outweigh the
  headlines and small photos stretched until blurry. Most feed photos are 330–700 px wide; iROZHLAS
  has 160 px and BBC 240 px.
- `UpdateBar` can appear at the top of `Layout` while the reader is on the page and moves everything
  below it. The return to an event compensates for that (`top` in `overviewMemory.ts`); the category
  list and its jumps must work with the bar too.
- The unmerged local branch `feature/topic-preferences` changes `EventItem.tsx` and `Layout.tsx`.
