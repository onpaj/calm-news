import { Link } from 'react-router'
import type { EventSummary } from '../api'
import { categoryLabel, sourceCount } from '../labels'
import { Moon, VerdictLabel } from './Moon'
import { Swipe } from './Swipe'
import { META_BUTTON_CLASS, TopicActions, TopicChoices, useTopicActions } from './TopicActions'

interface EventItemProps {
  event: EventSummary
  /** The heading of the section already says the category. */
  isInSection: boolean
  onToggleRead: () => void
}

export function EventItem({ event, isInSection, onToggleRead }: EventItemProps) {
  const Title = isInSection ? 'h3' : 'h2'
  const topicActions = useTopicActions(event)
  const { titleId } = topicActions
  const hasTopics = event.topics.length > 0
  const toggleLabel = event.isRead ? 'Vrátit mezi nepřečtené' : 'Přečteno'
  // Not the line with the label: its warning colour would be too faint to read.
  const dimmed = event.isRead ? 'opacity-70' : ''

  return (
    <Swipe
      label={toggleLabel}
      onSwipe={onToggleRead}
      actions={hasTopics && <TopicChoices actions={topicActions} />}
      isActionsOpen={topicActions.state.step === 'menu'}
      onOpenActions={topicActions.open}
      onCloseActions={topicActions.close}
    >
      <article className="group relative grid grid-cols-[1.75rem_1fr] gap-x-3 py-6">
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
            <button type="button" aria-describedby={titleId} onClick={onToggleRead} className={META_BUTTON_CLASS}>
              {toggleLabel}
            </button>
            {hasTopics && <TopicActions actions={topicActions} />}
          </div>
        </div>
      </article>
    </Swipe>
  )
}
