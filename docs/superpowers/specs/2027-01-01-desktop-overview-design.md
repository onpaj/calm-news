# A roomier overview on desktop, with a list of categories — design

Date: 2027-01-01. Status: the owner chose the direction (one roomier column plus a category list on
the left). The details below have not been approved as a written design.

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

Proposed by the author in the conversation. The owner picked the column without commenting on these:

- The column is about 800 px wide, with larger photos and more space between events.
- The category list stays in view while scrolling and highlights the section being read.
- It follows the reader's own category order and contains only categories with events on the page.
- It is hidden when a search or a category filter is active, because there are no sections then.
- Phones stay as they are.
- The event detail and Nastavení keep their current width, since they are for reading and forms.

## Decisions

- **One roomier column for the news.** The owner picked it over two columns. The recommendation they
  accepted gave these reasons: one calm top-to-bottom order suits the digest, and the category list
  already helps with the long page.
- **The category list is on the left of the news, on desktop.** The owner's own request, because there
  is plenty of unused space.

## Rejected options

- **Two columns of events inside each section.** Much less scrolling, but it feels more like a news
  portal, and sections with one or three events leave gaps.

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

## Open questions

All raised by the author; the owner has not decided them:

- Do the proposed points under Design match what the owner wants?
- From which window width the list appears. Proposal: from about 1024 px (`lg`), with today's layout
  below it.
- The exact column width, photo size and spacing. Proposal: thumbnails of about 192 px, checked
  against the small sources above.
- Whether the header and footer line up with the wider overview or keep today's width. Changing the
  header's width between pages would make it shift.
- What the list does when a section disappears because its last event was marked as read. Proposal:
  the category leaves the list together with the section.

## Next step

Confirm the proposed points and the open questions with the owner, update this document, then write
the implementation plan in `docs/superpowers/plans/`.
