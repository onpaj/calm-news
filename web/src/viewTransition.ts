import { flushSync } from 'react-dom'

/** Lets the browser animate what the change does to the page. Without support, or with reduced motion, it just happens. */
export function withTransition(change: () => void) {
  if (!('startViewTransition' in document) || window.matchMedia('(prefers-reduced-motion: reduce)').matches) {
    change()
    return
  }
  // The browser compares the page before and after the callback, so React has to draw within it.
  const transition = document.startViewTransition(() => flushSync(change))
  // Rejected when the next change interrupts the animation, or the page is hidden. The change itself is made anyway.
  transition.ready.catch(() => undefined)
}
