import { useId, useRef, useState, type RefObject } from 'react'
import { api, type EventSummary } from '../api'
import { EventItem } from '../components/EventItem'
import { InstallDialog, InstallLine } from '../components/Install'
import { Loading, Problem } from '../components/Layout'
import { CATEGORIES, categoryLabel, longDate } from '../labels'
import { useLoad } from '../useLoad'
import { useReadToggles } from '../useReadToggles'
import { withTransition } from '../viewTransition'

const STAGGER_MS = 45

interface EventListProps {
  events: EventSummary[]
  isFiltered: boolean
  /** The server did return events, so an empty list means they have all been read. */
  hasLoaded: boolean
  onToggleRead: (event: EventSummary) => void
  /** The closing text, focusable from code. */
  endRef: RefObject<HTMLParagraphElement | null>
}

export function Overview() {
  const [filter, setFilter] = useState({ q: '', category: '', includeRead: false })
  const [text, setText] = useState('')
  const { data, error } = useLoad(JSON.stringify(filter), () => api.events(filter))
  const read = useReadToggles(data)
  const endRef = useRef<HTMLParagraphElement>(null)
  const isFiltered = filter.q !== '' || filter.category !== ''
  // A search looks through read events too, as the server does.
  const isShowingRead = filter.includeRead || filter.q !== ''
  const events = data?.map(read.apply).filter((event) => isShowingRead || !event.isRead)

  return (
    <>
      <h1 className="mt-6 font-serif text-4xl leading-tight first-letter:uppercase sm:text-5xl">{longDate(new Date())}</h1>
      <form
        role="search"
        className="mt-8 flex flex-wrap gap-3 text-sm"
        onSubmit={(event) => {
          event.preventDefault()
          setFilter({ ...filter, q: text.trim() })
        }}
      >
        <input
          type="search"
          aria-label="Hledat v událostech"
          placeholder="Hledat"
          value={text}
          onChange={(event) => {
            setText(event.target.value)
            if (event.target.value === '') setFilter({ ...filter, q: '' })
          }}
          className="min-w-0 flex-1 border-b border-line bg-transparent py-2 placeholder:text-slate"
        />
        <select
          aria-label="Kategorie"
          value={filter.category}
          onChange={(event) => setFilter({ ...filter, category: event.target.value })}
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
            onChange={(event) => setFilter({ ...filter, includeRead: event.target.checked })}
            className="accent-deep"
          />
          Zobrazit přečtené
        </label>
      </form>
      {read.hasFailed && (
        <p role="alert" className="mt-6 text-rust">
          Nepodařilo se to uložit. Zkus to znovu.
        </p>
      )}
      {error ? (
        <Problem error={error} />
      ) : events ? (
        <EventList
          events={events}
          isFiltered={isFiltered}
          hasLoaded={data!.length > 0}
          onToggleRead={(event) => withTransition(() => read.toggle(event))}
          endRef={endRef}
        />
      ) : (
        <Loading />
      )}
      {data && !isFiltered && <InstallLine nextFocus={endRef} />}
      {data && !isFiltered && <InstallDialog />}
    </>
  )
}

function EventList({ events, isFiltered, hasLoaded, onToggleRead, endRef }: EventListProps) {
  if (events.length === 0) {
    const unfiltered = hasLoaded ? 'Všechno přečteno. Hezký den.' : 'Za posledních 24 hodin se nestalo nic nového, co by prošlo tvým nastavením.'
    return (
      <p ref={endRef} tabIndex={-1} className="py-16 font-serif text-xl" style={{ viewTransitionName: 'end' }}>
        {isFiltered ? 'Nic takového se za posledních 24 hodin nenašlo.' : unfiltered}
      </p>
    )
  }

  return (
    <>
      {isFiltered ? (
        <ol className="mt-10">
          {events.map((event, index) => (
            <EventRow key={event.id} event={event} index={index} isInSection={false} onToggleRead={onToggleRead} />
          ))}
        </ol>
      ) : (
        sections(events).map((section) => <CategorySection key={section.category} {...section} onToggleRead={onToggleRead} />)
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

function CategorySection({ category, start, events, onToggleRead }: Section & Pick<EventListProps, 'onToggleRead'>) {
  const titleId = useId()
  return (
    <section aria-labelledby={titleId} className="mt-14 border-t-4 border-deep pt-3" style={{ viewTransitionName: `section-${category}` }}>
      <h2 id={titleId} className="font-serif text-3xl font-semibold text-deep sm:text-4xl">
        {categoryLabel(category)}
      </h2>
      <ol>
        {events.map((event, index) => (
          <EventRow key={event.id} event={event} index={start + index} isInSection onToggleRead={onToggleRead} />
        ))}
      </ol>
    </section>
  )
}

interface EventRowProps {
  event: EventSummary
  /** Position on the page, which delays the entrance. */
  index: number
  isInSection: boolean
  onToggleRead: (event: EventSummary) => void
}

function EventRow({ event, index, isInSection, onToggleRead }: EventRowProps) {
  return (
    <li className="rise" style={{ animationDelay: `${index * STAGGER_MS}ms`, viewTransitionName: `event-${event.id}` }}>
      <EventItem event={event} isInSection={isInSection} onToggleRead={() => onToggleRead(event)} />
    </li>
  )
}
