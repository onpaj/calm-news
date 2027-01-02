import { useId, useRef, useState, type ReactNode } from 'react'
import { api, ApiError, type Profile, type Thresholds } from '../api'
import { ExplainedFieldset } from '../components/ExplainedFieldset'
import { useHelp } from '../components/Help'
import { InstallSetting } from '../components/Install'
import { Loading, Problem } from '../components/Layout'
import { forgetOverview } from '../overviewMemory'
import { useLoad } from '../useLoad'
import { CategoryList } from './CategoryList'
import { LearnedTopics } from './LearnedTopics'
import {
  CATEGORIES_HELP,
  DIGEST_HELP,
  LEARNED_HELP,
  NEGATIVITY_HELP,
  SENSATIONALISM_HELP,
  SIGNIFICANCE_HELP,
} from './settingsHelp'

const SCALE_MAX = 10
const HOURS = Array.from({ length: 24 }, (_, hour) => hour)

export function Settings() {
  const { data, error } = useLoad('profile', api.profile)
  if (error) return <Problem error={error} />
  return data ? <SettingsForm initial={data} /> : <Loading />
}

function SettingsForm({ initial }: { initial: Profile }) {
  const [profile, setProfile] = useState(initial)
  const [status, setStatus] = useState<{ text: string; isError: boolean } | null>(null)
  const change = (part: Partial<Profile>) => {
    setProfile({ ...profile, ...part })
    setStatus(null)
  }
  const changeThresholds = (part: Partial<Thresholds>) => change({ thresholds: { ...profile.thresholds, ...part } })

  const save = async () => {
    // The settings decide what the overview holds. Forgotten now, because the reader may go back while this runs
    // or the answer may get lost, and again after, for a snapshot taken meanwhile.
    forgetOverview()
    try {
      setProfile(await api.saveProfile(profile))
      forgetOverview()
      setStatus({ text: 'Uloženo.', isError: false })
    } catch (error) {
      setStatus({ text: error instanceof ApiError ? error.message : 'Uložení se nepovedlo.', isError: true })
    }
  }

  return (
    <form
      className="mt-6"
      onSubmit={(event) => {
        event.preventDefault()
        void save()
      }}
    >
      <h1 className="font-serif text-4xl">Nastavení</h1>

      <fieldset className="mt-10">
        <legend className="font-serif text-xl">Co se do přehledu dostane</legend>
        <Slider
          label="Nejnižší významnost"
          low="delší přehled"
          high="kratší přehled"
          help={SIGNIFICANCE_HELP}
          value={profile.thresholds.minSignificance}
          onChange={(minSignificance) => changeThresholds({ minSignificance })}
        />
        <Slider
          label="Nejvyšší míra senzace"
          low="jen věcné titulky"
          high="i clickbait"
          help={SENSATIONALISM_HELP}
          value={profile.thresholds.maxSensationalism}
          onChange={(maxSensationalism) => changeThresholds({ maxSensationalism })}
        />
        <Slider
          label="Nejvyšší míra negativity"
          low="méně špatných zpráv"
          high="bez omezení"
          help={NEGATIVITY_HELP}
          value={profile.thresholds.maxNegativity}
          onChange={(maxNegativity) => changeThresholds({ maxNegativity })}
        />
      </fieldset>

      <ExplainedFieldset title="Kategorie" help={CATEGORIES_HELP}>
        <CategoryList thresholds={profile.thresholds} onChange={changeThresholds} />
      </ExplainedFieldset>

      <ExplainedFieldset title="Co se přehled naučil" help={LEARNED_HELP}>
        <LearnedTopics />
      </ExplainedFieldset>

      <ExplainedFieldset title="Denní přehled e-mailem" help={DIGEST_HELP}>
        <div className="mt-3 flex flex-wrap gap-6">
          <label className="flex-1 basis-60 text-sm text-slate">
            E-mail (prázdný = neposílat)
            <input
              type="email"
              autoComplete="email"
              className="mt-1 block w-full border-b border-line bg-transparent py-2 text-base text-ink"
              value={profile.digestEmail ?? ''}
              onChange={(event) => change({ digestEmail: event.target.value || null })}
            />
          </label>
          <label className="text-sm text-slate">
            Hodina
            <select
              className="mt-1 block border-b border-line bg-mist py-2 text-base text-ink"
              value={profile.digestHour}
              onChange={(event) => change({ digestHour: Number(event.target.value) })}
            >
              {HOURS.map((hour) => (
                <option key={hour} value={hour}>
                  {hour}:00
                </option>
              ))}
            </select>
          </label>
        </div>
      </ExplainedFieldset>

      <div className="mt-10 flex items-center gap-4">
        <button type="submit" className="bg-ink px-6 py-3 text-mist hover:bg-deep">
          Uložit nastavení
        </button>
        <p role="status" className={status?.isError ? 'text-rust' : 'text-slate'}>
          {status?.text}
        </p>
      </div>

      <OtherDevices accessKey={profile.accessKey} />
    </form>
  )
}

