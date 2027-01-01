import { useEffect, useRef, useState } from 'react'
import { api, type Direction, type EventSummary, type TopicLevel } from '../api'

/** A text button in the metadata line of an event. Above the stretched link, otherwise a click would open the detail. */
export const META_BUTTON_CLASS = 'relative z-10 cursor-pointer py-1 text-ink underline decoration-line underline-offset-4 hover:decoration-ink'

const DONE_PREFIXES: Record<Direction, string> = { more: 'Příště více', less: 'Příště méně' }

type TopicState = { step: 'idle' } | { step: 'menu' } | { step: 'done'; direction: Direction; keywords: string[] } | { step: 'failed' }

/** "More" and "less" of one event's topics, whichever way the reader asks for them. */
export function useTopicActions(event: EventSummary) {
  const [state, setState] = useState<TopicState>({ step: 'idle' })
  // A ref: a second tap can arrive before the next render.
  const isPending = useRef(false)

  const send = async (direction: Direction, onSaved: (changed: TopicLevel[]) => void) => {
    if (isPending.current) return
    isPending.current = true
    try {
      onSaved(await api.prefer(event.id, direction))
    } catch {
      setState({ step: 'failed' })
    } finally {
      isPending.current = false
    }
  }

  const open = () => setState({ step: 'menu' })
  // The menu stays until the answer, which has the last word on what is shown.
  const close = () => {
    if (!isPending.current) setState({ step: 'idle' })
  }
  const choose = (direction: Direction) =>
    void send(direction, (changed) =>
      setState(changed.length === 0 ? { step: 'idle' } : { step: 'done', direction, keywords: changed.map(({ keyword }) => keyword) }),
    )
  const undo = () => {
    if (state.step !== 'done') return
    void send(state.direction === 'more' ? 'less' : 'more', () => setState({ step: 'idle' }))
  }

  return { titleId: `udalost-${event.id}`, state, open, close, choose, undo }
}

/** Keeps the focus with the reader when the button they used disappears. */
function useFocusAfterStep(step: TopicState['step']) {
  const container = useRef<HTMLDivElement>(null)
  const toggle = useRef<HTMLButtonElement>(null)
  const back = useRef<HTMLButtonElement>(null)
  const previousStep = useRef(step)

  useEffect(() => {
    if (previousStep.current === step) return
    previousStep.current = step
    // The reader may have moved on while the server was answering.
    const focused = document.activeElement
    if (focused !== document.body && !container.current?.contains(focused)) return
    const target = step === 'done' ? back : step === 'menu' ? null : toggle
    target?.current?.focus({ preventScroll: true })
  }, [step])

  return { container, toggle, back }
}

export function TopicActions({ actions }: { actions: ReturnType<typeof useTopicActions> }) {
  const { titleId, state, open, close, choose, undo } = actions
  const { container, toggle, back } = useFocusAfterStep(state.step)
  const isMenuOpen = state.step === 'menu'
  const isDone = state.step === 'done'
  const button = { type: 'button', 'aria-describedby': titleId, className: META_BUTTON_CLASS } as const

  return (
    <div ref={container} className="flex min-w-0 flex-wrap items-baseline gap-x-4">
      {state.step === 'failed' && (
        <p role="alert" className="w-full text-rust">
          Nepodařilo se to uložit. Zkus to znovu.
        </p>
      )}
      {/* Always there: screen readers often miss a live region that appears together with its text. */}
      <p role="status" className={isDone ? 'min-w-0 py-1 text-ink wrap-anywhere' : 'sr-only'}>
        {isDone && `${DONE_PREFIXES[state.direction]}: ${state.keywords.join(', ')}.`}
      </p>
      {isDone ? (
        <button {...button} ref={back} onClick={undo}>
          Zpět
        </button>
      ) : (
        <>
          <button {...button} ref={toggle} aria-expanded={isMenuOpen} onClick={isMenuOpen ? close : open}>
            Více nebo méně takových
          </button>
          {isMenuOpen && (
            <>
              <button {...button} onClick={() => choose('more')}>
                Více takových
              </button>
              <button {...button} onClick={() => choose('less')}>
                Méně takových
              </button>
            </>
          )}
        </>
      )}
    </div>
  )
}
