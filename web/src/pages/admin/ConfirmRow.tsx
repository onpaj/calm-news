import type { ReactNode } from 'react'

interface ConfirmRowProps {
  question: string
  confirmLabel: string
  onConfirm: () => void
  onCancel: () => void
  /** Choices that belong to the confirmation. */
  children?: ReactNode
}

/** Asks in the row of a list, not in a dialog of the browser. */
export function ConfirmRow({ question, confirmLabel, onConfirm, onCancel, children }: ConfirmRowProps) {
  return (
    <div className="mt-2 w-full text-sm">
      <p>{question}</p>
      {children}
      <div className="flex flex-wrap gap-4">
        <button type="button" className="py-2 font-semibold text-rust underline underline-offset-4" onClick={onConfirm}>
          {confirmLabel}
        </button>
        <button type="button" className="py-2 underline underline-offset-4" onClick={onCancel}>
          Ponechat
        </button>
      </div>
    </div>
  )
}
