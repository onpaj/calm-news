import { useEffect, useMemo, useState } from 'react'
import { api, type EventSummary } from './api'
import { forgetOverview } from './overviewMemory'

/** An object rather than a bare boolean: its identity tells one click from the next. */
interface Toggle {
  readonly isRead: boolean
}

type List = readonly EventSummary[] | undefined

interface Toggles {
  readonly list: List
  readonly shown: Readonly<Record<number, Toggle>>
}

const none = (list: List): Toggles => ({ list, shown: {} })

const show = (toggles: Toggles, id: number, toggle: Toggle): Toggles => ({ ...toggles, shown: { ...toggles.shown, [id]: toggle } })

/** What the server has, as far as we know, so that a failure has something true to fall back to. */
interface ServerMarks {
  current: Readonly<Record<number, boolean>>
}

const marksOf = (list: List): ServerMarks => ({ current: Object.fromEntries((list ?? []).map((event) => [event.id, event.isRead])) })

type Refusal = (id: number, isRead: boolean, source: unknown) => void

/** A refusal can arrive when the reader has already returned from the detail to the overview. */
const refusalListeners = new Set<Refusal>()

/**
 * Shows a click at once, without loading the list again.
 * @param onToggle What a click does to the remembered overview. Without it, the overview is forgotten.
 */
export function useReadToggles(list: List, onToggle: (id: number, isRead: boolean) => void = forgetOverview) {
  const [state, setState] = useState(() => none(list))
  const [failedId, setFailedId] = useState<number>()
  const server = useMemo(() => marksOf(list), [list])
  // Compared while rendering, so a new list is never drawn with what was clicked on the old one.
  const shown = state.list === list ? state.shown : {}

  useEffect(() => {
    const listener: Refusal = (id, isRead, source) => {
      if (source === setState) return
      setFailedId(id)
      // The list was remembered with the mark that has now been refused.
      server.current = { ...server.current, [id]: isRead }
      setState((current) => show(current.list === list ? current : none(list), id, { isRead }))
    }
    refusalListeners.add(listener)
    return () => {
      refusalListeners.delete(listener)
    }
  }, [list, server])

  const toggle = (event: EventSummary) => {
    const next: Toggle = { isRead: !event.isRead }
    onToggle(event.id, next.isRead)
    setState((current) => show(current.list === list ? current : none(list), event.id, next))
    const request = next.isRead ? api.markRead(event.id, event.verdict) : api.markUnread(event.id)
    request.then(
      () => {
        // Another event's refusal still stands.
        setFailedId((current) => (current === event.id ? undefined : current))
        server.current = { ...server.current, [event.id]: next.isRead }
      },
      () => {
        // One taken since the click shows a mark the server does not have.
        forgetOverview()
        setFailedId(event.id)
        const isRead = server.current[event.id] ?? event.isRead
        // Neither a newer click nor a list loaded since has anything to take back.
        setState((current) => (current.list === list && current.shown[event.id] === next ? show(current, event.id, { isRead }) : current))
        refusalListeners.forEach((listener) => listener(event.id, isRead, setState))
      },
    )
  }

  const apply = (event: EventSummary): EventSummary => ({ ...event, isRead: shown[event.id]?.isRead ?? event.isRead })

  /** `failedId` is the event whose last change was refused. */
  return { apply, toggle, failedId, dismissFailure: () => setFailedId(undefined) }
}
