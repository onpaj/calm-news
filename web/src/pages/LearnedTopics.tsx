import { useState } from 'react'
import { api, type TopicLevel } from '../api'
import { forgetOverview } from '../overviewMemory'
import { useLoad } from '../useLoad'

// TopicPreferences.MaxLevel on the server.
const MAX_LEVEL = 6
const BUTTON_CLASS = 'py-2 text-sm underline underline-offset-4'

/** What the overview has learned from "more like this" and "less like this". Acts at once, outside the settings form's saving. */
export function LearnedTopics() {
  const { data, error } = useLoad('topics', api.topics)
  // Rows are only hidden, so that one the server refuses to forget returns to its place.
  const [hidden, setHidden] = useState<ReadonlySet<string>>(new Set())
  const [isAllForgotten, setIsAllForgotten] = useState(false)
  const [hasFailed, setHasFailed] = useState(false)

  if (error) return <p className="mt-3 text-slate">Naučená témata se nepodařilo načíst.</p>
  if (!data) return null

  const topics = isAllForgotten ? [] : data.filter(({ keyword }) => !hidden.has(keyword))

  const forget = async (keywords: string[], send: () => Promise<void>, onForgotten?: () => void) => {
    setHasFailed(false)
    setHidden((current) => new Set([...current, ...keywords]))
    // Before and after, for the same reasons as when the settings are saved.
    forgetOverview()
    try {
      await send()
      forgetOverview()
      onForgotten?.()
    } catch {
      setHidden((current) => new Set([...current].filter((keyword) => !keywords.includes(keyword))))
      setHasFailed(true)
    }
  }
  const forgetOne = (keyword: string) => void forget([keyword], () => api.forgetTopic(keyword))
  const forgetAll = () =>
    void forget(
      topics.map(({ keyword }) => keyword),
      api.forgetAllTopics,
      () => setIsAllForgotten(true),
    )

  return (
    <>
      {topics.length === 0 ? (
        <p className="mt-3 text-slate">Zatím nic. V přehledu u události zvol „Více takových“ nebo „Méně takových“ a přehled se podle toho příště upraví.</p>
      ) : (
        <>
          <TopicList title="Více" topics={topics.filter(({ level }) => level > 0)} onForget={forgetOne} />
          <TopicList title="Méně" topics={topics.filter(({ level }) => level < 0)} onForget={forgetOne} />
          <ForgetAll onConfirm={forgetAll} />
        </>
      )}
      {/* With everything forgotten, a topic that could not be forgotten on its own is gone as well. */}
      {hasFailed && !isAllForgotten && (
        <p role="alert" className="mt-3 text-sm text-rust">
          Nepodařilo se to uložit. Zkus to znovu.
        </p>
      )}
    </>
  )
}

function TopicList({ title, topics, onForget }: { title: string; topics: TopicLevel[]; onForget: (keyword: string) => void }) {
  if (topics.length === 0) return null
  return (
    <>
      <h3 className="mt-5 text-sm text-slate">{title}</h3>
      <ul>
        {topics.map(({ keyword, level }) => (
          <li key={keyword} className="flex items-center gap-4 border-b border-line">
            <span className="min-w-0 flex-1 py-2 wrap-anywhere">{keyword}</span>
            <LevelMarks level={Math.abs(level)} />
            <button type="button" aria-label={`Zapomenout ${keyword}`} className={BUTTON_CLASS} onClick={() => onForget(keyword)}>
              Zapomenout
            </button>
          </li>
        ))}
      </ul>
    </>
  )
}

function LevelMarks({ level }: { level: number }) {
  return (
    <span role="img" aria-label={`stupeň ${level} ze ${MAX_LEVEL}`} className="text-xs whitespace-nowrap text-deep">
      {'●'.repeat(level) + '○'.repeat(MAX_LEVEL - level)}
    </span>
  )
}

function ForgetAll({ onConfirm }: { onConfirm: () => void }) {
  const [isConfirming, setIsConfirming] = useState(false)
  if (!isConfirming) {
    return (
      <button type="button" className={`mt-4 block ${BUTTON_CLASS}`} onClick={() => setIsConfirming(true)}>
        Zapomenout vše
      </button>
    )
  }

  return (
    <p className="mt-4 text-sm">
      Přehled zapomene všechna témata.{' '}
      <button type="button" className="py-2 font-semibold text-rust underline underline-offset-4" onClick={onConfirm}>
        Opravdu zapomenout vše
      </button>
    </p>
  )
}
