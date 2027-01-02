import type { MouseEvent } from 'react'
import { Link, useLocation, useNavigate } from 'react-router'
import type { EventDetail } from '../api'
import { neighbours, type FromOverview } from '../eventOrder'
import { readLabel } from '../labels'
import { isPlainClick } from '../overviewMemory'
import { Pictogram } from './Pictogram'

const STEPS = {
  // The margins put the chevrons, not their padding, at the edges of the row.
  previous: { label: 'Předchozí', edge: '-ml-3' },
  next: { label: 'Další', edge: '-mr-3' },
} as const

interface DetailActionsProps {
  event: EventDetail
  /** The event whose last change was refused; the reader may have stepped away from it. */
  failedId: number | undefined
  onToggleRead: () => void
  /** The reader is going to another event. */
  onStep: () => void
}

/** Above the title, so that the buttons stay in the same place from event to event. */
export function DetailActions({ event, failedId, onToggleRead, onStep }: DetailActionsProps) {
  const state = useLocation().state as Partial<FromOverview> | null
  const navigate = useNavigate()
  const { previous, next } = neighbours(state?.order, event.id)
  // An event just read is done with; one returned to unread is not.
  const toggleRead = (click: MouseEvent) => {
    // The button of the next event is in the same place, so a double click would mark that one too.
    if (!event.isRead && click.detail > 1) return
    onToggleRead()
    if (event.isRead || next === undefined) return
    onStep()
    void navigate(pathOf(next), { replace: true, state })
  }
  return (
    <div className="mt-2 border-b border-line text-sm">
      <div className="grid grid-cols-[minmax(max-content,1fr)_auto_minmax(max-content,1fr)] items-center gap-3">
        <span className="flex">{previous !== undefined && <Step direction="previous" to={previous} state={state} onStep={onStep} />}</span>
        <button
          type="button"
          onClick={toggleRead}
          className="inline-flex cursor-pointer items-center gap-1.5 py-3 underline decoration-line underline-offset-4 hover:decoration-ink"
        >
          <Pictogram name={event.isRead ? 'markUnread' : 'markRead'} />
          {readLabel(event.isRead)}
        </button>
        <span className="flex justify-end">{next !== undefined && <Step direction="next" to={next} state={state} onStep={onStep} />}</span>
      </div>
      <RefusedMark failedId={failedId} eventId={event.id} />
    </div>
  )
}

/** Also for an event that did not load, where there are no buttons. */
export function RefusedMark({ failedId, eventId }: { failedId: number | undefined; eventId: number }) {
  if (failedId === undefined) return null
  return (
    <p role="alert" className="pb-3 text-center text-sm text-rust">
      {failedId === eventId ? 'Nepodařilo se to uložit. Zkus to znovu.' : 'Změnu u jiné události se nepodařilo uložit.'}
    </p>
  )
}

const pathOf = (id: number) => `/udalost/${id}`

interface StepProps {
  direction: keyof typeof STEPS
  to: number
  state: unknown
  onStep: () => void
}

/** Replaces the history entry, so that the overview stays one step back. */
function Step({ direction, to, state, onStep }: StepProps) {
  const { label, edge } = STEPS[direction]
  const leave = (click: MouseEvent) => {
    if (isPlainClick(click)) onStep()
  }
  return (
    <Link to={pathOf(to)} replace state={state} onClick={leave} aria-label={label} title={label} className={`p-3 hover:text-deep ${edge}`}>
      <Pictogram name={direction} size={20} />
    </Link>
  )
}
