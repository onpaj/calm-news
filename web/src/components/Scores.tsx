import type { EventDetail } from '../api'
import { score } from '../labels'
import { Pictogram } from './Pictogram'

const SCORES = [
  { name: 'significance', word: 'význam', meaning: 'Významnost' },
  { name: 'sensationalism', word: 'senzace', meaning: 'Míra senzace' },
  { name: 'negativity', word: 'negativita', meaning: 'Míra negativity' },
] as const

/** No colours: a high number is not a warning. */
export function Scores({ event }: { event: EventDetail }) {
  return (
    <ul aria-label="Hodnocení" className="flex gap-5 text-sm">
      {SCORES.map(({ name, word, meaning }) => (
        <li key={name} className="relative">
          <span aria-hidden="true" className="flex items-center gap-1.5">
            <Pictogram name={name} />
            {score(event[name])}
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
