import type { Keyword } from '../api'
import { KEYWORD_KINDS } from '../labels'
import { Pictogram } from './Pictogram'

export function Keywords({ keywords }: { keywords: Keyword[] | undefined }) {
  if (!keywords?.length) return null
  return (
    <ul aria-label="Klíčová slova" className="mt-8 flex flex-wrap gap-2 text-sm text-slate">
      {keywords.map(({ text, kind }) => (
        <li key={text} className="relative flex max-w-full items-center gap-1.5 border border-line px-2 py-0.5">
          <Pictogram name={kind} />
          <span className="min-w-0 break-words">
            <span className="sr-only">{KEYWORD_KINDS[kind]}: </span>
            {text}
          </span>
        </li>
      ))}
    </ul>
  )
}
