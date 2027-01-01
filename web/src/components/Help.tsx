import { useId, useState, type ReactNode } from 'react'

/** A "?" button and the explanation it opens. Opened by a tap, because hovering does not exist on phones. */
export function useHelp(topic: string, explanation: ReactNode) {
  const [isOpen, setIsOpen] = useState(false)
  const id = useId()
  const button = (
    <button
      type="button"
      aria-label={`Vysvětlení: ${topic}`}
      aria-expanded={isOpen}
      aria-controls={isOpen ? id : undefined}
      className="ml-2 inline-flex size-6 items-center justify-center rounded-full border border-slate align-middle font-sans text-sm text-slate hover:bg-haze"
      onClick={() => setIsOpen(!isOpen)}
    >
      ?
    </button>
  )
  const panel = isOpen && (
    <div id={id} className="mt-3 space-y-2 border-l-2 border-line pl-4 text-sm text-slate">
      {explanation}
    </div>
  )
  return { button, panel }
}
