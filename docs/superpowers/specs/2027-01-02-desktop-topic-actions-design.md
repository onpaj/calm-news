# Topic actions that fit the desktop — design

Date: 2027-01-02. Status: approved by the owner on 2027-01-02, after comparing screenshots of a
prototype.

## Goal

With a mouse, asking for more or less of an event's topics should look and feel like part of the calm
overview. The owner finds the current desktop form "pretty ugly" and asked for it to be thought
through again. They did not say which part bothers them.

## Current state

Built and merged in PR #20; facts are from `origin/main` at d9df4cb. The rules of the feature are in
`2027-01-01-topic-preferences-design.md`.

- Each event with topics has a text button "Více nebo méně takových" in its metadata line, on every
  device. It opens the same strip as a swipe to the right on a phone.
- `web/src/components/EventItem.tsx` is the row. `Swipe.tsx` and `useSwipe.ts` hold the strip and the
  gestures. `TopicActions.tsx` holds the state (`useTopicActions`: idle, menu, done, failed), the
  button with the confirmation line (`TopicActions`), and the two choices (`TopicChoices`).
  `useTopicFocus.ts` keeps the keyboard focus.
- `ReadButton.tsx` is the precedent for a desktop form: with `pointer-fine` it is an icon under the
  moon, in the 2.5rem column on the left; on touch screens it is words.
- The metadata line also holds the verdict, the number of sources and, since PR #19, three scores.
- After an action, the line "Příště méně: hokej, sparta praha. [Zpět]" replaces the button. It
  survives a visit to the event detail (`doneActions` in `overviewMemory.ts`).
- The event detail has no topic actions.

What is wrong with a mouse, seen in screenshots at 1280 px (taken just before PR #19 added scores):

- Opening the strip moves the whole event 96 px to the right, away from the pointer.
- The thumbnail then runs out of the column and is cut off.
- The dark block, as tall as the event, touches the heading of the section and is the heaviest thing
  on the page, for a minor action.
- It takes two clicks, the second one far from the first: button in the text, choices at the left edge.
- The long underlined label repeats on every event.

## Design

With a fine pointer there is no strip and no menu. Two buttons with words have a row of their own under
the metadata line, aligned with the text of the event:

```
 ●    Sparta podepsala útočníka z NHL              [photo]
 ✓    Klub oznámil dvouletou smlouvu …             [     ]
      Potvrzeno · 3 zdroje   ◎ 6  …
      [+ Více takových]  [− Méně takových]
```

- One click sends the action. The confirmation with "Zpět" takes the place of the buttons in the same
  row, which keeps its height when the confirmation fits on one line.
- The buttons are always visible: thin border and muted text, the accent colour on hover. The browser's
  tooltip names the topics the action would move.
- The text button "Více nebo méně takových" is only on touch, with the swipe and the strip as they are.
- A failure shows today's message in the row and the buttons stay.
- After "Zpět" or a failure the focus returns to the button the reader used.
- The confirmation is shortened on every device: with four or more topics it names two and the number
  of the others, "Příště méně: hokej, sparta praha a další 4." There are at most six topics, so the
  number is 2 to 4 and the Czech form is always right.

The form is chosen in code by `(pointer: fine)`, the query behind `pointer-fine`, and not by CSS: only
one form is in the page, so no action exists twice. On a laptop with a touchscreen a finger therefore gets
the buttons too; the swipe to the right does nothing there, the swipe to the left still marks as read.

## Decisions

By the owner:

- **Buttons under the event**, not icons in the left column: under the "Přečteno" icon they would be
  misleading, as if they belonged to it.
- **Always visible, a shortened confirmation, no actions in the event detail.** Proposed with the
  prototype and approved.

## Rejected options

- **Icons under the "Přečteno" icon**, always visible or on hover: misleading, see above.
- **A small popover at the text button.** Two clicks, the long label stays on every event, and it covers
  the heading of the next event.
- **Two text links in the metadata line.** The line is already full.
- **Thumbs up and down.** They read as a rating of the event, not as a wish for its topics.

The cost of the chosen form: events with topics are a little taller, short ones most noticeably.

## Constraints

- Everything stays reachable by keyboard, with a visible focus, and the focus is not lost when a
  control disappears.
- Buttons stay above the stretched link of the event (`relative z-10`), so a click does not open the
  detail.
- No change to the API, the levels or the behaviour on touch. A device can have both inputs: decide by
  the pointer, as `ReadButton` does, not by width.
- An event without topics shows no controls.
- Texts for readers are Czech; code, comments, docs and commits are English. No new npm packages.
- Tests: jsdom has no `matchMedia`, so unit tests get the touch form unless they stub it. The real
  layout is checked in `web/e2e/desktop.spec.ts`.
