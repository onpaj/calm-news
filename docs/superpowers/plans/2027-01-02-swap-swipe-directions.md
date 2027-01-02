# Swap the swipe directions Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** On touch, swiping an event right toggles read and swiping it left opens the "more or less" topic actions.

**Architecture:** The gesture in `useSwipe.ts` is mirrored in place, and the two strips in `Swipe.tsx` change sides. Names, props and structure stay, so `EventItem.tsx`, `TopicActions.tsx` and `Layout.tsx` are not touched.

**Tech Stack:** React 19, TypeScript, Tailwind 4, Vitest with Testing Library (jsdom).

**Spec:** `docs/superpowers/specs/2027-01-02-swap-swipe-directions.md`

## Global Constraints

- Code, comments, test names, documentation and commits are in English; texts of the web app stay in Czech and do not change.
- `COMMIT_DISTANCE_PX = 96`, `LOCK_DISTANCE_PX = 10` and `CLICK_AFTER_DRAG_MS = 300` do not change.
- Touch and pen only, vertical scrolling, no opening of the detail and closing by a press outside stay as they are.
- No existing test case is dropped. Pull request #22 also edits `topics.test.tsx`, so change only the lines the swap needs.
- The earlier documents dated 2027-01-01 are not edited.

## Review Focus

- A read event swiped right: returns among the unread ones (new test below).
- A drag that starts left and turns right past 96 px: neither opens the actions nor marks the event read (turned test).
- An open strip dragged right by 96 px or more: only closes, read is not touched (turned test).
- An event without topics swiped left: does not move (turned test).
- A strip on the wrong side, covered by the content that moves over it (new assertions below).

---

### Task 1: Mirror the gesture and the strips

**Files:**
- Modify: `web/src/components/useSwipe.ts`
- Modify: `web/src/components/Swipe.tsx`
- Modify: `docs/implementation-plan.md:219`
- Test: `web/src/App.test.tsx` (from "swiping left marks an event read" to the end of the swipe tests)
- Test: `web/src/topics.test.tsx` (from `SWIPE_RIGHT` on)

**Interfaces:** the signatures of `useSwipe`, `Swipe` and `COMMIT_DISTANCE_PX` stay. The returned `offset` is now positive for the read swipe and between -96 and 0 for the actions; an open strip rests at -96.

- [ ] **Step 1: Turn the tests in `App.test.tsx`**

`drag` always starts at x = 300, so mirror each x of a horizontal move as `600 - x`, and expected `translateX(-50px)` becomes `translateX(50px)`. This covers the separately written `pointerMove` and `pointerUp` too. Rename "swiping left marks an event read" to "swiping right marks an event read", the case "swipe to the right" to "swipe to the left", and the drag case "to the right" to "to the left". In the "vertical drag" case mirror the x as well, so that it still leans towards the read swipe.

In "content follows the finger over a labelled strip" add, right after the check of the strip's text:

```ts
  const strip = article.parentElement!.previousElementSibling as HTMLElement
  expect(strip.className).toContain('left-0')
  expect(strip.style.width).toBe('50px')
```

Add:

```ts
test('swiping a read event right returns it among the unread ones', async () => {
  const fetchMock = open('/', {
    'GET /api/events': [200, []],
    'GET /api/events?includeRead=true': [200, [{ ...event, isRead: true }]],
    'DELETE /api/events/7/read': [204, null],
  })
  await userEvent.click(await screen.findByLabelText('Zobrazit přečtené'))
  drag(await screen.findByRole('article'), [[410, 100]])
  expect(await screen.findByRole('button', { name: 'Přečteno' })).toBeTruthy()
  expect(fetchMock.mock.calls.filter(([, init]) => init?.method === 'DELETE')).toHaveLength(1)
})
```

- [ ] **Step 2: Turn the tests in `topics.test.tsx`**

Keep the constants and swap their use: `openBySwipe` and "swipe ... after an action keeps the confirmation" drag `SWIPE_LEFT`; every drag that closes an open strip uses `SWIPE_RIGHT`. Expected `translateX(96px)`, `translateX(56px)` and `translateX(50px)` become negative. Mirror hand-written x positions: around 300 for moves that go through `drag` (`600 - x`), and for the others keep the same distance from their own `pointerDown` with the sign turned. Turn "left" and "right" in test names and comments.

In "swipe left opens the actions and one of them is sent" add, after the check of `shift()`:

```ts
  const strip = button(MORE).closest<HTMLElement>('[data-actions-control]')!
  expect(strip.className).toContain('right-0')
  expect(strip.style.width).toBe('96px')
```

- [ ] **Step 3: Run the tests to see them fail**

Run: `cd web && npx vitest run src/App.test.tsx src/topics.test.tsx`
Expected: FAIL in the turned swipe tests, because right still opens the actions and left still marks read.

- [ ] **Step 4: Mirror `useSwipe.ts`**

- `directionOf`: `dx < 0` is `'left'` when there are actions and the strip is closed, otherwise null; `dx > 0` is `'back'` when open, otherwise `'right'`.
- `isFarEnough`: left needs `-dx >= COMMIT_DISTANCE_PX`, right `dx >= COMMIT_DISTANCE_PX`, back `dx >= LOCK_DISTANCE_PX`.
- `withinStrip` limits to the range from `-COMMIT_DISTANCE_PX` to 0.
- `offsetOf`: open rests at `-COMMIT_DISTANCE_PX`; right is `Math.max(pull.dx, 0)`; back is `-COMMIT_DISTANCE_PX + pull.dx` and left is `pull.dx`, both within the strip.
- `end`: `{ right: onSwipe, left: onOpenActions, back: onCloseActions }`.
- Comments: back is the drag to the right; without `onOpenActions` a drag to the left does nothing.

- [ ] **Step 5: Move the strips in `Swipe.tsx`**

- Label strip: `left-0`, `justify-start`, width `Math.max(offset, 0)`.
- Actions strip: `right-0`, width `Math.max(-offset, 0)`, its content rendered when `isActionsOpen || offset < 0`. The content must stay fixed to the right edge while the strip grows, so the strip is `flex justify-end` and the inner box `shrink-0`.
- Comments of the props `label` and `actions`: turn "left" and "right".
- The order of the elements in the document does not change.

- [ ] **Step 6: Run all web tests and the build**

Run: `cd web && npm test && npm run build`
Expected: all tests pass, no type errors.

- [ ] **Step 7: Update `docs/implementation-plan.md`, line 219**

"a swipe to the right or a button asks for more or less of them" becomes "a swipe to the left or a button asks for more or less of them". Add after the sentence that ends there: "A swipe to the right marks the event as read, or returns a read one among the unread."

- [ ] **Step 8: Commit**

```bash
git add web/src/components/useSwipe.ts web/src/components/Swipe.tsx web/src/App.test.tsx web/src/topics.test.tsx docs/implementation-plan.md
git commit -m "feat: swap the swipe directions in the overview"
```
