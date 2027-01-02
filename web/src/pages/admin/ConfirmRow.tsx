import type { ReactNode, RefObject } from 'react'

interface ConfirmRowProps {
  question: string
  confirmLabel: string
  onConfirm: () => void
  onCancel: () => void
  /** The button which opened this; it gets the focus back after "Ponechat". */
  openerRef: RefObject<HTMLButtonElement | null>
  /** While the row is busy, a confirmed action could not start. */
  isDisabled?: boolean
  /** Choices that belong to the confirmation. */
  children?: ReactNode
}

/** Asks in the row of a list, not in a dialog of the browser. */
export function ConfirmRow({ question, confirmLabel, onConfirm, onCancel, openerRef, isDisabled, children }: ConfirmRowProps) {
  const keep = () => {
    openerRef.current?.focus()
    onCancel()
  }
  return (
    <div className="mt-2 w-full text-sm">
      <p>{question}</p>
      {children}
      <div className="flex flex-wrap gap-4">
        <button type="button" className="py-2 font-semibold text-rust underline underline-offset-4 disabled:opacity-60" disabled={isDisabled} onClick={onConfirm}>
          {confirmLabel}
        </button>
        <button type="button" className="py-2 underline underline-offset-4" onClick={keep}>
          Ponechat
        </button>
      </div>
    </div>
  )
}
