# Marking as read, and previous/next, in the event detail

Date: 2027-01-01. Status: the owner asked for both features and said "go ahead" to the outline given
in the conversation. A first implementation was being written when the owner moved the work to this
workspace. It is uncommitted and unverified.

## Goal

The owner's words: "on a news detail i have no option to mark it as read. Also 'next' and 'prev' news
detail buttons would be nice".

## Current state

Branch `feature/detail-navigation`, created from `origin/main` at 2824161.

What `origin/main` has:

- `PUT` and `DELETE /api/events/{id}/read` exist. The list returns `isRead`; the detail does not.
- `web/src/useReadToggles.ts` marks optimistically in the overview and undoes a refused mark.
- `web/src/overviewMemory.ts` restores the list, filters and scroll position, matched by the router's
  `location.key`. The link "Přehled" above the title goes one step back in history.
- `EventQuery.ReadIdsAsync` counts a mark only while the event keeps the label the reader saw.

Uncommitted in this workspace:

- Tests: `web/src/detailActions.test.tsx` (9 tests; all failed before the implementation, as
  intended) and `Detail_says_whether_this_reader_has_read_the_event_with_its_current_label` in
  `tests/CalmNews.Tests/Integration/ApiTests.cs` (never seen running).
- Server: a nullable `IsRead` on `EventDetailDto`, set only in `EventEndpoints.DetailAsync`. It is
  meant to be left out of the MCP answer, which uses the same DTO.
- Web: new `eventOrder.ts` and `components/DetailActions.tsx`; changes in `useReadToggles.ts`,
  `overviewMemory.ts`, `labels.ts`, `EventItem.tsx`, `Overview.tsx` and `Detail.tsx`.
- Docs: `docs/implementation-plan.md` and the non-goal in `2027-01-01-read-events-design.md`.

The command that made the implementation edits and then ran the type check, all tests, the build and
`dotnet format` was interrupted. The edits are on disk, but no result of those checks was seen.

Not done: end-to-end tests, a look at the page in a browser, code review, commits.
`web/node_modules` is installed.

## Design

How the uncommitted code works:

- A bar sticks to the bottom of the window in the detail: "Předchozí", the read button ("Přečteno" /
  "Vrátit mezi nepřečtené"), "Další". There is no link at either end of the list.
- The overview puts the ids of the events on the page, in order, into the history state of the link.
  Previous and next follow that order, including a search or filter. It survives a reload.
- Stepping replaces the history entry, so the overview stays one step back.
- Marking in the detail updates the remembered overview, so the event is hidden on return without a
  request. A refused mark forgets the remembered overview. If the reader has already returned, the
  overview shows the event again with the error message.

## Decisions

- The detail gets a way to mark the event as read, and previous/next buttons. Both are the owner's
  request. The first reverses the non-goal "no read marker on the detail page" in
  `2027-01-01-read-events-design.md`.
- The owner answered "go ahead" to an outline that said: previous/next follow the overview's order,
  including a filter or search; events opened from an e-mail or RSS have no such buttons; "Přehled"
  still returns to the reader's place after several steps, without the events they have read.

## Rejected options

None rejected by the owner. The author chose history state over the in-memory overview snapshot for
the order, because the snapshot is lost on reload and after a refused mark.

## Constraints

- Everything public in the repository is in English; texts of the web app are in Czech (`CLAUDE.md`).
- MCP, RSS and the e-mail digest ignore read state.
- The unmerged branch `feature/detail-scores` changes `Detail.tsx`, `Dtos.cs`, `EventEndpoints.cs`,
  `labels.ts` and `ApiTests.cs`; `feature/topic-preferences` changes `EventItem.tsx`. Expect small
  conflicts.
- Existing unit and end-to-end tests look up a single `navigation` landmark, so the bar is not a `nav`.
- The .NET integration tests and the end-to-end tests need Docker.

## Open questions

All are the author's calls, which the owner has not decided:

- Marking as read stays on the page. The alternative is going straight to the next event. The owner
  was asked how they go through the news and answered only "go ahead".
- One bar fixed to the bottom of the window, rather than buttons at the top or the end of the text.

## Next step

Review the uncommitted changes, then run the type check, the web tests, the .NET tests and
`dotnet format`, and fix what fails.
