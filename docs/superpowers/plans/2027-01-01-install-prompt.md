# Install Prompt Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** On the first run on a phone, a dialog offers to add the overview to the home screen; once dismissed, the offer stays at the end of the overview and in Nastavení.

**Architecture:** One small store outside React (`install.ts`) listens to the browser's install events from the start of the app and holds two things: whether installing is possible, and what this visit should offer. Three small components read it through `useSyncExternalStore`. Nothing changes on the server.

**Tech Stack:** React 19, Tailwind 4, native `<dialog>`, Vitest + Testing Library (jsdom), Playwright.

**Spec:** `docs/superpowers/specs/2027-01-01-install-prompt-design.md`

## Global Constraints

- Code, comments, commit messages and docs are English. Texts shown to readers are Czech, exactly as written in this plan.
- No new npm packages. No inline scripts (the content security policy forbids them).
- State is never mutated in place; the store replaces its snapshot object.
- Never `console.log`. A storage or prompt failure is handled as described, not swallowed without a comment saying why.
- `npm test` and `npm run build` (runs `tsc`) in `web/` must pass.
- Commit format: `<type>: <description>`, no attribution lines.
- The read events work on another branch also changes `Overview.tsx`. Find the places by component name, not by line number, and keep the edits there small.

## Review Focus

1. The install event arrives before React renders, or long after the overview loaded: the dialog opens in both cases. → Task 1 `keeps an install event fired before anything subscribes`, Task 2 `dialog opens when the install event comes late`.
2. The reader leaves with the dialog open (back gesture, reload): it does not open again. → Task 2 `dialog does not open again after leaving the overview`.
3. Storage is blocked: no dialog, no line, no crash; Nastavení still offers installing. → Task 1 `offers nothing when storage is blocked`, Task 3 `settings offer installing when storage is blocked`.
4. The install event can be used only once: after the reader declines the system dialog, no dead button remains. → Task 1 `install event is used once`.
5. An iPad reports itself as a Mac: it gets the instruction, a real Mac gets nothing. → Task 1 state table.

---

### Task 1: The install store

**Files:**
- Create: `web/src/install.ts`
- Modify: `web/src/main.tsx` (call `startInstall()` before `createRoot`)
- Test: `web/src/install.test.ts`

**Interfaces:**
- Produces:

```ts
export type InstallState = 'prompt' | 'instructions' | 'unavailable'
/** What the overview shows on this visit. */
export type InstallOffer = 'dialog' | 'line' | 'none'
export interface Install { state: InstallState; offer: InstallOffer }

export const DIALOG_SHOWN_KEY = 'install-dialog-shown'
export const LINE_HIDDEN_KEY = 'install-line-hidden'

export function startInstall(): () => void  // registers listeners, computes the snapshot; returns a function that removes them and resets it
export function useInstall(): Install
export function getInstall(): Install
export function dialogOpened(): void        // stores DIALOG_SHOWN_KEY, offer becomes 'none' for this visit
export function hideLine(): void            // stores LINE_HIDDEN_KEY, offer becomes 'none'
export function requestInstall(): Promise<void>
```

Rules:

- Before `startInstall()` the snapshot is `{ state: 'unavailable', offer: 'none' }`.
- Installed = `matchMedia('(display-mode: standalone)').matches` or `navigator.standalone === true` → always `unavailable`. jsdom has no `matchMedia`; call it as `window.matchMedia?.(…)`.
- iPhone/iPad = user agent matches `/iPhone|iPad|iPod/`, or contains `Macintosh` while `navigator.maxTouchPoints > 1` → `instructions`.
- `beforeinstallprompt` counts only when the user agent contains `Android`: call `preventDefault()`, keep the event, state becomes `prompt`. On desktop do not call `preventDefault()`, so the browser's own install icon keeps working.
- `appinstalled` → drop the event, state becomes `unavailable`.
- `requestInstall()` drops the kept event first (state becomes `unavailable`), then calls its `prompt()`. A rejected `prompt()` leaves the state `unavailable`; the browser fires a new event when it is ready to offer again.
- The offer is computed once in `startInstall()`: storage cannot be written → `none`; dialog not shown yet → `dialog`; line hidden → `none`; otherwise `line`. Test writing with a throwaway key inside `try`.

- [ ] **Step 1: Write the failing tests.** Stub the user agent and touch points with `vi.spyOn(navigator, 'userAgent', 'get')` / `Object.defineProperty(navigator, 'maxTouchPoints', { value, configurable: true })`, and `matchMedia` with `vi.stubGlobal`. After each test call the function returned by `startInstall()`, clear `localStorage` and restore mocks. Put the shared pieces in `web/src/installTesting.ts`, because Tasks 2 and 3 use them: `ANDROID`, `IPHONE`, `MAC` user agent strings, `useDevice(userAgent: string, maxTouchPoints?: number): void`, `fireInstallEvent(prompt?: () => Promise<unknown>): Event` (dispatches a cancelable `beforeinstallprompt` on `window` inside `act`).

