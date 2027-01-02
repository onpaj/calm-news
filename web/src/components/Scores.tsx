import type { EventSummary } from '../api'
import { score } from '../labels'
import { Pictogram } from './Pictogram'

const SCORES = [
  { name: 'significance', word: 'význam', meaning: 'Významnost' },
  { name: 'sensationalism', word: 'senzace', meaning: 'Míra senzace' },
  { name: 'negativity', word: 'negativita', meaning: 'Míra negativity' },
] as const

interface ScoresProps {
  event: Pick<EventSummary, (typeof SCORES)[number]['name']>
  /** Each score on one line, for the overview. */
  isInline?: boolean
}

/** No colours: a high number is not a warning. */
export function Scores({ event, isInline = false }: ScoresProps) {
  return (
    <ul aria-label="Hodnocení" className={`flex text-sm ${isInline ? 'flex-wrap gap-x-4' : 'gap-5'}`}>
      {SCORES.map(({ name, word, meaning }) => (
        <li key={name} className={`relative ${isInline ? 'flex gap-1.5' : ''}`}>
          <span aria-hidden="true" className="flex items-center gap-1.5">
            <Pictogram name={name} />
            {/* The line beside aligns with the number, not with the pictogram. */}
            <span className="self-baseline">{score(event[name])}</span>
          </span>
          <span aria-hidden="true" className="text-slate">
            {word}
          </span>
          <span className="sr-only">{`${meaning} ${score(event[name])} z 10`}</span>
        </li>
      ))}
    </ul>
  )
}
