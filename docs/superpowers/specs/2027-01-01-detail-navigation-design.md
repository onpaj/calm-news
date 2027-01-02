# Marking as read, and previous/next, in the event detail

Date: 2027-01-01. Status: implemented and tested on `feature/detail-navigation`.

## Goal

The owner's words: "on a news detail i have no option to mark it as read. Also 'next' and 'prev' news
detail buttons would be nice".

## Starting point

- `PUT` and `DELETE /api/events/{id}/read` existed. The list returned `isRead`; the detail did not.
- `web/src/useReadToggles.ts` marked optimistically in the overview and undid a refused mark.
- `web/src/overviewMemory.ts` restored the list, filters and scroll position, matched by the router's
  `location.key`. The link "Přehled" above the title goes one step back in history.
- `EventQuery.ReadIdsAsync` counts a mark only while the event keeps the label the reader saw.

## Design

- A row above the title holds "Předchozí", the read button ("Přečteno" / "Vrátit mezi nepřečtené")
  and "Další". It scrolls with the page. There is no link at either end of the list.
- "Přečteno" goes to the next event. At the last event, or one opened from an e-mail or RSS, it stays
  on the page, and so does "Vrátit mezi nepřečtené". A mistaken mark is undone through "Předchozí".
- The overview puts the ids of the events on the page, in order, into the history state of the link.
  Previous and next follow that order, including a search or filter. It survives a reload.
- Stepping replaces the history entry, so the overview stays one step back.
- An event opened from the overview or by stepping starts at its top, where the buttons are. Going back
  and reloading leave the position to the browser.
- Marking in the detail updates the remembered overview, so the event is hidden on return without a
  request. A refused mark forgets the remembered overview. If the reader has already returned, the
  overview shows the event again with the error message. If they have stepped to another event, the
  page there says that a change to another event was not saved, even if that event does not load.
- An event with a change still being saved is loaded only after the server has answered.
- The second click of a double click does not mark, because the next event's button is in the same place.
- The detail API returns `isRead`; the MCP answer, which uses the same DTO, leaves it out.

## Known limits

- The overview returns to the same scroll offset. If the reader marked events above the one they
  opened, the rows below have moved up by then, so they land a little further down the list.
- Offline, or when the server takes over 8 seconds, the service worker answers with the last loaded
  detail, which can have an older read mark, or none if it was cached before this release.
- Stepping to another event does not move the keyboard focus to it; no navigation in the app does.

## Decisions

- The detail gets a way to mark the event as read, and previous/next buttons. Both are the owner's
  request. The first reverses the non-goal "no read marker on the detail page" in
  `2027-01-01-read-events-design.md`.
- The owner answered "go ahead" to an outline that said: previous/next follow the overview's order,
  including a filter or search; events opened from an e-mail or RSS have no such buttons; "Přehled"
  still returns to the reader's place after several steps, without the events they have read.
- Asked about the first implementation, the owner chose that marking goes to the next event, and that
  the buttons are at the top.

## Rejected options

Rejected by the owner: staying on the page after marking; a bar fixed to the bottom of the window;
buttons at the end of the text.

The author chose history state over the in-memory overview snapshot for the order, because the
snapshot is lost on reload and after a refused mark.

## Constraints

- Everything public in the repository is in English; texts of the web app are in Czech (`CLAUDE.md`).
- MCP, RSS and the e-mail digest ignore read state.
- The unmerged branch `feature/topic-preferences` changes `EventItem.tsx`. Expect small conflicts.
- Existing unit and end-to-end tests look up a single `navigation` landmark, so the row is not a `nav`.
- The .NET integration tests and the end-to-end tests need Docker.
