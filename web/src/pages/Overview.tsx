import { useId, useRef, useState, type RefObject } from 'react'
import { Link } from 'react-router'
import { api, type EventSummary } from '../api'
import { InstallDialog, InstallLine } from '../components/Install'
import { Loading, Problem } from '../components/Layout'
import { Moon, VerdictLabel } from '../components/Moon'
import { CATEGORIES, longDate, sourceCount } from '../labels'
import { useLoad } from '../useLoad'

const STAGGER_MS = 45

const categoryLabel = (category: string) => CATEGORIES[category] ?? 'Ostatní'

export function Overview() {
  const [filter, setFilter] = useState({ q: '', category: '' })
  const [text, setText] = useState('')
  const { data, error } = useLoad(JSON.stringify(filter), () => api.events(filter))
  const endRef = useRef<HTMLParagraphElement>(null)
  const isFiltered = filter.q !== '' || filter.category !== ''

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
      </form>
      {error ? <Problem error={error} /> : data ? <EventList events={data} isFiltered={isFiltered} endRef={endRef} /> : <Loading />}
      {data && !isFiltered && <InstallLine nextFocus={endRef} />}
      {data && !isFiltered && <InstallDialog />}
    </>
  )
}

interface EventListProps {
  events: EventSummary[]
  isFiltered: boolean
  /** The closing text, focusable from code. */
  endRef: RefObject<HTMLParagraphElement | null>
}

function EventList({ events, isFiltered, endRef }: EventListProps) {
  if (events.length === 0) {
    return (
      <p ref={endRef} tabIndex={-1} className="py-16 font-serif text-xl">
        {isFiltered ? 'Nic takového se za posledních 24 hodin nenašlo.' : 'Za posledních 24 hodin se nestalo nic, co by prošlo tvým nastavením.'}
      </p>
    )
  }

  return (
    <>
      {isFiltered ? (
        <ol className="mt-10">
          {events.map((event, index) => (
            <EventRow key={event.id} event={event} index={index} isInSection={false} />
          ))}
        </ol>
      ) : (
        sections(events).map((section) => <CategorySection key={section.category} {...section} />)
      )}
      <footer className="mt-6 border-t border-ink pt-5 text-center font-serif text-lg text-slate">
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

function CategorySection({ category, start, events }: Section) {
  const titleId = useId()
  return (
    <section aria-labelledby={titleId} className="mt-12 border-t border-line pt-4">
      <h2 id={titleId} className="text-sm tracking-widest text-slate uppercase">
        {categoryLabel(category)}
      </h2>
      <ol>
        {events.map((event, index) => (
          <EventRow key={event.id} event={event} index={start + index} isInSection />
        ))}
      </ol>
    </section>
  )
}

interface EventRowProps {
  event: EventSummary
  /** Position on the page, which delays the entrance. */
  index: number
  /** The heading of the section already says the category. */
  isInSection: boolean
}

function EventRow({ event, index, isInSection }: EventRowProps) {
  return (
    <li className="rise" style={{ animationDelay: `${index * STAGGER_MS}ms` }}>
      <EventItem event={event} isInSection={isInSection} />
    </li>
  )
}

function EventItem({ event, isInSection }: Omit<EventRowProps, 'index'>) {
  const Title = isInSection ? 'h3' : 'h2'
  return (
    <article className="group relative grid grid-cols-[1.75rem_1fr] gap-x-3 py-6">
      <div className="pt-1.5">
        <Moon verdict={event.verdict} />
      </div>
      <div>
        <Title className="font-serif text-xl leading-snug text-balance sm:text-2xl">
          <Link to={`/udalost/${event.id}`} className="decoration-line underline-offset-4 after:absolute after:inset-0 group-hover:underline">
            {event.title}
          </Link>
        </Title>
        <p className="mt-2 line-clamp-3 leading-relaxed">{event.summary}</p>
        <p className="mt-2 text-sm text-slate">
          <VerdictLabel verdict={event.verdict} /> · {sourceCount(event.sourceCount)}
          {!isInSection && ` · ${categoryLabel(event.category)}`}
        </p>
      </div>
    </article>
  )
}