interface SliderProps {
  label: string
  /** What the lowest and the highest value do. */
  low: string
  high: string
  help: ReactNode
  value: number
  onChange: (value: number) => void
}

function Slider({ label, low, high, help, value, onChange }: SliderProps) {
  const id = useId()
  const endsId = `${id}-ends`
  const { button, panel } = useHelp(label, help)
  return (
    <div className="mt-5">
      <div className="flex items-center justify-between">
        <span>
          <label htmlFor={id}>{label}</label>
          {button}
        </span>
        <output htmlFor={id} className="tabular-nums">
          {value.toLocaleString('cs')}
        </output>
      </div>
      <input
        id={id}
        type="range"
        min={0}
        max={SCALE_MAX}
        step={0.5}
        value={value}
        aria-describedby={endsId}
        className="mt-2 w-full"
        onChange={(event) => onChange(Number(event.target.value))}
      />
      <div id={endsId} className="flex justify-between gap-4 text-sm text-slate">
        <span>0 · {low}</span> <span className="text-right">{high} · {SCALE_MAX}</span>
      </div>
      {panel}
    </div>
  )
}

function OtherDevices({ accessKey }: { accessKey: string }) {
  const headingRef = useRef<HTMLHeadingElement>(null)
  const [isVisible, setIsVisible] = useState(false)
  const origin = window.location.origin
  // After "#", so that the key does not end up in server logs.
  const links = [
    { label: 'Otevřít na dalším zařízení', value: `${origin}/profil#${accessKey}` },
    { label: 'Čtečka RSS', value: `${origin}/feed.xml?profile=${accessKey}` },
    { label: 'Claude a další klienti MCP: adresa', value: `${origin}/mcp` },
    { label: 'Claude a další klienti MCP: hlavička Authorization', value: `Bearer ${accessKey}` },
  ]
  return (
    <section className="mt-16 border-t border-line pt-8">
      <h2 ref={headingRef} tabIndex={-1} className="font-serif text-xl">
        Jinde než v tomhle prohlížeči
      </h2>
      <InstallSetting nextFocus={headingRef} />
      <p className="mt-2 text-slate">Odkazy fungují jako heslo k tvému nastavení, nikomu je neposílej. Ulož si je: bez nich se k přehledu po smazání cookies nedostaneš.</p>
      {isVisible ? (
        <dl className="mt-4">
          {links.map(({ label, value }) => (
            <div key={label} className="border-b border-line py-3">
              <dt className="text-sm text-slate">{label}</dt>
              <dd className="font-mono text-sm break-all select-all">{value}</dd>
            </div>
          ))}
        </dl>
      ) : (
        <button type="button" className="mt-4 border border-ink px-5 py-2 hover:bg-haze" onClick={() => setIsVisible(true)}>
          Ukázat odkazy
        </button>
      )}
      <DeleteProfile />
    </section>
  )
}

function DeleteProfile() {
  const [step, setStep] = useState<'idle' | 'confirm' | 'failed'>('idle')
  if (step === 'idle') {
    return (
      <button type="button" className="mt-10 block py-2 text-sm text-rust underline underline-offset-4" onClick={() => setStep('confirm')}>
        Smazat nastavení a e-mail
      </button>
    )
  }

  return (
    <p className="mt-10 text-sm">
      {step === 'failed' ? 'Smazání se nepovedlo. Zkus to znovu. ' : 'Nejde to vrátit a k přehledu budeš znovu potřebovat pozvánku. '}
      <button
        type="button"
        className="py-2 font-semibold text-rust underline underline-offset-4"
        onClick={() => api.deleteProfile().then(() => window.location.assign('/'), () => setStep('failed'))}
      >
        Opravdu smazat
      </button>
    </p>
  )
}
