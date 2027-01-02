import { useRef, useState } from 'react'
import { api, type Direction, type EventSummary, type TopicLevel } from '../api'
import { ACTIONS_CONTROL } from './useSwipe'
import { useTopicFocus } from './useTopicFocus'

/** A text button in the metadata line of an event. Above the stretched link, otherwise a click would open the detail. */
const META_BUTTON_CLASS = 'relative z-10 cursor-pointer py-1 text-ink underline decoration-line underline-offset-4 hover:decoration-ink'

const DONE_PREFIXES: Record<Direction, string> = { more: 'Příště více', less: 'Příště méně' }

/** The action holds until it is taken back, also when taking it back has failed. */
export interface DoneAction {
  readonly step: 'done'
  readonly direction: Direction
  readonly keywords: string[]
  readonly hasUndoFailed: boolean
}

type TopicState = { step: 'idle' } | { step: 'menu' } | DoneAction | { step: 'failed' }

export interface TopicMemory {
  /** What the reader did before leaving for the detail of an event. */
  restored?: DoneAction
  /** Undefined when nothing holds any more. */
  onDone: (action: DoneAction | undefined) => void
}

/** "More" and "less" of one event's topics, whichever way the reader asks for them. */
export function useTopicActions(event: EventSummary, { restored, onDone }: TopicMemory) {
  const [state, setState] = useState<TopicState>(restored ?? { step: 'idle' })
  const focus = useTopicFocus(state.step)
  // A ref: a second tap can arrive before the next render.
  const isPending = useRef(false)

  const goTo = (next: TopicState) => {
    focus.remember()
    onDone(next.step === 'done' ? next : undefined)
    setState(next)
  }

  const send = async (direction: Direction, onSaved: (changed: TopicLevel[]) => void, failed: TopicState) => {
    if (isPending.current) return
    isPending.current = true
    focus.noteUse()
    try {
      onSaved(await api.prefer(event.id, direction))
    } catch {
      goTo(failed)
    } finally {
      isPending.current = false
    }
  }

  const open = () => goTo({ step: 'menu' })
  // The menu stays until the answer, which has the last word on what is shown.
  const close = () => {
    if (isPending.current) return
    focus.remember()
    // Only a menu: an answer that came while the strip was being dragged back must stay.
    setState((current) => (current.step === 'menu' ? { step: 'idle' } : current))
  }
  const choose = (direction: Direction) =>
    void send(
      direction,
      (changed) =>
        goTo(
          changed.length === 0
            ? { step: 'idle' }
            : { step: 'done', direction, keywords: changed.map(({ keyword }) => keyword), hasUndoFailed: false },
        ),
      { step: 'failed' },
    )
  const undo = () => {
    if (state.step !== 'done') return
    // A reader who leaves before the answer must not find a claim that no longer holds.
    onDone(undefined)
    setState({ ...state, hasUndoFailed: false })
    void send(state.direction === 'more' ? 'less' : 'more', () => goTo({ step: 'idle' }), { ...state, hasUndoFailed: true })
  }

  return { titleId: `udalost-${event.id}`, state, focus, open, close, choose, undo }
}

/** The button that opens the choices, and what came of the one the reader made. */
export function TopicActions({ actions }: { actions: ReturnType<typeof useTopicActions> }) {
  const { titleId, state, focus, open, close, undo } = actions
  const isMenuOpen = state.step === 'menu'
  const isDone = state.step === 'done'
  const hasFailed = state.step === 'failed' || (isDone && state.hasUndoFailed)
  const button = { type: 'button', 'aria-describedby': titleId, className: META_BUTTON_CLASS } as const

  return (
    <div ref={focus.row} className="flex min-w-0 flex-wrap items-baseline gap-x-4">
      {hasFailed && (
        <p role="alert" className="w-full text-rust">
          Nepodařilo se to uložit. Zkus to znovu.
        </p>
      )}
      {/* Always there: screen readers often miss a live region that appears together with its text. */}
      <p role="status" className={isDone ? 'min-w-0 py-1 text-ink wrap-anywhere' : 'sr-only'}>
        {isDone && `${DONE_PREFIXES[state.direction]}: ${state.keywords.join(', ')}.`}
      </p>
      {isDone ? (
        <button {...button} ref={focus.back} onClick={undo}>
          Zpět
        </button>
      ) : (
        <button {...button} {...ACTIONS_CONTROL} ref={focus.toggle} aria-expanded={isMenuOpen} onClick={isMenuOpen ? close : open}>
          Více nebo méně takových
        </button>
      )}
    </div>
  )
}

const CHOICES = [
  { direction: 'more', label: 'Více takových' },
  { direction: 'less', label: 'Méně takových' },
] as const

/** The two choices, one above the other, for the strip beside the event. */
export function TopicChoices({ actions: { titleId, focus, choose } }: { actions: ReturnType<typeof useTopicActions> }) {
  return (
    <div ref={focus.choices} className="flex h-full flex-col divide-y divide-mist/40">
      {CHOICES.map(({ direction, label }) => (
        <button
          key={direction}
          type="button"
          aria-describedby={titleId}
          onClick={() => choose(direction)}
          // The usual outline has the colour of the strip and would be cut off at its edge.
          className="flex-1 cursor-pointer px-1 text-center text-sm font-semibold focus-visible:-outline-offset-4! focus-visible:outline-mist!"
        >
          {label}
        </button>
      ))}
    </div>
  )
}
