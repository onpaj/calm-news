import type { ClaimStatus, KeywordKind, Verdict } from './api'

export const CATEGORIES: Record<string, string> = {
  domestic_politics: 'Domácí politika',
  world_politics: 'Světová politika',
  war_security: 'Válka a bezpečnost',
  economy: 'Ekonomika',
  business: 'Firmy',
  crime_accidents: 'Krimi a nehody',
  justice: 'Justice',
  health: 'Zdraví',
  science: 'Věda',
  tech: 'Technologie',
  society: 'Společnost',
  culture: 'Kultura',
  sport: 'Sport',
  celebrity_lifestyle: 'Celebrity a životní styl',
  weather_disasters: 'Počasí a katastrofy',
  local: 'Z regionů',
}

export const categoryLabel = (category: string) => CATEGORIES[category] ?? 'Ostatní'

/** `light` is how much of the moon is lit: how much of the story is settled. */
export const VERDICTS: Record<Verdict | 'none', { label: string; hint: string; light: number; isWarning: boolean }> = {
  confirmed: { label: 'Potvrzeno', hint: 'Potvrzuje víc nezávislých zdrojů nebo primární zdroj.', light: 1, isWarning: false },
  developing: { label: 'Vyvíjí se', hint: 'Událost probíhá a podstatná fakta se ještě mění.', light: 0.5, isWarning: false },
  single_source: { label: 'Jediný zdroj', hint: 'Všechno zatím stojí na jednom zdroji.', light: 0.25, isWarning: false },
  disputed: { label: 'Sporné', hint: 'Důvěryhodné zdroje si odporují.', light: 0.5, isWarning: true },
  misleading: { label: 'Zavádějící podání', hint: 'Jádro je pravdivé, ale zprávy ho podávají zavádějícím způsobem.', light: 0.25, isWarning: true },
  likely_false: { label: 'Pravděpodobně nepravda', hint: 'Dostupné důkazy tvrzení vyvracejí.', light: 0, isWarning: true },
  none: { label: 'Neověřeno', hint: 'Událost zatím neprošla ověřením.', light: 0, isWarning: false },
}

export const CLAIMS: Record<ClaimStatus, string> = {
  confirmed: 'Doloženo',
  reported: 'Uvádí zdroj',
  disputed: 'Sporné',
  speculation: 'Spekulace',
}

export const KEYWORD_KINDS: Record<KeywordKind, string> = {
  topic: 'Téma',
  person: 'Osoba',
  org: 'Organizace',
  place: 'Místo',
}

const scoreFormat = new Intl.NumberFormat('cs', { maximumFractionDigits: 1 })

export const score = (value: number) => scoreFormat.format(value)

const FEW = 5

export const sourceCount = (count: number) =>
  `${count} ${count === 1 ? 'zdroj' : count > 1 && count < FEW ? 'zdroje' : 'zdrojů'}`

const TIME_ZONE = 'Europe/Prague'

export const longDate = (date: Date) =>
  new Intl.DateTimeFormat('cs', { weekday: 'long', day: 'numeric', month: 'long', timeZone: TIME_ZONE }).format(date)

export const shortTime = (iso: string) =>
  new Intl.DateTimeFormat('cs', { day: 'numeric', month: 'numeric', hour: 'numeric', minute: '2-digit', timeZone: TIME_ZONE }).format(new Date(iso))

export const hostOf = (url: string) => (URL.canParse(url) ? new URL(url).hostname.replace(/^www\./, '') : url)

/** Links come from models and feeds, so anything but http(s) is not offered for clicking. */
export const isWebLink = (url: string) => /^https?:\/\//i.test(url)

/** What the button that changes the read mark offers. */
export const readLabel = (isRead: boolean) => (isRead ? 'Vrátit mezi nepřečtené' : 'Přečteno')
