# Overview grouped by category, in the reader's order — design

Date: 2027-01-01. Status: approved by the owner on 2027-01-01.

## Intent

The overview is one flat list of at most 10 events, most significant first. The owner wants it
grouped by category, with each reader deciding the order of the categories and able to hide a whole
category.

## What exists today

- Every event is scored against the 16 fixed categories in `TriageCategories.All`; the one with the
  highest value is its main category (`EventQuery.MainCategory`).
- `Thresholds.Categories` in the profile holds a weight per category. Weight 0 ("Skrýt" in Settings)
  already hides a category on the web, in the e-mail, in RSS and in MCP.
- `EventQuery.FindAsync` is the one place that lists events for the web, the digest and MCP.

So hiding is done. The new parts are the grouping and the per-reader order.

## Goals

- The web overview shows one section per category, in the reader's order. A section holds the
  category's 3 most significant events of the last 24 hours that pass the reader's thresholds.
  A category with no such event has no section.
- The reader sets the order in Settings, by moving categories up and down.
- The e-mail digest is grouped the same way.
- A profile that never set an order behaves as if it had the default order (the order of
  `TriageCategories.All`).

## Non-goals

- No new categories, no renaming, no categories defined by readers.
- RSS and MCP stay flat lists.
- Search results and the category dropdown on the overview stay as they are: a flat list by
  significance.
- No drag and drop.
- No separate "hide" switch. "Skrýt" in the weight select stays the way to hide.

## Anti-goals

- A reader losing events they see today only because of the grouping. Grouping may add events
  (3 per category instead of 10 in total) but must not apply any new filter besides the cap of 3.

## Approaches

- **A. Headings on the same 10 events.** Smallest change, but most groups have one event and a
  category outside the top 10 does not appear.
- **B. A section per category, top 3 each.** Longer page (typically 10–20 events), each section is a
  fair picture of its category. **Chosen by the owner.**
- **C. B with a "top stories" block first.** Keeps the biggest story on top whatever the order, at
  the cost of one more concept and of keeping events from repeating.

## Design

All of this section is the author's call unless marked as the owner's.

**Profile.** `Thresholds` gets `CategoryOrder`, a list of category keys. It lives in the existing
`thresholds` jsonb column, so there is no migration. Categories missing from the list follow the
listed ones in the default order; this covers old profiles and categories added later.
`Validate()` rejects unknown keys and duplicates, with Czech messages like the existing ones.

**Grouping.** One pure function in `CalmNews.Core/Profiles` takes events that already passed the
thresholds, the order and the cap, and returns sections (category key + its events, most
significant first). An event with no categories goes to a last section with an empty key, shown as
"Ostatní". The cap is a named constant, 3.

**API.** `GET /api/events` without `q` and `category` returns the sectioned events as the same flat
array of `EventSummaryDto`, ordered section by section; the web starts a new section whenever
`category` changes. 16 categories × 3 stays under the existing `MaxEvents` of 50. With `q` or
`category` the response is as today. MCP keeps calling the flat query.

**Web overview.** Category names are `h2` headings, event titles under them become `h3`. The
category is dropped from the line under each event in the grouped view, and kept in search results.

**Settings.** The "Kategorie" list becomes one column in the reader's order (the owner's choice:
up/down). Each row has the label, ↑ and ↓ buttons with accessible names ("Posunout Sport výš"),
and the existing weight select. The first row's ↑ and the last row's ↓ are disabled. Hidden
categories stay in the list so they can be shown again. The order is saved with the existing
"Uložit nastavení" button. `CATEGORIES_HELP` gets a sentence about the order.

**E-mail digest.** `DigestStep.CreateAsync` picks up to 3 not yet seen events per category instead
of 10 in total, and stores their ids in section order. `DigestEmail.Render` prints a heading per
category. RSS reads the same stored ids and stays a flat list.

**Tests.** Unit tests for the grouping function and the new validation; integration tests for
`/api/events` (sectioned, and flat with `q`) and for the digest; web tests for the grouped overview
and for moving a category in Settings; the Playwright reader flow updated.

## Consequences to accept

- The overview and the e-mail can be longer than today: up to 3 events for every category that is
  not hidden. The thresholds and "Skrýt" remain the way to shorten them.
- The day's most significant event is wherever its category is in the reader's order, not
  necessarily on top.

## Left to the builder

- Names of the new function, constant and method, and whether sectioning is a new `EventQuery`
  method or an option of `EventFilter`.
- The exact look of the headings and of the ↑ ↓ buttons, within the existing style.
