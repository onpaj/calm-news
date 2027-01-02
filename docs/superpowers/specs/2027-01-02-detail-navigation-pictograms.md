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

- The controls in the marked area get pictograms instead of being text only.
- What the controls do, and where they are, was not part of the request and stays as it is.

Whether words stay beside the pictograms, and which pictograms to use, are under Open questions.

## Decisions

- Use pictograms in the marked area. The owner asked for it on 2027-01-02; no further reason was given.

## Rejected options

None discussed.

## Constraints

- Everything public in the repository is in English; texts of the web app are in Czech (`CLAUDE.md`).
- From `2027-01-01-detail-navigation-design.md`: the row stays above the title, and it is not a `nav`,
  because tests look up a single `navigation` landmark.
- The end-to-end tests need Docker.

## Open questions

For the owner:

- "Rather than just text" can mean a pictogram next to each word, or a pictogram alone. Which one, and
  is it the same on touch screens, where there is no tooltip?
- Does the category ("Světová politika") get a pictogram too? It is inside the marked area, but it is
  not a control, and there are 16 categories, none of which has a pictogram today.

Suggestions of the author of this spec, not decided:

- Left and right arrows or chevrons for previous and next; the check mark and return arrow from
  `ReadButton.tsx` for the read button, shared rather than copied; a list, grid or house for "Přehled",
  so that it is not confused with the arrow for previous.
- If words are dropped, keep them as the accessible name and `title`, and keep the touch targets at
  least as tall as now. The existing tests would then still find the controls.

## Next step

Ask the owner the two questions above, then write the tests and implement.
