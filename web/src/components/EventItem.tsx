import { Link } from 'react-router'
import type { EventSummary } from '../api'
import { categoryLabel, sourceCount } from '../labels'
import { Moon, VerdictLabel } from './Moon'
import { Thumbnail } from './Photo'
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
  // Not the line with the label: its warning colour would be too faint to read.
  const dimmed = event.isRead ? 'opacity-70' : ''

  return (
    <SwipeLeft label={toggleLabel} onSwipe={onToggleRead}>
      <article className="group relative grid grid-cols-[2.5rem_minmax(0,1fr)_auto] py-6">
        <div className={`pt-1.5 ${dimmed}`}>
          <Moon verdict={event.verdict} />
        </div>
        <div>
          {/* Dimmed as one: a summary with its own opacity would lie above the stretched link and take its clicks. */}
          <div className={dimmed}>
            <Title id={titleId} className="font-serif text-xl leading-snug text-balance sm:text-2xl">
              <Link to={`/udalost/${event.id}`} className="decoration-line underline-offset-4 after:absolute after:inset-0 group-hover:underline">
                {event.title}
              </Link>
            </Title>
            {event.isRead && <span className="sr-only">(přečteno)</span>}
            <p className="mt-2 line-clamp-3 leading-relaxed">{event.summary}</p>
          </div>
          <div className="mt-2 flex flex-wrap items-baseline gap-x-4 text-sm text-slate">
            <p>
              <VerdictLabel verdict={event.verdict} /> · {sourceCount(event.sourceCount)}
              {!isInSection && ` · ${categoryLabel(event.category)}`}
            </p>
            {/* Above the stretched link, otherwise a click would open the detail. */}
            <button
              type="button"
              aria-describedby={titleId}
              onClick={onToggleRead}
              className="relative z-10 cursor-pointer py-1 text-ink underline decoration-line underline-offset-4 hover:decoration-ink"
            >
              {toggleLabel}
            </button>
          </div>
        </div>
        {/* Lets clicks through to the stretched link, which a dimmed thumbnail would cover. */}
        <div className={`pointer-events-none ${dimmed}`}>
          <Thumbnail image={event.image} />
        </div>
      </article>
    </SwipeLeft>
  )
}
