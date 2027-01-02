import { useLayoutEffect, useMemo, type MouseEvent, type ReactNode } from 'react'
import { Link, useLocation, useNavigate, useNavigationType, useParams } from 'react-router'
import { api, ApiError, type EventDetail } from '../api'
import { DetailActions, RefusedMark } from '../components/DetailActions'
import { ExternalLink } from '../components/ExternalLink'
import { Keywords } from '../components/Keywords'
import { Loading, Problem } from '../components/Layout'
import { Moon, VerdictLabel } from '../components/Moon'
import { DetailPhoto } from '../components/Photo'
import { Pictogram } from '../components/Pictogram'
import { Scores } from '../components/Scores'
import { CATEGORIES, CLAIMS, hostOf, shortTime, sourceCount, VERDICTS } from '../labels'
import { isPlainClick, markInOverview } from '../overviewMemory'
import { useLoad } from '../useLoad'
import { afterMarks, useReadToggles } from '../useReadToggles'

const NOT_FOUND = 404
const NOTABLE_HYPE = 5

export function Detail() {
  const { id = '' } = useParams()
  const navigationType = useNavigationType()
  // Going back and reloading are left to the browser, which knows the position.
  useLayoutEffect(() => {
    if (navigationType !== 'POP') window.scrollTo(0, 0)
  }, [id, navigationType])
  const { data, error } = useLoad(id, () => afterMarks(Number(id), () => api.event(id)))
  const list = useMemo(() => data && [data], [data])
  // Here rather than in Event, so that a refusal is still announced after stepping to another event.
  const read = useReadToggles(list, markInOverview)
  if (error) {
    return (
      <>
        <RefusedMark failedId={read.failedId} eventId={Number(id)} />
        <Problem error={error.status === NOT_FOUND ? new ApiError(NOT_FOUND, 'Tahle událost už v přehledu není. Starší události se po 30 dnech mažou.') : error} />
      </>
    )
  }
  return data ? <Event event={{ ...data, isRead: read.apply(data).isRead }} read={read} /> : <Loading />
}

function Event({ event, read }: { event: EventDetail; read: ReturnType<typeof useReadToggles> }) {
  const { review } = event
  const location = useLocation()
  const navigate = useNavigate()
  // Back in history, so that the overview is the one the reader left.
  const back = (click: MouseEvent) => {
    if (!location.state?.fromOverview || !isPlainClick(click)) return
    click.preventDefault()
    void navigate(-1)
  }
  return (
    <article className="rise mt-6">
      <p className="flex items-center gap-1.5 text-sm text-slate">
        <Link to="/" onClick={back} className="inline-flex items-center gap-1.5 underline underline-offset-4">
          <Pictogram name="overview" />
          Přehled
        </Link>
        <span>/ {CATEGORIES[event.category] ?? 'Ostatní'}</span>
      </p>
      <DetailActions event={event} failedId={read.failedId} onToggleRead={() => read.toggle(event)} onStep={read.dismissFailure} />
      <h1 className="mt-4 font-serif text-3xl leading-tight text-balance sm:text-4xl">{event.title}</h1>
      <div className="mt-5 grid gap-4 sm:grid-cols-[minmax(0,1fr)_auto] sm:gap-8">
        <div className="flex items-start gap-3">
          <Moon verdict={event.verdict} size={28} />
          <p className="text-sm">
            <VerdictLabel verdict={event.verdict} /> · {sourceCount(event.sourceCount)}
            <br />
            <span className="text-slate">{VERDICTS[event.verdict ?? 'none'].hint}</span>
          </p>
        </div>
        <Scores event={event} />
      </div>
      <DetailPhoto image={event.image} />
      <p className="mt-6 font-serif text-lg leading-relaxed">{event.summary}</p>
      {review && (
        <>
          {review.hypeScore >= NOTABLE_HYPE && <p className="mt-4 border-l-2 border-rust pl-4">Média tuhle zprávu podávají dramatičtěji, než odpovídá jejímu dopadu.</p>}
          {review.context && <Section title="Souvislosti">{review.context}</Section>}
          <Section title="Co je doložené a co ne">
            <ul className="divide-y divide-line">
              {review.claims.map((claim) => (
                <li key={claim.text} className="grid gap-1 py-3 sm:grid-cols-[7rem_1fr] sm:gap-4">
                  <span className={`text-sm ${claim.status === 'disputed' ? 'font-semibold text-rust' : 'text-slate'}`}>{CLAIMS[claim.status]}</span>
                  <span>
                    {claim.text} <Links urls={claim.sources} />
                  </span>
                </li>
              ))}
            </ul>
          </Section>
          {review.unknowns && <Section title="Co se zatím neví">{review.unknowns}</Section>}
          {review.primarySourceUrl && (
            <Section title="Primární zdroj">
              <Links urls={[review.primarySourceUrl]} />
            </Section>
          )}
        </>
      )}
      <Section title="Kdo o tom píše">
        <ul className="divide-y divide-line">
          {event.articles.map((article) => (
            <li key={article.url} className="py-3">
              <ExternalLink url={article.url}>{article.title}</ExternalLink>
              <span className="block text-sm text-slate">
                {article.source}, {shortTime(article.publishedAt)}
              </span>
            </li>
          ))}
        </ul>
      </Section>
      <Keywords keywords={event.keywords} />
      {review && <p className="mt-10 text-sm text-slate">Shrnutí a ověření napsal jazykový model {shortTime(review.createdAt)}. Může se mýlit, proto jsou u tvrzení odkazy.</p>}
    </article>
  )
}

function Section({ title, children }: { title: string; children: ReactNode }) {
  return (
    <section className="mt-10 leading-relaxed">
      <h2 className="mb-2 font-serif text-xl">{title}</h2>
      {children}
    </section>
  )
}

function Links({ urls }: { urls: string[] }) {
  return (
    <span className="text-sm">
      {urls.map((url, index) => (
        <span key={url}>
          {index > 0 && ', '}
          <ExternalLink url={url}>{hostOf(url)}</ExternalLink>
        </span>
      ))}
    </span>
  )
}
