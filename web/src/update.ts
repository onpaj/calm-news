import { useSyncExternalStore } from 'react'

const WORKER_URL = '/sw.js'
export const CHECK_INTERVAL_MS = 60 * 60 * 1000

// Lives outside React because the worker is registered once for the whole page.
let hasUpdate = false
let registration: ServiceWorkerRegistration | null = null
let reloadPage = () => {}
const subscribers = new Set<() => void>()

const setHasUpdate = (value: boolean) => {
  if (value === hasUpdate) return
  hasUpdate = value
  subscribers.forEach((notify) => notify())
}

const check = () => {
  registration?.update().catch(() => {
    // Offline or the server is restarting; the next check comes soon enough.
  })
}

const follow = (found: ServiceWorkerRegistration, signal: AbortSignal) => {
  const offerDownloaded = (worker: ServiceWorker | null) =>
    worker?.addEventListener(
      'statechange',
      () => {
        // Without an active worker this is the first installation, not an update.
        if (worker.state === 'installed' && found.active) setHasUpdate(true)
      },
      { signal },
    )

  registration = found
  if (found.waiting && found.active) setHasUpdate(true)
  offerDownloaded(found.installing)
  found.addEventListener('updatefound', () => offerDownloaded(found.installing), { signal })
  // An installed app returns from the background without loading a page, so the browser would not check.
  document.addEventListener('visibilitychange', () => document.visibilityState === 'visible' && check(), { signal })
  const timer = setInterval(check, CHECK_INTERVAL_MS)
  signal.addEventListener('abort', () => clearInterval(timer))
}

const register = (signal: AbortSignal) => {
  navigator.serviceWorker.register(WORKER_URL).then(
    (found) => {
      if (!signal.aborted) follow(found, signal)
    },
    () => {
      // Refused by the browser, for example in a private window; the app works without it.
    },
  )
}

export function startUpdates(reload = () => window.location.reload()): () => void {
  const listening = new AbortController()
  const { signal } = listening
  reloadPage = reload
  if ('serviceWorker' in navigator) {
    // The first registration downloads the whole app, which would slow down the page being loaded.
    if (document.readyState === 'complete') register(signal)
    else window.addEventListener('load', () => register(signal), { once: true, signal })
  }
  return () => {
    listening.abort()
    registration = null
    setHasUpdate(false)
  }
}

/** Switches to the downloaded version. A plain reload would still be served the old one. */
export function applyUpdate(): void {
  const worker = registration?.waiting
  if (!worker) {
    // Already active: another tab has switched, or this is the first visit, which nothing holds back.
    reloadPage()
    return
  }
  worker.addEventListener('statechange', () => {
    if (worker.state === 'activated') reloadPage()
    // A yet newer version was downloaded before this one could take over, and waits in its place.
    if (worker.state === 'redundant') applyUpdate()
  })
  // Understood by the generated service worker, see vite.config.ts.
  worker.postMessage({ type: 'SKIP_WAITING' })
}

const subscribe = (notify: () => void) => {
  subscribers.add(notify)
  return () => {
    subscribers.delete(notify)
  }
}

export const getHasUpdate = (): boolean => hasUpdate

export const useHasUpdate = (): boolean => useSyncExternalStore(subscribe, getHasUpdate)
