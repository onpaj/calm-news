# Marking events as read — design

Date: 2027-01-01. Status: behaviour agreed with the owner in conversation on 2027-01-01; the items
under "Calls made while writing" are the author's and still need the owner's confirmation.

## Intent

The overview is a list the reader works through. Today an event stays in it for 24 hours whether the
reader has dealt with it or not. The reader should be able to swipe an event away as read, and the
overview should show only what is left.

## Goals

- Swiping an event left on the overview marks it as read and removes it from the list.
- Read events are hidden by default. A switch on the overview shows them too, greyed out, and a read
  event can be returned to unread.
- Read state belongs to the profile and is stored on the server, so it is the same on every device
  opened with the same access key. No login.
- A read event comes back as unread only when its verification label changes from the one the reader
  saw (for example "Vyvíjí se" → "Sporné"). New articles alone do not bring it back.
- Everything a swipe does can also be done with a button, for mouse and keyboard users and for
  readers who cannot make the gesture.

## Non-goals

- Opening the detail does not mark an event as read. Only the swipe or the button does.
- The e-mail digest, RSS and the MCP tools ignore read state and stay as they are.
- No "mark all as read", no undo toast. (The detail page originally had no read
  marker either; it got one later the same day, at the owner's request.)
- No learning from what the reader marks as read.

## Anti-goals

- A swipe that fights vertical scrolling, or that opens the detail when the finger lifts.
- An event silently disappearing although the server did not save the mark.

## Approaches

1. **Read marks on the server, per profile, remembering the label that was seen (chosen).** A table
   of (profile, event, verdict seen, time). The list query hides an event while a mark exists whose
   verdict equals the event's current verdict. Follows the reader across devices, the server does the
   hiding before the list limit is applied, and "comes back on a new label" needs no extra logic: a
   changed verdict simply stops matching.
2. **Read marks in the browser (localStorage).** No server change, but the marks stay on one device,
   the server cannot refill the top-10 list with unread events, and clearing site data loses them.
   Rejected: the profile already exists to carry exactly this kind of state.
3. **Server marks with a timestamp compared to the last review time.** Would bring an event back on
   every re-review, including those that confirm the same label. Rejected: noisier than the owner
   asked for.

## Design

**Data.** New table `event_reads`: `profile_id`, `cluster_id` (together the primary key), `verdict`
(nullable, the label the reader saw), `read_at`. Both foreign keys cascade on delete, so retention and
deleting a profile clean it up.

**When an event counts as read.** A mark exists for the profile and its `verdict` equals the event's
current verdict (both empty counts as equal).

**API.**

- `PUT /api/events/{id}/read` with `{ "verdict": <the label the client shows, or null> }` → 204.
  Saving again replaces the mark. 404 for an unknown event. The verdict comes from the client on
  purpose: if the label changed between loading the list and swiping, the reader has not seen the new
  one and the event must come back.
- `DELETE /api/events/{id}/read` → 204, also when there was no mark.
- `GET /api/events` hides read events and gains `includeRead=true`, which returns them too. Every
  item carries `isRead`.

**Web.**

- Touch: dragging an item left past 96 px and releasing marks it read (or unread, on an item that is
  already read). A shorter drag springs back. Vertical scrolling is untouched, and a drag never opens
  the detail.
- Every item has a text button: "Přečteno" on an unread item, "Vrátit mezi nepřečtené" on a read one.
- The item leaves the list at once; if the server refuses, it comes back and a message says so.
- A checkbox "Zobrazit přečtené" next to the category filter. Off on every visit.
- The list is not refilled after a swipe; further unread events appear on the next load.

## Calls made while writing

- The first label counts as a change: an event swiped while "Neověřeno" comes back once it is
  verified.
- A text search always includes read events (greyed), so that searching for something already read
  does not answer "nothing found".
- When two events are merged, the mark of the dropped one is lost; the merged event is shown again
  unless it was marked itself.
- The swipe is written by hand on pointer events (about 60 lines) instead of adding a gesture
  library; the web app has three runtime dependencies and the gesture is one direction on one element.
- Mouse dragging does not swipe; it would fight text selection. The button covers it.

## Left to the builder

Styling of the read state and of the strip revealed under a dragged item, within the existing palette
and the `prefers-reduced-motion` rule already used by `.rise`.
