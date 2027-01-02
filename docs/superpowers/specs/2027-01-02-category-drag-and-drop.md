# Reorder categories by drag and drop

Date: 2027-01-02.

## Goal

In Settings, the reader changes the order of the categories by dragging rows, instead of pressing the
↑ and ↓ buttons.

## Current state

Nothing of the drag and drop is built. What exists:

- `web/src/pages/Settings.tsx`: `CategoryList` renders one `<li>` per category with the label, the
  weight select and two `MoveButton`s ("Posunout Sport výš" / "níž"). The first row's ↑ and the last
  row's ↓ are disabled. Each press moves the category one place; there are 16 categories.
- `web/src/categoryOrder.ts`: `fullOrder` fills in missing categories; `move(order, key, by)` swaps a
  category with its neighbour (`by` is -1 or 1). Used only by `CategoryList`.
- The new order goes into `profile.thresholds.categoryOrder` and is saved with "Uložit nastavení".
  The API and its validation already accept any order.
- `web/src/pages/settingsHelp.tsx`: `CATEGORIES_HELP` starts with "Šipkami určíš, v jakém pořadí…".
- Tests that use the arrows: `web/src/App.test.tsx` (moving up and saving, the disabled ends, a hidden
  category), `web/src/categoryOrder.test.ts`, `web/e2e/reader.spec.ts` (reads the order from the names
  of the ↑ buttons, and clicks one).
- `web/package.json` has no drag-and-drop library. `web/src/components/useSwipe.ts` handles
  horizontal pointer swipes on events; it is not a sortable list.

## Design

- The two arrow columns (marked in the owner's screenshot) go away, and rows are reordered by
  dragging.
- The rest of the row and the way the order is saved stay as they are.
- `CATEGORIES_HELP` no longer mentions arrows.
- The tests listed above move to the new interaction.

How a row is grabbed, and the keyboard alternative, are under Open questions.

## Decisions

- Drag and drop replaces the ↑ / ↓ buttons. The owner asked for it on 2027-01-02, pointing at the two
  arrow columns; no further reason was given. This overrides the non-goal "No drag and drop" in
  `2027-01-01-category-sections-design.md` and the same line in the plan
  `docs/superpowers/plans/2027-01-01-category-sections.md`.

## Rejected options

None discussed.

## Constraints

- Repository content is in English; texts shown to readers, including accessible names and
  announcements, are in Czech (`CLAUDE.md`).
- Hidden categories ("Skrýt") stay in the list and can be moved.

## Open questions

The owner has not discussed these. All of them, and the suggestions, come from the author of this spec.

- **Without dragging:** removing the arrows leaves keyboard and screen-reader users, and people who
  cannot drag, with no way to reorder. Suggestion: a focusable handle that also moves the row with the
  arrow keys and announces the new position. That alone does not cover a pointer user who cannot drag
  (WCAG 2.5.7).
- **What is dragged:** a handle on the right, where the arrows are, or the whole row. Suggestion: a
  handle, so that touch scrolling and the weight select keep working.
- **Library or own code:** suggestion: compare a maintained sortable library (such as dnd-kit) with a
  small pointer-event implementation, checking React 19 support and bundle size. Native HTML
  drag and drop is a poor fit because of its touch support.

## Next step

Settle the open questions with the owner, then write a failing test for reordering in Settings.
