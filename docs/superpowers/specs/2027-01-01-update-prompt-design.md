# Prompt to refresh to a new version — design

Date: 2027-01-01. Status: approved by the owner on 2027-01-01. Builds on the
[app version](2027-01-01-app-version-design.md).

## Intent

A phone has no forced reload, so an installed app can keep running an old version. The app should
notice a newer one and offer to switch to it.

**Cause.** The new service worker downloads in the background but waits until every window of the app
is closed; a plain reload keeps the old version. The browser also looks for a new version mainly when
a page loads, which an app returning from the background does not do.

## Goals

- The app looks for a new version when it starts, when it returns to the foreground, and every hour.
- Once the new version is downloaded, a bar at the top of every page offers it.
- One tap switches to it. Closing and reopening the app does too.

## Non-goals

- No list of changes, no "later" button, no forced update, no changes to the server.

## Anti-goals

- A page that reloads by itself, including another tab than the one where the reader tapped.
- A bar on the very first visit, or a button that leaves the old version running.

## Approaches

1. **A bar with a button (chosen by the owner).** Costs one tap, never interrupts.
2. **Reload automatically.** No tap, but can interrupt reading or changing settings.
3. **Compare the running version with `/version`.** Also reacts to deployments that leave the web app
   unchanged, and a plain reload would still be served the old version from the cache.

## Design

    Je tu nová verze.   [Obnovit]

The bar is part of the page, above the header, and covers nothing. It stays until the reader taps
"Obnovit", which activates the waiting service worker and reloads the page once it is active.

## Calls made while writing

- The service worker is registered by a small module of our own, not by the plugin's helper: that one
  does not reload when the update arrives during the first visit, and reloads other tabs as well.
- A failed check (offline) is ignored; the next one comes with the next return to the app.
- The version number is part of the web bundle, so every released version shows the bar, even one that
  changed only the server.
- The release that introduces the bar cannot announce itself: the old app has to be closed once more.

## Testing

- Unit: first visit, update found, update already waiting, return to the foreground, hourly check,
  offline, no service worker support, activation before reload, already activated from another tab.
- End to end: a changed service worker shows the bar and the button switches to it.
- By hand: the installed app on a phone, across two deployments.
