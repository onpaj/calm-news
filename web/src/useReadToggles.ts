import { useState } from 'react'
import { api, type EventSummary } from './api'
import { forgetOverview } from './overviewMemory'

/** An object rather than a bare boolean: its identity tells one click from the next. */
interface Toggle {
  readonly isRead: boolean
}

interface Toggles {
  readonly list: readonly EventSummary[] | undefined
  readonly shown: Readonly<Record<number, Toggle>>
  /** What the server has accepted, so a later failure has something true to fall back to. */
  readonly saved: Readonly<Record<number, Toggle>>
}

const none = (list: Toggles['list']): Toggles => ({ list, shown: {}, saved: {} })

function undo(toggles: Toggles, id: number, failed: Toggle): Toggles {
  if (toggles.shown[id] !== failed) return toggles
  const { [id]: _, ...others } = toggles.shown
  const saved = toggles.saved[id]
  return { ...toggles, shown: saved ? { ...others, [id]: saved } : others }
}

/** Shows a click at once, without loading the list again. */
export function useReadToggles(list: Toggles['list']) {
  const [state, setState] = useState(() => none(list))
  const [hasFailed, setHasFailed] = useState(false)
  // Compared while rendering, so a new list is never drawn with what was clicked on the old one.
  const shown = state.list === list ? state.shown : {}

  // An answer that arrives after the list was replaced has nothing left to change.
  const settle = (change: (toggles: Toggles) => Toggles) => setState((current) => (current.list === list ? change(current) : current))

  const toggle = (event: EventSummary) => {
    const next: Toggle = { isRead: !event.isRead }
    forgetOverview()
    setState((current) => {
      const base = current.list === list ? current : none(list)
      return { ...base, shown: { ...base.shown, [event.id]: next } }
    })
    const request = next.isRead ? api.markRead(event.id, event.verdict) : api.markUnread(event.id)
    request.then(
      () => {
        setHasFailed(false)
        settle((toggles) => ({ ...toggles, saved: { ...toggles.saved, [event.id]: next } }))
      },
      () => {
        // One taken since the click shows a mark the server does not have.
        forgetOverview()
        setHasFailed(true)
        settle((toggles) => undo(toggles, event.id, next))
      },
    )
  }

  const apply = (event: EventSummary): EventSummary => ({ ...event, isRead: shown[event.id]?.isRead ?? event.isRead })

  return { apply, toggle, hasFailed }
}
