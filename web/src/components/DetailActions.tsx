import type { MouseEvent } from 'react'
import { Link, useLocation } from 'react-router'
import type { EventDetail } from '../api'
import { neighbours, type FromOverview } from '../eventOrder'
import { readLabel } from '../labels'
import { isPlainClick } from '../overviewMemory'

const linkClass = 'py-3 underline decoration-line underline-offset-4 hover:decoration-ink'

interface DetailActionsProps {
  event: EventDetail
  /** The event whose last change was refused; the reader may have stepped away from it. */
  failedId: number | undefined
  onToggleRead: () => void
  onStep: () => void
}

/** Stays at the bottom of the window, so that a long event need not be scrolled through. */
export function DetailActions({ event, failedId, onToggleRead, onStep }: DetailActionsProps) {
  const state = useLocation().state as Partial<FromOverview> | null
  const { previous, next } = neighbours(state?.order, event.id)
  return (
    <div data-bottom-bar className="sticky bottom-0 z-10 mt-10 border-t border-line bg-mist text-sm">
      {failedId !== undefined && (
        <p role="alert" className="pt-3 text-center text-rust">
          {failedId === event.id ? 'Nepodařilo se to uložit. Zkus to znovu.' : 'Změnu u jiné události se nepodařilo uložit.'}
        </p>
      )}
      <div className="grid grid-cols-[minmax(max-content,1fr)_auto_minmax(max-content,1fr)] items-center gap-3">
        <span>{previous !== undefined && <Step to={previous} state={state} label="Předchozí" onStep={onStep} />}</span>
        <button type="button" onClick={onToggleRead} className={`cursor-pointer ${linkClass}`}>
          {readLabel(event.isRead)}
        </button>
        <span className="text-right">{next !== undefined && <Step to={next} state={state} label="Další" onStep={onStep} />}</span>
      </div>
    </div>
  )
}

/** Replaces the history entry, so that the overview stays one step back. */
function Step({ to, state, label, onStep }: { to: number; state: unknown; label: string; onStep: () => void }) {
  const leave = (click: MouseEvent) => {
    if (!isPlainClick(click)) return
    onStep()
    window.scrollTo(0, 0)
  }
  return (
    <Link to={`/udalost/${to}`} replace state={state} onClick={leave} className={`inline-block ${linkClass}`}>
      {label}
    </Link>
  )
}