```ts
test.each([
  ['iPhone', IPHONE, 5, 'instructions'],
  ['iPad that reports itself as a Mac', MAC, 5, 'instructions'],
  ['Mac', MAC, 0, 'unavailable'],
  ['Android before the install event', ANDROID, 5, 'unavailable'],
])('state on %s', (_, userAgent, touchPoints, state) => { /* useDevice, startInstall */ expect(getInstall().state).toBe(state) })

test('keeps an install event fired before anything subscribes')
//  Android, startInstall, fireInstallEvent → state 'prompt', event.defaultPrevented true
test('leaves the install event to a desktop browser')
//  MAC with 0 touch points, fireInstallEvent → state 'unavailable', event.defaultPrevented false
test('installed app offers nothing')
//  iPhone with matchMedia matching → state 'unavailable'
test('install event is used once')
//  prompt mock; await requestInstall() twice → mock called once, state 'unavailable'
test('a refused system dialog does not throw')
//  prompt rejects → await expect(requestInstall()).resolves.toBeUndefined()
test('installing withdraws the offer')
//  Android with event, dispatch 'appinstalled' → state 'unavailable'
test('offer goes from dialog to line to nothing over three visits')
//  startInstall → 'dialog'; dialogOpened() → 'none'; stop, startInstall → 'line'; hideLine() → 'none'; stop, startInstall → 'none'
test('offers nothing when storage is blocked')
//  Storage.prototype.setItem throws → offer 'none', and dialogOpened() does not throw
```

- [ ] **Step 2: Run** `npm test -- install` in `web/`. Expected: FAIL, `./install` cannot be resolved.
- [ ] **Step 3: Implement** `install.ts` to the interface and rules above and call `startInstall()` in `main.tsx`. `beforeinstallprompt` is missing from TypeScript's DOM types; declare `interface InstallEvent extends Event { prompt(): Promise<unknown> }` in this file.
- [ ] **Step 4: Run** `npm test && npm run build`. Expected: PASS.
- [ ] **Step 5: Commit** `feat: track whether the app can be installed`.

---

### Task 2: The dialog on the first run

**Files:**
- Create: `web/src/components/Install.tsx`
- Modify: `web/src/pages/Overview.tsx` (component `Overview`)
- Test: `web/src/components/Install.test.tsx`

**Interfaces:**
- Consumes: everything Task 1 produces.
- Produces: `export function InstallDialog(): ReactNode` and, in the same file, `const INSTRUCTION = 'V prohlížeči klepni na Sdílet a vyber Přidat na plochu.'` (used again in Task 3).

Behaviour:

- `Overview` renders `<InstallDialog />` only when `data` is loaded and `isFiltered` is false. An empty overview counts as loaded.
- The component keeps its own `isOpen`. An effect opens it when `offer === 'dialog'` and `state !== 'unavailable'`, calling `dialogOpened()` at that moment, so leaving the page cannot bring it back.
- It renders while `isOpen && state !== 'unavailable'`, as a native `<dialog>` opened with `showModal()`, labelled by its heading. `onClose` sets `isOpen` to false, which covers Escape and the Android back gesture.
- Heading "Měj přehled po ruce", text "Přidej si ho na plochu. Otevře se jako aplikace."
- State `prompt`: buttons "Přidat na plochu" (`requestInstall()`) and "Teď ne" (closes).
- State `instructions`: the instruction and one button "Rozumím" (closes).
- Style with the existing palette: `bg-mist text-ink`, main button as in `Entry.tsx`, backdrop from `ink` with opacity. Tailwind resets the dialog's margin, so centre it with `m-auto`.

- [ ] **Step 1: Write the failing tests.** jsdom may not implement `showModal`/`close`: in `installTesting.ts` add `stubDialog()`, which defines both on `HTMLDialogElement.prototype` (set/remove the `open` attribute; `close` also dispatches `close`). Render the whole `App` at `/` with `fetch` stubbed as in `App.test.tsx`, one event in the answer.

