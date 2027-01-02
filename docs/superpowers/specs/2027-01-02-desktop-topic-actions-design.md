# Topic actions that fit the desktop — design

Date: 2027-01-02. Status: proposal. The owner asked for a better desktop UX and has not chosen a
direction yet.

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

Nothing of the design below is built.

## Design

Proposed by the previous session; the owner has not seen it.

With a fine pointer there is no strip and no menu. Two small icon buttons, plus and minus, sit in the
left column under the "Přečteno" icon, in the same size, stroke and colours:

```
 ●    Sparta podepsala útočníka z NHL              [photo]
 ✓    Klub oznámil dvouletou smlouvu …             [     ]
 +    Potvrzeno · 3 zdroje   ◎ 6  …
 −
```

- One click sends the action. Nothing moves; the confirmation line with "Zpět" appears in the
  metadata line, as today, and the two icons go away while it holds.
- The tooltip and accessible name start with "Více takových" or "Méně takových". The tooltip also names
  the topics, so the reader knows what will change before clicking.
- The icons are muted and get the accent colour on hover and focus, like the "Přečteno" icon.
- The text button is hidden with a fine pointer. Touch keeps the button, the swipe and the strip as
  they are.
- A failure shows today's message in the metadata line and the icons stay.

## Decisions

- **The desktop form is to be redesigned.** The owner's request: the current one is ugly.

## Rejected options

None by the owner. Alternatives considered by the previous session, all still open:

- **A small popover at the text button** with the two choices. Nothing moves either, but it keeps two
  clicks and the long label on every event.
- **Two text links in the metadata line**, "Více" and "Méně". Simple, but the line is already full of
  the verdict, sources and scores.
- **Icons only on hover of the event.** The calmest page, but the feature is hard to discover, and the
  keyboard needs a separate rule.
- **Thumbs up and down.** Familiar, but they read as a rating of the event, not as a wish for its topics.

## Constraints

- Everything stays reachable by keyboard, with a visible focus, and the focus is not lost when a
  control disappears.
- Buttons stay above the stretched link of the event (`relative z-10`), so a click does not open the
  detail.
- No change to the API, the levels or the behaviour on touch. A device can have both inputs: decide by
  `pointer-fine`, as `ReadButton` does, not by width.
- An event without topics shows no controls. Short events without a photo must have room for the whole
  left column.
- Texts for readers are Czech; code, comments, docs and commits are English. No new npm packages.
- Tests: unit tests in `web/src/topics.test.tsx` and `returnToEvent.test.tsx` use the text button, and
  jsdom does not apply `pointer-fine`; check the real layout in `web/e2e/desktop.spec.ts`.

## Open questions

All raised by the previous session:

- Which direction: icons in the left column (recommended), the popover, or icons on hover?
- If icons: always visible and muted (recommended), or only on hover and focus?
- Is the confirmation line part of what the owner finds ugly? With six long topics it can wrap to
  several lines; it could name two or three and "a další".
- Should the event detail offer the actions as well? It does not today, and it is outside this goal
  unless the owner wants it.

## Next step

Build a quick prototype of the recommended direction and of the popover, take screenshots of the idle,
chosen and hover states at 1280 px next to the current look, and let the owner choose.
