# Update Prompt Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Readers are offered a new version of the web app and switch to it with one tap.

**Architecture:** `web/src/update.ts` registers the service worker, checks for updates and keeps the
state outside React, like `install.ts`. `UpdateBar` shows it in `Layout`.

**Tech Stack:** Service Worker API, React `useSyncExternalStore`, vite-plugin-pwa (generates `sw.js` only).

**Spec:** `docs/superpowers/specs/2027-01-01-update-prompt-design.md`

## Global Constraints

- Everything in the repo is English; the bar is Czech: "Je tu nová verze." and "Obnovit".
- No new dependencies. The content security policy forbids inline scripts.

## Review Focus

- The first installation is not an update: no bar.
- A page not yet controlled by a service worker must reload too.
- The update was already activated from another tab: the button just reloads.
- Offline while checking: no unhandled rejection.

---

### Task 1: Offer the new version

**Files:**
- Create: `web/src/update.ts`, `web/src/update.test.ts`, `web/src/components/UpdateBar.tsx`, `web/src/components/UpdateBar.test.tsx`, `web/e2e/update.spec.ts`
- Modify: `web/src/main.tsx`, `web/src/components/Layout.tsx`, `web/vite.config.ts`, `docs/implementation-plan.md`, `docs/operations.md`

**Interfaces:**
- `startUpdates(reload?: () => void): () => void` registers `/sw.js` and returns a function that stops everything.
- `useHasUpdate(): boolean`, `applyUpdate(): void`.

- [ ] **Step 1:** Write the unit tests listed in the spec. Run `npm test`. Expected: FAIL, modules missing.
- [ ] **Step 2:** Implement. An update is a worker that reached `installed` while `registration.active` exists. `applyUpdate` posts `{ type: 'SKIP_WAITING' }` and reloads on `activated`. Set `injectRegister: false` and `registerType: 'prompt'`; start only in production builds.
- [ ] **Step 3:** Run `npm test` and `npm run build`. Expected: PASS, `dist/sw.js` handles `SKIP_WAITING`, no `registerSW.js`.
- [ ] **Step 4:** Add the end-to-end test and run it against `docker compose up --build`. Expected: PASS.
- [ ] **Step 5:** Document and commit `feat: offer readers a new version of the app`.