```ts
test('first run on Android offers installing')
//  event fired → findByRole('dialog', { name: 'Měj přehled po ruce' }); click 'Přidat na plochu' → prompt called once, dialog gone
test('first run on iPhone shows the instruction')
//  dialog contains INSTRUCTION; no button 'Přidat na plochu' inside it; click 'Rozumím' → dialog gone
test('dialog opens when the install event comes late')
//  Android, wait for the event list, no dialog; fireInstallEvent → dialog
test('dismissed dialog does not open on the next visit')
//  click 'Teď ne' → gone; unmount, stop, startInstall, render again, fire event → no dialog
test('dialog does not open again after leaving the overview')
//  with the dialog open: unmount and render again without restarting the store → no dialog
test('dialog does not cover an error')
//  iPhone, GET /api/events answers 401 → 'Přehled je jen na pozvánku' shown, no dialog, DIALOG_SHOWN_KEY not stored
test('desktop shows no dialog')
```

- [ ] **Step 2: Run** `npm test -- Install`. Expected: FAIL, no dialog found.
- [ ] **Step 3: Implement** `InstallDialog` and render it in `Overview`.
- [ ] **Step 4: Run** `npm test && npm run build`. Expected: PASS, `App.test.tsx` unchanged.
- [ ] **Step 5: Commit** `feat: offer installing in a dialog on the first run`.

---

### Task 3: The line in the overview, the entry in Nastavení, and the browser test

**Files:**
- Modify: `web/src/components/Install.tsx`, `web/src/pages/Overview.tsx`, `web/src/pages/Settings.tsx` (component `OtherDevices`)
- Modify: `docs/implementation-plan.md`, section "7. Web / PWA"
- Test: `web/src/components/Install.test.tsx`, `web/e2e/install.spec.ts`

**Interfaces:**
- Consumes: Task 1's store, Task 2's `INSTRUCTION` and test helpers.
- Produces: `export function InstallLine(): ReactNode`, `export function InstallSetting(): ReactNode`, sharing one unexported `InstallButton`.

Behaviour:

- `InstallButton`, labelled "Přidat na plochu": in state `prompt` calls `requestInstall()`; in state `instructions` shows `INSTRUCTION` in a `role="status"` element next to it.
- `InstallLine` renders when `offer === 'line'` and `state !== 'unavailable'`: "Přehled můžeš mít na ploše jako aplikaci.", `InstallButton`, and "Teď ne" (`hideLine()`). `Overview` places it after `EventList`, only when not filtered; it also shows under an empty overview.
- `InstallSetting` renders `InstallButton` whenever `state !== 'unavailable'`, whatever the offer is. In `OtherDevices` it goes right below the heading "Jinde než v tomhle prohlížeči", before the paragraph about links.

- [ ] **Step 1: Write the failing tests.**

```ts
test('line replaces the dialog from the next visit')
//  DIALOG_SHOWN_KEY stored, iPhone → /Přehled můžeš mít na ploše/ shown, no dialog; click 'Přidat na plochu' → role 'status' has INSTRUCTION
test('hidden line stays hidden')
//  click 'Teď ne' → gone; next visit → gone
test('line is not shown in filtered results')
//  select the category 'Sport' → line gone
test('settings offer installing after everything was dismissed')
//  both keys stored, iPhone, /nastaveni → button 'Přidat na plochu'
test('settings offer installing when storage is blocked')
test('settings offer nothing in the installed app')
```

- [ ] **Step 2: Run** `npm test -- Install`. Expected: the new tests FAIL.
- [ ] **Step 3: Implement** both components and place them.
- [ ] **Step 4: Run** `npm test && npm run build`. Expected: PASS.
- [ ] **Step 5: Write `web/e2e/install.spec.ts`**, which covers the real `<dialog>` that jsdom cannot. Create the invitation as `reader.spec.ts` does, in a context with `userAgent: devices['iPhone 15'].userAgent` and `hasTouch: true`. Accept it → dialog visible; take a screenshot `dialog.png`; press Escape → hidden; reload → line visible, dialog hidden; open Nastavení → button "Přidat na plochu" visible. Assert no console errors and no horizontal overflow, as `reader.spec.ts` does.
- [ ] **Step 6: Keep `reader.spec.ts` independent of the browser's install event:** before its first `goto`, add an init script that stops `beforeinstallprompt` (`window.addEventListener('beforeinstallprompt', (e) => e.stopImmediatePropagation(), true)`).
- [ ] **Step 7: Run** `docker compose up --build --detach`, then `npm run e2e` in `web/`. Expected: PASS in both projects. Look at `dialog.png` in `web/test-results`.
- [ ] **Step 8: Add to section 7 of `docs/implementation-plan.md`:** "On the first run on a phone a dialog offers installing; after it is dismissed, the offer stays at the end of the overview and in settings."
- [ ] **Step 9: Commit** `feat: keep the install offer in the overview and settings`.

---

## Check by hand after deployment

- Android, Chrome: first run → dialog → "Přidat na plochu" opens the system dialog → installed app shows no offer.
- iPhone, Edge and Safari: the instruction matches what the Share menu really says.
