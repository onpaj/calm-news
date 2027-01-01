import { useId, type ReactNode } from 'react'
import { useHelp } from './Help'

/** A titled section of a form with a "?" next to the title. */
export function ExplainedFieldset({ title, help, children }: { title: string; help: ReactNode; children: ReactNode }) {
  const titleId = useId()
  const { button, panel } = useHelp(title, help)
  return (
    <fieldset className="mt-12" aria-labelledby={titleId}>
      <legend className="font-serif text-xl">
        <span id={titleId}>{title}</span>
        {button}
      </legend>
      {panel}
      {children}
    </fieldset>
  )
}
