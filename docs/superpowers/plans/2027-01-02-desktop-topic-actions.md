# Desktop Topic Actions Implementation Plan

**Goal:** With a mouse, "more" and "less" are two buttons under the event; touch stays as it is.

**Spec:** `docs/superpowers/specs/2027-01-02-desktop-topic-actions-design.md`

**Approach:** `useFinePointer()` picks one form. `TopicActions` keeps the row with the error, the
confirmation and "Zpět"; while nothing is done it shows either the toggle (touch) or `TopicButtons`.
`EventItem` places that row inside the metadata line (touch) or under it (fine pointer).

## Review Focus

- A hybrid device: the pointer changes while the page is open → the form changes, the confirmation stays.
- The browser has no `matchMedia` or no change events on it → touch form, no crash.
- A double click → one request.
- Keyboard: after "Zpět" or a failure the focus is on the button that was used, not on the other one.
- A click on a button must not open the detail.

## Task 1: Shortened confirmation

Files: `web/src/components/TopicActions.tsx`, `web/src/topicButtons.test.tsx`

- [x] Failing tests: three topics are all named; six give "Příště méně: hokej, sparta praha a další 4."
- [x] Implement `topicList(keywords: readonly string[]): string`.

## Task 2: Buttons with a fine pointer

Files: create `web/src/useFinePointer.ts`; modify `TopicActions.tsx`, `EventItem.tsx`; test
`web/src/topicButtons.test.tsx`

- [x] Failing tests with a stubbed `matchMedia`: buttons without the toggle, one click sends, undo,
      failure, focus, no topics, double click, change of pointer.
- [x] Implement `useFinePointer(): boolean` with `useSyncExternalStore`, and the buttons.

## Task 3: Real layout

Files: `web/e2e/desktop.spec.ts`, `web/e2e/reader.spec.ts`

- [x] Desktop: the row lies under the metadata line, aligned with the title; the event keeps its height
      after the action; the detail does not open.
- [x] The reader test asks for less in whichever form the device has.
