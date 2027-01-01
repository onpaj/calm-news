# Returning to the event in the overview — design

Date: 2027-01-01. Status: approved by the owner on 2027-01-01.

## Intent

Going back from an event should land on the item the reader opened, not at the top of the overview.

## What exists today

`Overview` unmounts when an event opens and loads its events again on return. While they load, the
page is too short to scroll, so the position is lost. The search text and the category are lost too.

## Goals

- The browser's back button or gesture, and the "Přehled" link above the event title, return to the
  same list, filters and scroll position, without the entrance animation.
- "Přehled" and the logo in the header open a fresh overview at the top.

## Non-goals

- No refresh of the restored list: nothing moves under the reader. New events appear after opening
  "Přehled" from the header or reloading.
- Nothing survives a reload. After one, or when the event was opened from a direct link, the reader
  gets a fresh overview.
- No changes to the server.

## Approaches

1. **Remember the last overview in memory and show it again (chosen by the owner).** Immediate, and
   the opened item is always there.
2. **The router's scroll restoration.** Needs a different router setup, and the list would still have
   to load before the page could scroll.
3. **Remember only the event's ID and scroll to it after loading.** Flickers, and fails when the event
   has dropped out of the list.

## Design

One snapshot of the overview is kept in memory: events with their read marks, search text, category,
"Zobrazit přečtené" and scroll position. It is used only when the reader goes back to the overview. It
is dropped when settings are saved, when a read mark changes, and when the server refuses a mark, so
that it never shows something untrue. The link above the event title goes back in
history when the event was opened from the overview; otherwise it is an ordinary link to `/`.

## Testing

- Unit: back restores the list, filters and position without another request; the header link loads
  again; a directly opened event links to a fresh overview.
- End to end: the position after going back, on the desktop and mobile profiles.

## Left to the builder

Names, and where the snapshot lives. Later features that change the list must also drop the snapshot.
