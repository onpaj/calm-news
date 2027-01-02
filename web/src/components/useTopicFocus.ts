import { useEffect, useRef } from 'react'

/** Keeps the focus with the reader when the control they used disappears, and never takes it from elsewhere. */
export function useTopicFocus(step: 'idle' | 'menu' | 'done' | 'failed') {
  const row = useRef<HTMLDivElement>(null)
  const choices = useRef<HTMLDivElement>(null)
  const toggle = useRef<HTMLButtonElement>(null)
  const back = useRef<HTMLButtonElement>(null)
  /** The reader used one of the controls and has not turned to anything else since. */
  const isLastUsed = useRef(false)
  const wasFocused = useRef(false)
  const previousStep = useRef(step)

  const isOwn = (target: EventTarget | null) =>
    target instanceof Node && Boolean(row.current?.contains(target) || choices.current?.contains(target))

  useEffect(() => {
    const notice = ({ target }: Event) => {
      if (!isOwn(target)) isLastUsed.current = false
    }
    document.addEventListener('pointerdown', notice)
    document.addEventListener('focusin', notice)
    return () => {
      document.removeEventListener('pointerdown', notice)
      document.removeEventListener('focusin', notice)
    }
  }, [])

  useEffect(() => {
    if (previousStep.current === step) return
    previousStep.current = step
    if (!wasFocused.current || step === 'menu') return
    // The control with the focus is still there.
    if (isOwn(document.activeElement)) return
    const target = step === 'done' ? back : toggle
    target.current?.focus({ preventScroll: true })
  }, [step])

  const noteUse = () => {
    isLastUsed.current = true
  }
  /** To be called before the step changes: afterwards a control that had the focus may be gone. */
  const remember = () => {
    const focused = document.activeElement
    // Safari does not focus a button on click or tap, so there the use itself has to count.
    wasFocused.current = isOwn(focused) || (focused === document.body && isLastUsed.current)
    isLastUsed.current = false
  }

  return { row, choices, toggle, back, noteUse, remember }
}
