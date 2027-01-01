import { useState } from 'react'
import { Link } from 'react-router'
import { api, type EventSummary } from '../api'
import { Loading, Problem } from '../components/Layout'
import { Moon, VerdictLabel } from '../components/Moon'
import { CATEGORIES, longDate, sourceCount } from '../labels'
import { useLoad } from '../useLoad'

const STAGGER_MS = 45

export function Overview() {
  const [filter, setFilter] = useState({ q: '', category: '' })
  const [text, setText] = useState('')
  const { data, error } = useLoad(JSON.stringify(filter), () => api.events(filter))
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
      {error ? <Problem error={error} /> : data ? <EventList events={data} isFiltered={isFiltered} /> : <Loading />}
    </>
  )
}

function EventList({ events, isFiltered }: { events: EventSummary[]; isFiltered: boolean }) {
  if (events.length === 0) {
    return (
      <p className="py-16 font-serif text-xl">
        {isFiltered ? 'Nic takového se za posledních 24 hodin nenašlo.' : 'Za posledních 24 hodin se nestalo nic, co by prošlo tvým nastavením.'}
      </p>
    )
  }

  return (
    <>
      <ol className="mt-10">
        {events.map((event, index) => (
          <li key={event.id} className="rise" style={{ animationDelay: `${index * STAGGER_MS}ms` }}>
            <EventItem event={event} />
          </li>
        ))}
      </ol>
      <footer className="mt-6 border-t border-ink pt-5 text-center font-serif text-lg text-slate">
        {isFiltered ? 'Víc toho k hledání není.' : 'To je vše podstatné. Hezký den.'}
      </footer>
    </>
  )
}

function EventItem({ event }: { event: EventSummary }) {
  return (
    <article className="group relative grid grid-cols-[1.75rem_1fr] gap-x-3 py-6">
      <div className="pt-1.5">
        <Moon verdict={event.verdict} />
      </div>
      <div>
        <h2 className="font-serif text-xl leading-snug text-balance sm:text-2xl">
          <Link to={`/udalost/${event.id}`} className="decoration-line underline-offset-4 after:absolute after:inset-0 group-hover:underline">
            {event.title}
          </Link>
        </h2>
        <p className="mt-2 line-clamp-3 leading-relaxed">{event.summary}</p>
        <p className="mt-2 text-sm text-slate">
          <VerdictLabel verdict={event.verdict} /> · {sourceCount(event.sourceCount)} · {CATEGORIES[event.category] ?? 'Ostatní'}
        </p>
      </div>
    </article>
  )
}
