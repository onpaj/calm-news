import { useEffect, type MouseEvent } from 'react'
import { Link } from 'react-router'
import type { EventSummary } from '../api'
import type { FromOverview } from '../eventOrder'
import { categoryLabel, readLabel, sourceCount } from '../labels'
import { useFinePointer } from '../useFinePointer'
import { Moon, VerdictLabel } from './Moon'
import { Thumbnail } from './Photo'
import { ReadButton } from './ReadButton'
import { Scores } from './Scores'
import { Swipe } from './Swipe'
import { TopicActions, TopicChoices, useTopicActions, type TopicMemory } from './TopicActions'

interface EventItemProps {
  event: EventSummary
  /** The heading of the section already says the category. */
  isInSection: boolean
  /** Ids of all events on the page, for stepping through them in the detail. */
  order: readonly number[]
  onToggleRead: () => void
  /** The link to the event was clicked. */
  onOpen: (click: MouseEvent) => void
  topicMemory: TopicMemory
}

export function EventItem({ event, isInSection, order, onToggleRead, onOpen, topicMemory }: EventItemProps) {
  const Title = isInSection ? 'h3' : 'h2'
  const topicActions = useTopicActions(event, topicMemory)
  const hasFinePointer = useFinePointer()
  const { titleId } = topicActions
  const hasTopics = event.topics.length > 0
  // Only one form of the actions: with a mouse they are buttons, and a finger on the same device gets those too.
  const hasStrip = hasTopics && !hasFinePointer
  const isStripLeftOpen = hasFinePointer && topicActions.state.step === 'menu'
  const { close } = topicActions
  // Otherwise the strip would be open again once the mouse is disconnected.
  useEffect(() => {
    if (isStripLeftOpen) close()
  }, [isStripLeftOpen, close])
  // Opening the actions again would replace the confirmation and its way back.
  const canOpenActions = topicActions.state.step !== 'done'
  const toggleLabel = readLabel(event.isRead)
  // Not the line with the label: its warning colour would be too faint to read.
  const dimmed = event.isRead ? 'opacity-70' : ''

  return (
    <Swipe
      label={toggleLabel}
      onSwipe={onToggleRead}
      actions={hasStrip && <TopicChoices actions={topicActions} />}
      isActionsOpen={hasStrip && topicActions.state.step === 'menu'}
      onOpenActions={canOpenActions ? topicActions.open : undefined}
      onCloseActions={close}
    >
      <article className="group relative grid grid-cols-[2.5rem_minmax(0,1fr)_auto] py-6 lg:py-8">
        <div className={`pt-1.5 ${dimmed}`}>
          <Moon verdict={event.verdict} />
        </div>
        {/* Beside a thumbnail on a phone, a long Czech word is wider than the column. */}
        <div className="hyphens-auto break-words [hyphenate-limit-chars:12]">
          {/* Dimmed as one: a summary with its own opacity would lie above the stretched link and take its clicks. */}
          <div className={dimmed}>
            <Title id={titleId} className="font-serif text-xl leading-snug text-balance sm:text-2xl">
              <Link to={`/udalost/${event.id}`} state={{ fromOverview: true, order } satisfies FromOverview} onClick={onOpen} className="decoration-line underline-offset-4 after:absolute after:inset-0 group-hover:underline">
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
            {/* Lets clicks through to the stretched link. */}
            <div className="pointer-events-none">
              <Scores event={event} isInline />
            </div>
            <ReadButton label={toggleLabel} isRead={event.isRead} describedBy={titleId} onClick={onToggleRead} />
            {hasTopics && !hasFinePointer && <TopicActions actions={topicActions} hasButtons={false} />}
          </div>
          {hasTopics && hasFinePointer && <TopicActions actions={topicActions} hasButtons />}
        </div>
        {/* Lets clicks through to the stretched link, which a dimmed thumbnail would cover. */}
        <div className={`pointer-events-none ${dimmed}`}>
          <Thumbnail image={event.image} />
        </div>
      </article>
    </Swipe>
  )
}
