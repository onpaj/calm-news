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

- Each row ends with a handle (⠿, at least 44 px) where the arrows were. Only the handle starts a drag, so
  touch scrolling and the weight select keep working in the rest of the row.
- The handle is a button. With the keyboard it picks the row up, moves it with the arrow keys and drops
  it; the new position is announced in Czech.
- Pressing the handle without dragging opens a small menu: one place up, one place down, to the top, to
  the bottom. Moves that would do nothing are disabled.
- Dragging uses `@dnd-kit/core` and `@dnd-kit/sortable`.

## Decisions

- Drag and drop replaces the ↑ / ↓ buttons. The owner asked for it on 2027-01-02, pointing at the two
  arrow columns; no further reason was given. This overrides the non-goal "No drag and drop" in
  `2027-01-01-category-sections-design.md` and the same line in the plan
  `docs/superpowers/plans/2027-01-01-category-sections.md`.

- The owner chose on 2027-01-02: the keyboard and a menu on the handle as the alternative to dragging
  (WCAG 2.5.7), a handle on the right, and the stable dnd-kit.

## Rejected options

- **Keyboard alternative without the menu:** leaves out pointer users who cannot drag.
- **Dragging only:** keyboard and screen-reader users would lose reordering.
- **Dragging the whole row:** needs a long press on touch screens and an exception for the select.
- **Own pointer code:** dragging, edge scrolling, keyboard moves and announcements would be ours to
  maintain.
- **`@dnd-kit/react` 0.5.4:** still 0.x and about 39 kB gzipped, against about 15 kB for the stable
  packages. The stable ones were last released in December 2024; their peer range allows React 19.

## Constraints

- Repository content is in English; texts shown to readers, including accessible names and
  announcements, are in Czech (`CLAUDE.md`).
- Hidden categories ("Skrýt") stay in the list and can be moved.

## Open questions

None.

## Next step

Write a failing test for reordering in Settings.
