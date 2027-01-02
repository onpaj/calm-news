# Pictograms in the navigation of the event detail

Date: 2027-01-02.

## Goal

The owner's words: "use pictograms rather then just text", with a screenshot of the event detail in
which the whole area above the title is marked: the line "Přehled / Světová politika" and the row
"Předchozí", "Přečteno", "Další".

## Current state

No pictograms in this area yet; everything there is underlined or plain text.

- `web/src/pages/Detail.tsx`, `Event`: the line with the link "Přehled" (one step back in history when
  the reader came from the overview) and the category as plain text.
- `web/src/components/DetailActions.tsx`: a three-column grid with "Předchozí", the read button and
  "Další". The read button's label comes from `readLabel` in `web/src/labels.ts`: "Přečteno", or
  "Vrátit mezi nepřečtené" for an event already read. Previous or next is missing at the ends of the
  list; both are missing for an event opened from an e-mail or RSS.
- `web/src/components/Pictogram.tsx`: the app's own set of inline SVG pictograms (16 px, stroke 1.5,
  `aria-hidden`), used for scores and keywords. Its comment says "Always next to the same thing in
  words."
- `web/src/components/ReadButton.tsx`: the overview's read button. With a mouse it is an icon only (a
  check mark, or a return arrow for a read event) with a `title` and a screen-reader label; on touch
  screens it is words. Its SVG paths are inline, not in `Pictogram.tsx`.
- Tests find these controls by accessible name: `web/src/detailActions.test.tsx`,
  `web/src/App.test.tsx`, `web/e2e/detail-actions.spec.ts`. The end-to-end test also checks that the
  buttons are above the title, that the read button has the same box at the next event, and that the
  page does not overflow sideways.

## Design

- "Předchozí" and "Další" are a left and a right chevron alone, on touch screens too. The word stays as
  the accessible name and the `title`. The target is at least 44 px in both directions.
- The read button is a check mark with "Přečteno", or a return arrow with "Vrátit mezi nepřečtené".
- "Přehled" is a list pictogram with the word, so that it is not confused with the chevron for previous.
- The category stays as words only.
- All shapes are in `Pictogram.tsx`; `ReadButton.tsx` takes its check mark and return arrow from there
  and looks the same as before.
- What the controls do, and where they are, stays as it is.

## Decisions

- Use pictograms in the marked area. The owner asked for it on 2027-01-02; no further reason was given.
- Chevrons alone, words kept for "Přehled" and the read button, the same on touch screens. The owner
  chose it on 2027-01-02 from a visual comparison.
- No pictogram for the category. The owner chose it at the same time.

## Rejected options

The owner was shown these and did not choose them:

- A pictogram next to every word. In the mockup the row of a read event did not fit a 360 px phone.
- Pictograms alone everywhere. On touch screens nothing would explain the check mark.
- Pictograms alone with a mouse, words kept on touch screens.
- A pictogram for each category.

## Constraints

- Everything public in the repository is in English; texts of the web app are in Czech (`CLAUDE.md`).
- From `2027-01-01-detail-navigation-design.md`: the row stays above the title, and it is not a `nav`,
  because tests look up a single `navigation` landmark.
- The end-to-end tests need Docker.
