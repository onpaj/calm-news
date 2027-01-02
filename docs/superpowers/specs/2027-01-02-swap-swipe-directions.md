# Swap the swipe directions in the overview

Date: 2027-01-02.

## Goal

On touch, the two swipes on an event in the overview change places. The owner's words (translated):
"Swap the swipe directions; read should be swipe right, more or less swipe left."

## Current state

Before this change, swiping worked in the opposite directions:

- `web/src/components/useSwipe.ts`: the gesture. `Direction` is `'left' | 'right' | 'back'`. Left calls
  `onSwipe` (toggle read), right calls `onOpenActions`, and back is the drag to the left that closes the
  open strip. The signs of the distances are built into `directionOf`, `isFarEnough`, `withinStrip` and
  `offsetOf`; an open strip rests at `+COMMIT_DISTANCE_PX`.
- `web/src/components/Swipe.tsx`: the strip with the read label is at the right edge, the strip with the
  topic actions at the left edge.
- `web/src/components/EventItem.tsx`: the only user of `Swipe`. The read swipe toggles, so for a read
  event (shown in search) it returns the event among the unread ones.
- `web/src/components/Layout.tsx`: `overflow-x-clip`, with a comment naming the swipe to the right.
- Tests that fix the directions: `web/src/App.test.tsx` (from "swiping left marks an event read") and
  `web/src/topics.test.tsx` (`SWIPE_LEFT`, `SWIPE_RIGHT`, `openBySwipe` and the tests using them).
- `docs/implementation-plan.md`, line 219, says that a swipe to the right asks for more or less.
- The earlier designs `2027-01-01-read-events-design.md` and `2027-01-01-topic-preferences-design.md`
  describe the old directions.

## Design

- Swipe right: toggles read, by the same rules as the left swipe today.
- Swipe left: opens the strip with "Více takových" and "Méně takových", by the same rules as the right
  swipe today. An event without topics does not swipe left.

Everything else the gesture does (distances, touch and pen only, vertical scrolling, no opening of the
detail, closing by a press outside) was not part of the request and stays as it is.

## Decisions

- Read is the swipe to the right, more or less is the swipe to the left. The owner asked for it on
  2027-01-02; no reason was given.

## Rejected options

None discussed.

## Constraints

- Everything public in the repository is in English; texts of the web app are in Czech (`CLAUDE.md`).
- Pull request #22 (`feature/desktop-topic-actions`) was open when this was designed and was merged first.
  It replaces the strip by buttons where the main pointer is a mouse, and leaves `Swipe.tsx` and
  `useSwipe.ts` alone. Its test "a finger on a device with a mouse opens no strip beside the buttons"
  dragged to the right; it is turned to the left here.

## Approaches

1. **Mirror the gesture in place (chosen).** Swap the meaning of left and right in `useSwipe.ts`, with the
   signs that follow from it, and the sides of the two strips in `Swipe.tsx`. The public props, the names
   and the structure stay. The diff is small, easy to check line by line, and stays clear of the components
   pull request #22 changes.
2. **Name the swipes by what they do** (`read`, `open`, `back`) and multiply distances by one sign constant.
   The next swap would be one line, but nobody asks for one, and every reader of the gesture would have to
   translate through the sign.
3. **Swap the callbacks in `EventItem.tsx` only.** Does not work: the strip with the actions stays open and
   has buttons, the strip with the label does not, so the two swipes are not interchangeable.

## Detailed behaviour

| State | Drag | Result | Offset of the content |
|---|---|---|---|
| closed | right, at least 96 px | toggles read | follows the finger, 0 or more, no upper limit |
| closed | left, at least 96 px, event with topics and no confirmation shown | opens the actions | 0 to -96 px |
| closed | left, otherwise | nothing | 0 |
| open | right, at least 10 px | closes the actions, read is not touched | -96 px to 0 |
| open | left | nothing by the drag | -96 px |

- A press on the content of an open item closes the strip at once, whatever the drag does next. Only a press
  on one of the two actions, or on the button that toggles the strip, leaves it open, so that is where the
  two "open" rows apply. Both as today.
- The direction is decided once per drag, as today. Turning back never triggers the other swipe.
- The strip with the read label is at the left edge, the strip with the actions at the right edge. The
  content of each stays fixed to the outer edge while the strip grows, so it is uncovered, not pushed in.
- Both strips start 4 px lower than the item and end 4 px higher. Only the strip at the left edge, under the
  section heading, needs it, and that is now the read label; before, it was the actions.
- The button "Více nebo méně takových" opens the same strip, so that one also appears at the right edge.
- Where the main pointer is a mouse there is no strip, so a finger on such a device swipes right to toggle
  read and a swipe to the left does nothing.
- The actions stay after the content in the document, so the order of Tab does not change.
- `Layout.tsx` stays as it is. Only content moved to the right can make the page scroll sideways, which is
  now the read swipe, and the comment there is still true.
- Tests: the existing ones are turned to the new directions, with no case dropped. New ones fix the side of
  each strip, and that a read event swiped to the right returns among the unread ones.

## Autonomous decisions

Made by the agent that built this, while the owner was away.

- Approach 1, for the reasons above.
- The strips are mirrored with the gesture (the default). A strip on the other side would be covered by the
  content moving over it.
- The open strip closes by a drag to the right, which does not mark the event read (the default).
- The earlier design documents stay as dated records; only `docs/implementation-plan.md` is updated
  (the default).
- No special handling of the phone's own "back" gesture at the edge of the screen (the default). It needs a
  check by hand on a device.
- The read strip gets the 4 px inset of the actions strip, found in a browser: without it the strip covered
  the descenders of the section heading. The actions strip keeps its own, for headings that reach that far.
- Minor review findings about tests are left for later: the exact thresholds and a drag to the left on an
  open strip have no test of their own, as before.
- Pull request #22 was merged during this work, so `main` was merged into this branch and the one test that
  relied on the old direction was turned here. The dated design of #22 stays as it is.
