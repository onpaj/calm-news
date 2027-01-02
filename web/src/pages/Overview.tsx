import { useId, useLayoutEffect, useRef, useState, type MouseEvent, type RefObject } from 'react'
import { useLocation } from 'react-router'
import { api, type EventSummary } from '../api'
import { CategoryNav, sectionId } from '../components/CategoryNav'
import { EventItem } from '../components/EventItem'
import type { DoneAction } from '../components/TopicActions'
import { InstallDialog, InstallLine } from '../components/Install'
import { Loading, Problem } from '../components/Layout'
import { CATEGORIES, categoryLabel, longDate } from '../labels'
import { forgetOverview, isPlainClick, pageTop, recallOverview, rememberOverview } from '../overviewMemory'
import { useLoad } from '../useLoad'
import { useReadToggles } from '../useReadToggles'
import { withTransition } from '../viewTransition'

const STAGGER_MS = 45
const NO_ACTIONS: ReadonlyMap<number, DoneAction> = new Map()
/** Events further down enter together, so that a jump to a category does not land on an empty place. */
const MAX_STAGGERED = 8

interface EventListProps {
  events: EventSummary[]
  isFiltered: boolean
  /** The server did return events, so an empty list means they have all been read. */
  hasLoaded: boolean
  onToggleRead: (event: EventSummary) => void
  onOpen: (click: MouseEvent) => void
  /** The list was already seen, so it does not enter again. */
  isRestored: boolean
  restoredActions: ReadonlyMap<number, DoneAction>
  onTopicsDone: (id: number, action: DoneAction | undefined) => void
  /** The closing text, focusable from code. */
  endRef: RefObject<HTMLParagraphElement | null>
}

export function Overview() {
  const { key: locationKey } = useLocation()
  const [snapshot] = useState(() => recallOverview(locationKey))
  const [filter, setFilter] = useState(snapshot?.filter ?? { q: '', category: '', includeRead: false })
  const [text, setText] = useState(filter.q)
  const { data, error } = useLoad(JSON.stringify(filter), () => api.events(filter), snapshot?.events)
  const read = useReadToggles(data)
  // Only for the snapshot: the items show their actions themselves.
  const doneActions = useRef(snapshot?.doneActions ?? NO_ACTIONS)
  const titleRef = useRef<HTMLHeadingElement>(null)
  const endRef = useRef<HTMLParagraphElement>(null)
  const isFiltered = filter.q !== '' || filter.category !== ''
  // A search looks through read events too, as the server does.
  const isShowingRead = filter.includeRead || filter.q !== ''
  const events = data?.map(read.apply).filter((event) => isShowingRead || !event.isRead)
  const isRestored = snapshot !== undefined && data === snapshot.events
  // Before the first paint, so that the top of the page does not flash by.
  useLayoutEffect(() => {
    if (!snapshot) return
    const shift = pageTop(titleRef.current) - snapshot.top
    // A reader who was at the very top stays there and sees the bar.
    window.scrollTo(0, snapshot.scrollY === 0 ? 0 : snapshot.scrollY + shift)
  }, [snapshot])
  // The page opened from here inherited the mode set in remember.
  useLayoutEffect(
    () => () => {
      window.history.scrollRestoration = 'auto'
    },
    [],
  )
  // An older snapshot would bring back the filter the reader has left.
  const changeFilter = (part: Partial<typeof filter>) => {
    forgetOverview()
    doneActions.current = NO_ACTIONS
    setFilter({ ...filter, ...part })
  }
  const noteTopicsDone = (id: number, action: DoneAction | undefined) => {
    const others = [...doneActions.current].filter(([other]) => other !== id)
    doneActions.current = new Map(action ? [...others, [id, action]] : others)
  }
  const remember = (click: MouseEvent) => {
    if (!data || !isPlainClick(click)) return
    rememberOverview({ locationKey, filter, events: data.map(read.apply), doneActions: doneActions.current, scrollY: window.scrollY, top: pageTop(titleRef.current) })
    // On return the browser would otherwise scroll after us, to a position that knows nothing of the update bar.
    window.history.scrollRestoration = 'manual'
  }

  return (
    // The space on the left is for the list of categories.
    <div className="lg:pl-52">
      <h1 ref={titleRef} className="mt-6 font-serif text-4xl leading-tight first-letter:uppercase sm:text-5xl">{longDate(new Date())}</h1>
      <form
        role="search"
        className="mt-8 flex flex-wrap gap-3 text-sm"
        onSubmit={(event) => {
          event.preventDefault()
          changeFilter({ q: text.trim() })
        }}
      >
        <input
          type="search"
          aria-label="Hledat v událostech"
          placeholder="Hledat"
          value={text}
          onChange={(event) => {
            setText(event.target.value)
            if (event.target.value === '') changeFilter({ q: '' })
          }}
          className="min-w-0 flex-1 border-b border-line bg-transparent py-2 placeholder:text-slate"
        />
        <select
          aria-label="Kategorie"
          value={filter.category}
          onChange={(event) => changeFilter({ category: event.target.value })}
          className="border-b border-line bg-mist py-2"
        >
          <option value="">Všechny kategorie</option>
          {Object.entries(CATEGORIES).map(([key, label]) => (
            <option key={key} value={key}>
              {label}
            </option>
          ))}
        </select>
        <label className="flex items-center gap-2 py-2">
          <input
            type="checkbox"
            checked={filter.includeRead}
            onChange={(event) => changeFilter({ includeRead: event.target.checked })}
            className="accent-deep"
          />
          Zobrazit přečtené
        </label>
      </form>
      {read.failedId !== undefined && (
        <p role="alert" className="mt-6 text-rust">
          Nepodařilo se to uložit. Zkus to znovu.
        </p>
      )}
      {/* The list of categories stays in view along all of this. */}
      <div className="relative">
        {error ? (
          <Problem error={error} />
        ) : events ? (
          <EventList
            events={events}
            isFiltered={isFiltered}
            hasLoaded={data!.length > 0}
            onToggleRead={(event) => withTransition(() => read.toggle(event))}
            onOpen={remember}
            isRestored={isRestored}
            restoredActions={isRestored ? snapshot.doneActions : NO_ACTIONS}
            onTopicsDone={noteTopicsDone}
            endRef={endRef}
          />
        ) : (
          <Loading />
        )}
        {data && !isFiltered && <InstallLine nextFocus={endRef} />}
      </div>
      {data && !isFiltered && <InstallDialog />}
    </div>
  )
}

