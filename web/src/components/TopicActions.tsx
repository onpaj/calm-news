import { useRef, useState, type MouseEvent } from 'react'
import { api, type Direction, type EventSummary, type TopicLevel } from '../api'
import { ACTIONS_CONTROL } from './useSwipe'
import { useTopicFocus } from './useTopicFocus'

/** A text button in the metadata line of an event. Above the stretched link, otherwise a click would open the detail. */
const META_BUTTON_CLASS = 'relative z-10 cursor-pointer py-1 text-ink underline decoration-line underline-offset-4 hover:decoration-ink'

const DONE_PREFIXES: Record<Direction, string> = { more: 'Příště více', less: 'Příště méně' }

/** Ignores the later clicks of a double click: they can land on a control that has only just replaced the one clicked. */
const onFirstClick = (action: () => void) => (click: MouseEvent) => {
  if (click.detail <= 1) action()
}

/** With more topics than this the confirmation names only the first few. */
const MAX_LISTED_TOPICS = 3
const NAMED_WHEN_SHORTENED = 2

function topicList(keywords: readonly string[]): string {
  if (keywords.length <= MAX_LISTED_TOPICS) return keywords.join(', ')
  // An event has at most six topics, so the number is 2 to 4 and "další" is the right form.
  return `${keywords.slice(0, NAMED_WHEN_SHORTENED).join(', ')} a další ${keywords.length - NAMED_WHEN_SHORTENED}`
}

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
  // The button the focus returns to, where each direction has its own.
  const [lastDirection, setLastDirection] = useState<Direction>(restored?.direction ?? 'more')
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
  const choose = (direction: Direction) => {
    if (isPending.current) return
    setLastDirection(direction)
    // Otherwise a second failure would look, and sound, as if nothing had happened.
    setState((current) => (current.step === 'failed' ? { step: 'idle' } : current))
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
  }
  const undo = () => {
    if (state.step !== 'done') return
    // A reader who leaves before the answer must not find a claim that no longer holds.
    onDone(undefined)
    setState({ ...state, hasUndoFailed: false })
    void send(state.direction === 'more' ? 'less' : 'more', () => goTo({ step: 'idle' }), { ...state, hasUndoFailed: true })
  }

  return { titleId: `udalost-${event.id}`, state, lastDirection, topics: event.topics, focus, open, close, choose, undo }
}

type TopicActionsState = ReturnType<typeof useTopicActions>

interface TopicActionsProps {
  actions: TopicActionsState
  /** Two buttons under the event, for a mouse. Otherwise one in its metadata line, which opens the strip. */
  hasButtons: boolean
}

/** The way to the two choices, and what came of the one the reader made. */
export function TopicActions({ actions, hasButtons }: TopicActionsProps) {
  const { titleId, state, focus, open, close, undo } = actions
  const isMenuOpen = state.step === 'menu'
  const isDone = state.step === 'done'
  const hasFailed = state.step === 'failed' || (isDone && state.hasUndoFailed)
  const button = { type: 'button', 'aria-describedby': titleId, className: META_BUTTON_CLASS } as const

  // The whole row of buttons lies above the stretched link: the second click of a double click hits what replaced them.
  const rowClass = hasButtons ? 'relative z-10 mt-3 min-h-8 items-center text-sm' : 'items-baseline'

  return (
    <div ref={focus.row} className={`flex min-w-0 flex-wrap gap-x-4 ${rowClass}`}>
      {hasFailed && (
        <p role="alert" className="w-full text-rust">
          Nepodařilo se to uložit. Zkus to znovu.
        </p>
      )}
      {/* Always there: screen readers often miss a live region that appears together with its text. */}
      <p role="status" className={isDone ? 'min-w-0 py-1 text-ink wrap-anywhere' : 'sr-only'}>
        {isDone && `${DONE_PREFIXES[state.direction]}: ${topicList(state.keywords)}.`}
      </p>
      {isDone && (
        <button {...button} ref={focus.back} onClick={onFirstClick(undo)}>
          Zpět
        </button>
      )}
      {!isDone && hasButtons && <TopicButtons actions={actions} />}
      {!isDone && !hasButtons && (
        <button {...button} {...ACTIONS_CONTROL} ref={focus.toggle} aria-expanded={isMenuOpen} onClick={isMenuOpen ? close : open}>
          Více nebo méně takových
        </button>
      )}
    </div>
  )
}

const CHOICES = [
  { direction: 'more', label: 'Více takových', iconPath: 'M12 5v14M5 12h14' },
  { direction: 'less', label: 'Méně takových', iconPath: 'M5 12h14' },
] as const

/** The two choices side by side, for a mouse. Above the stretched link, like the other buttons. */
function TopicButtons({ actions: { titleId, topics, lastDirection, focus, choose } }: { actions: TopicActionsState }) {
  return (
    <div className="flex flex-wrap gap-2">
      {CHOICES.map(({ direction, label, iconPath }) => (
        <button
          key={direction}
          ref={direction === lastDirection ? focus.toggle : undefined}
          type="button"
          title={topics.join(', ')}
          aria-describedby={titleId}
          onClick={onFirstClick(() => choose(direction))}
          className="relative z-10 flex cursor-pointer items-center gap-1.5 border border-line py-1 pr-2.5 pl-2 text-slate hover:border-deep hover:text-deep"
        >
          <svg width="16" height="16" viewBox="0 0 24 24" aria-hidden="true" fill="none" stroke="currentColor" strokeWidth="2" strokeLinecap="round">
            <path d={iconPath} />
          </svg>
          {label}
        </button>
      ))}
    </div>
  )
}

/** The two choices, one above the other, for the strip beside the event. */
export function TopicChoices({ actions: { titleId, focus, choose } }: { actions: TopicActionsState }) {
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
