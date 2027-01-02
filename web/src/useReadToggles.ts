import { useEffect, useMemo, useState } from 'react'
import { api, type EventSummary } from './api'
import { forgetOverview } from './overviewMemory'

/** An object rather than a bare boolean: its identity tells one click from the next. */
interface Toggle {
  readonly isRead: boolean
}

/** What a mark needs to know, which the summary and the detail share. */
type MarkableEvent = Pick<EventSummary, 'id' | 'isRead' | 'verdict'>

type List = readonly MarkableEvent[] | undefined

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

let inFlight: Readonly<Record<number, Promise<unknown> | undefined>> = {}

/** Loads the event once the server has answered every change of it, so that it comes with the current mark. */
export function afterMarks<T>(id: number, load: () => Promise<T>): Promise<T> {
  const pending = inFlight[id]
  return pending ? pending.then(load) : load()
}

const track = (id: number, request: Promise<unknown>): void => {
  const settled = Promise.allSettled([inFlight[id], request]).then(() => {
    // Unless a newer change of the event is still on its way.
    if (inFlight[id] === settled) inFlight = { ...inFlight, [id]: undefined }
  })
  inFlight = { ...inFlight, [id]: settled }
}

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

  const toggle = (event: MarkableEvent) => {
    const next: Toggle = { isRead: !event.isRead }
    onToggle(event.id, next.isRead)
    setState((current) => show(current.list === list ? current : none(list), event.id, next))
    const request = next.isRead ? api.markRead(event.id, event.verdict) : api.markUnread(event.id)
    track(event.id, request)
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

  const apply = <T extends MarkableEvent>(event: T): T => ({ ...event, isRead: shown[event.id]?.isRead ?? event.isRead })

  /** `failedId` is the event whose last change was refused. */
  return { apply, toggle, failedId, dismissFailure: () => setFailedId(undefined) }
}