function EventList({ events, isFiltered, hasLoaded, endRef, ...listProps }: EventListProps) {
  const rowProps = { ...listProps, order: events.map((event) => event.id) }
  if (events.length === 0) {
    const unfiltered = hasLoaded ? 'Všechno přečteno. Hezký den.' : 'Za posledních 24 hodin se nestalo nic nového, co by prošlo tvým nastavením.'
    return (
      <p ref={endRef} tabIndex={-1} className="py-16 font-serif text-xl" style={{ viewTransitionName: 'end' }}>
        {isFiltered ? 'Nic takového se za posledních 24 hodin nenašlo.' : unfiltered}
      </p>
    )
  }

  const groups = isFiltered ? [] : sections(events)
  return (
    <>
      {isFiltered ? (
        <ol className="mt-10">
          {events.map((event, index) => (
            <EventRow key={event.id} event={event} index={index} isInSection={false} {...rowProps} />
          ))}
        </ol>
      ) : (
        <>
          <CategoryNav categories={groups.map(({ category }) => category)} />
          {groups.map((section) => (
            <CategorySection key={section.category} {...section} {...rowProps} />
          ))}
        </>
      )}
      <footer className="mt-6 border-t border-ink pt-5 text-center font-serif text-lg text-slate" style={{ viewTransitionName: 'end' }}>
        <p ref={endRef} tabIndex={-1}>
          {isFiltered ? 'Víc toho k hledání není.' : 'To je vše podstatné. Hezký den.'}
        </p>
      </footer>
    </>
  )
}

interface Section {
  category: string
  /** Position of its first event on the page. */
  start: number
  events: EventSummary[]
}

/** The server sends events section by section, so a new one starts where the category changes. */
const sections = (events: EventSummary[]): Section[] =>
  events.reduce<Section[]>((done, event, index) => {
    const category = event.category in CATEGORIES ? event.category : ''
    const last = done.at(-1)
    return last?.category === category
      ? [...done.slice(0, -1), { ...last, events: [...last.events, event] }]
      : [...done, { category, start: index, events: [event] }]
  }, [])

type RowProps = Pick<EventListProps, 'onToggleRead' | 'onOpen' | 'isRestored' | 'restoredActions' | 'onTopicsDone'> & { order: readonly number[] }

function CategorySection({ category, start, events, ...rowProps }: Section & RowProps) {
  const titleId = useId()
  return (
    <section id={sectionId(category)} aria-labelledby={titleId} className="mt-14 scroll-mt-8 border-t-4 border-deep pt-3 lg:mt-20" style={{ viewTransitionName: `section-${category}` }}>
      <h2 id={titleId} tabIndex={-1} className="font-serif text-3xl font-semibold text-deep sm:text-4xl">
        {categoryLabel(category)}
      </h2>
      <ol>
        {events.map((event, index) => (
          <EventRow key={event.id} event={event} index={start + index} isInSection {...rowProps} />
        ))}
      </ol>
    </section>
  )
}

interface EventRowProps extends RowProps {
  event: EventSummary
  /** Position on the page, which delays the entrance. */
  index: number
  isInSection: boolean
}

function EventRow({ event, index, isInSection, order, isRestored, restoredActions, onTopicsDone, onToggleRead, onOpen }: EventRowProps) {
  return (
    <li
      className={isRestored ? undefined : 'rise'}
      style={{ animationDelay: isRestored ? undefined : `${Math.min(index, MAX_STAGGERED) * STAGGER_MS}ms`, viewTransitionName: `event-${event.id}` }}
    >
      <EventItem
        event={event}
        isInSection={isInSection}
        order={order}
        onToggleRead={() => onToggleRead(event)}
        onOpen={onOpen}
        topicMemory={{ restored: restoredActions.get(event.id), onDone: (action) => onTopicsDone(event.id, action) }}
      />
    </li>
  )
}
