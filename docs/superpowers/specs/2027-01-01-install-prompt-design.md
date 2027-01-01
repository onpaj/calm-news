# Prompt to install on the phone — design

Date: 2027-01-01. Status: approved by the owner on 2027-01-01, including the items under "Calls made
while writing".

## Intent

The web app can already be installed on a phone (manifest, icons, service worker), but nothing tells
readers so. Installing should be easy to discover and take as few steps as the phone allows.

## Goals

- On the first run on a phone, a dialog offers to add the overview to the home screen.
- After the dialog is dismissed, installing stays available from a quiet line at the end of the
  overview and from Nastavení.
- On Android the button opens the system install dialog. On iPhone and iPad, where no such API
  exists, it shows a short instruction.

## Non-goals

- No prompt on desktop computers.
- No push notifications, app store packages, or changes to the server.
- No measuring of how many readers install.
- No help with signing in inside the installed app: the owner installed it from Edge on an iPhone and
  reported that it worked.

## Anti-goals

- A dialog that comes back after it was dismissed, or that covers an error or the invitation page.
- A button that does nothing because the browser cannot install.

## Approaches

1. **A dialog on the first run, then a quiet line and an entry in Nastavení (chosen by the owner).**
   Every reader sees it once, and it stays within reach afterwards. Costs one interruption.
2. **Only the quiet line and Nastavení.** Never interrupts, but is easy to overlook.
3. **Only Nastavení.** The calmest, but few readers would find it.

All are built on the browser's own install event. A library would add a dependency for one event and
one dialog.

## Design

**When installing is possible.** One of three states, shared by all three places:

- `prompt`: an Android browser has fired `beforeinstallprompt`. The event is kept for the button. It
  can fire before React renders, so the listener is registered when the app starts.
- `instructions`: an iPhone or iPad, in any browser.
- `unavailable`: everything else, including the already installed app (`display-mode: standalone` or
  `navigator.standalone`). Nothing is shown.

**Dialog.** Opens over the overview once its events have loaded, if installing is possible and the
dialog has not been shown on this device before.

    Měj přehled po ruce
    Přidej si ho na plochu. Otevře se jako aplikace.

    [Přidat na plochu]   Teď ne

- On Android, "Přidat na plochu" opens the system install dialog.
- On iPhone and iPad, the dialog shows the instruction right away instead of that button: "V prohlížeči
  klepni na Sdílet a vyber Přidat na plochu." Its only button is "Rozumím".
- "Teď ne", "Rozumím", Escape and declining the system dialog all count as dismissing.

**End of the overview.** After the dialog was dismissed, from the next visit on, a line below "To je
vše podstatné. Hezký den.": "Přehled můžeš mít na ploše jako aplikaci." with "Přidat na plochu" and
"Teď ne". Here "Teď ne" hides the line on this device for good. Not shown in filtered results.

**Nastavení.** "Přidat na plochu" in the section "Jinde než v tomhle prohlížeči" whenever installing
is possible, regardless of what was dismissed.

In the line and in Nastavení, the button shows the same instruction in place on iPhone and iPad.

**Remembering.** Two flags in `localStorage`: the dialog was shown, the line was hidden. They belong to
the device, not to the profile, because installing does too. If storage is not available, neither the
dialog nor the line is shown, so that they cannot nag; Nastavení still works.

**After installing.** On `appinstalled` everything disappears in the open page.

## Calls made while writing

- "First run" means the first time the overview loads on a device, not the moment of accepting the
  invitation, so the reader sees the overview behind the dialog. Existing readers get it once too.
- If Android fires the install event late, the dialog opens then, but only while the overview is on
  screen. Otherwise it waits until the reader comes back to the overview, even without a page reload.
- An installed app cannot be detected from a normal iPhone browser tab, so a reader who installed it
  and returns to the browser can still see the line until they hide it.
- Browsers built into chat apps may have no "Přidat na plochu" in their Share menu. They cannot be
  recognised reliably, so the instruction says "V prohlížeči" and nothing more.

## Testing

- Unit: Android, iPhone, desktop, already installed, dismissed dialog, hidden line, no storage,
  filtered results, failed overview.
- End to end: a test of its own covers the dialog, the line and Nastavení on iPhone, and the dialog on
  Android. The existing reader test ignores the browser's install event, whose timing is not predictable.
- By hand: the real system dialog on an Android phone, and the instruction on an iPhone.

## Left to the builder

Styling within the existing palette, and the focus handling of the dialog (the native `<dialog>`
element is preferred).
