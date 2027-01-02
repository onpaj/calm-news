# Swap the swipe directions in the overview

Date: 2027-01-02.

## Goal

On touch, the two swipes on an event in the overview change places. The owner's words (translated):
"Swap the swipe directions; read should be swipe right, more or less swipe left."

## Current state

Swiping works, in the opposite directions. Nothing of the swap is built.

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
- Pull request #22 (`feature/desktop-topic-actions`) is open and also changes `EventItem.tsx`,
  `TopicActions.tsx` and `topics.test.tsx`. It leaves `Swipe.tsx` and `useSwipe.ts` alone. Whichever
  is merged second may have to resolve conflicts in the tests.

## Open questions

All raised by the agent that wrote this spec, not by the owner.

- Where do the strips go? Default: mirrored with the gesture, so each is uncovered on the side the
  content moves away from: the read label at the left edge, the topic actions at the right edge.
- How does the open strip close by dragging? Default: mirrored too, by a drag to the right. That drag
  only closes the strip and does not mark the event read.
- Should the earlier design documents be edited? Default: leave them as dated records and update only
  `docs/implementation-plan.md`.
- A swipe to the right that starts at the edge of the screen may be taken by the phone as its own "back"
  gesture. Not checked on a device. Default: no special handling; list it in the PR for a check by hand.

## Next step

Settle the open questions with the defaults above, then plan and implement the swap, tests first.
