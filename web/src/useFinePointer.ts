import { useSyncExternalStore } from 'react'

/** The same question as pointer-fine in the styles, for where the two forms must not both be in the page. */
const FINE_POINTER = '(pointer: fine)'

// Both optional calls are for browsers that cannot tell, which get the form for touch.
const isFine = () => window.matchMedia?.(FINE_POINTER).matches ?? false

function subscribe(onChange: () => void) {
  const query = window.matchMedia?.(FINE_POINTER)
  query?.addEventListener?.('change', onChange)
  return () => query?.removeEventListener?.('change', onChange)
}

/** Whether the main pointer is a mouse or similar. Changes when one is connected to a tablet. */
export function useFinePointer(): boolean {
  return useSyncExternalStore(subscribe, isFine)
}
