import { useSyncExternalStore } from 'react'

export type InstallState = 'prompt' | 'instructions' | 'unavailable'
/** What the overview shows on this visit. */
export type InstallOffer = 'dialog' | 'line' | 'none'
export interface Install { state: InstallState; offer: InstallOffer }

interface InstallEvent extends Event { prompt(): Promise<unknown> }

export const DIALOG_SHOWN_KEY = 'install-dialog-shown'
export const LINE_HIDDEN_KEY = 'install-line-hidden'
const PROBE_KEY = 'install-probe'

const INITIAL: Install = { state: 'unavailable', offer: 'none' }

// Lives outside React because the browser may fire its event before anything has rendered.
let snapshot = INITIAL
let installEvent: InstallEvent | null = null
const subscribers = new Set<() => void>()

const update = (change: Partial<Install>) => {
  const next = { ...snapshot, ...change }
  if (next.state === snapshot.state && next.offer === snapshot.offer) return
  snapshot = next
  subscribers.forEach((notify) => notify())
}

const isInstalled = () =>
  window.matchMedia?.('(display-mode: standalone)').matches || (navigator as { standalone?: boolean }).standalone === true

// An iPad calls itself a Mac; only the touch screen gives it away.
const isAppleMobile = () =>
  /iPhone|iPad|iPod/.test(navigator.userAgent) || (navigator.userAgent.includes('Macintosh') && navigator.maxTouchPoints > 1)

const remember = (key: string) => {
  try {
    localStorage.setItem(key, '1')
  } catch {
    // Full or blocked storage only means the offer may come back on a later visit.
  }
}

const offerForVisit = (): InstallOffer => {
  try {
    // Without storage the dialog could not be remembered and would open on every visit.
    localStorage.setItem(PROBE_KEY, '1')
    localStorage.removeItem(PROBE_KEY)
    if (localStorage.getItem(DIALOG_SHOWN_KEY) === null) return 'dialog'
    return localStorage.getItem(LINE_HIDDEN_KEY) === null ? 'line' : 'none'
  } catch {
    return 'none'
  }
}

const keepInstallEvent = (event: Event) => {
  // A desktop browser keeps its own install icon as long as the event is left alone.
  if (!navigator.userAgent.includes('Android')) return
  event.preventDefault()
  installEvent = event as InstallEvent
  update({ state: 'prompt' })
}

const withdraw = () => {
  installEvent = null
  update({ state: 'unavailable' })
}

// Dismissed in another tab; a removed flag does not bring the offer back.
const followOtherTabs = ({ key, newValue }: StorageEvent) => {
  if (newValue === null) return
  if (key === DIALOG_SHOWN_KEY || key === LINE_HIDDEN_KEY) update({ offer: 'none' })
}

export function startInstall(): () => void {
  const listening = new AbortController()
  const installed = isInstalled()
  window.addEventListener('storage', followOtherTabs, { signal: listening.signal })
  if (!installed) {
    window.addEventListener('beforeinstallprompt', keepInstallEvent, { signal: listening.signal })
    window.addEventListener('appinstalled', withdraw, { signal: listening.signal })
  }
  update({ state: !installed && isAppleMobile() ? 'instructions' : 'unavailable', offer: offerForVisit() })
  return () => {
    listening.abort()
    installEvent = null
    update(INITIAL)
  }
}

const subscribe = (notify: () => void) => {
  subscribers.add(notify)
  return () => {
    subscribers.delete(notify)
  }
}

export const getInstall = (): Install => snapshot

export const useInstall = (): Install => useSyncExternalStore(subscribe, getInstall)

export function dialogOpened(): void {
  remember(DIALOG_SHOWN_KEY)
  update({ offer: 'none' })
}

export function hideLine(): void {
  remember(LINE_HIDDEN_KEY)
  update({ offer: 'none' })
}

export async function requestInstall(): Promise<void> {
  const event = installEvent
  if (!event) return
  // The browser allows one prompt per event, so it is dropped before it is used.
  withdraw()
  try {
    await event.prompt()
  } catch {
    // Refused by the browser; it fires a new event when it is ready to offer again.
  }
}
