import { Link } from 'react-router'
import type { EventSummary } from '../api'
import { categoryLabel, sourceCount } from '../labels'
import { Moon, VerdictLabel } from './Moon'
import { SwipeLeft } from './SwipeLeft'

interface EventItemProps {
  event: EventSummary
  /** The heading of the section already says the category. */
  isInSection: boolean
  onToggleRead: () => void
}

export function EventItem({ event, isInSection, onToggleRead }: EventItemProps) {
  const Title = isInSection ? 'h3' : 'h2'
  const titleId = `udalost-${event.id}`
  const toggleLabel = event.isRead ? 'Vrátit mezi nepřečtené' : 'Přečteno'

  return (
    <SwipeLeft label={toggleLabel} onSwipe={onToggleRead}>
      <article className={`group relative grid grid-cols-[1.75rem_1fr] gap-x-3 py-6 ${event.isRead ? 'opacity-70' : ''}`}>
        <div className="pt-1.5">
          <Moon verdict={event.verdict} />
        </div>
        <div>
          <Title id={titleId} className="font-serif text-xl leading-snug text-balance sm:text-2xl">
            <Link to={`/udalost/${event.id}`} className="decoration-line underline-offset-4 after:absolute after:inset-0 group-hover:underline">
              {event.title}
            </Link>
          </Title>
          {event.isRead && <span className="sr-only">(přečteno)</span>}
          <p className="mt-2 line-clamp-3 leading-relaxed">{event.summary}</p>
          {/* Slate would be too faint to read once the whole article is dimmed. */}
          <p className={`mt-2 text-sm ${event.isRead ? 'text-ink' : 'text-slate'}`}>
            <VerdictLabel verdict={event.verdict} /> · {sourceCount(event.sourceCount)}
            {!isInSection && ` · ${categoryLabel(event.category)}`}
            {/* Above the stretched link, otherwise a click would open the detail. */}
            <button
              type="button"
              aria-describedby={titleId}
              onClick={onToggleRead}
              className="relative z-10 ml-4 cursor-pointer py-1 text-ink underline decoration-line underline-offset-4 hover:decoration-ink"
            >
              {toggleLabel}
            </button>
          </p>
        </div>
      </article>
    </SwipeLeft>
  )
}
