import type { MouseEvent } from 'react'
import type { EventSummary } from './api'
import type { DoneAction } from './components/TopicActions'

export interface OverviewSnapshot {
  /** The history entry it belongs to. */
  locationKey: string
  filter: { q: string; category: string; includeRead: boolean }
  /** Everything loaded, with the read marks applied. */
  events: EventSummary[]
  /** Actions on topics that hold, by the id of their event. */
  doneActions: ReadonlyMap<number, DoneAction>
  scrollY: number
  /** Where the overview started on the page; the update bar above it may appear before the return. */
  top: number
}

/** Only in memory, so that a reload starts fresh. */
let remembered: OverviewSnapshot | undefined

export function rememberOverview(snapshot: OverviewSnapshot): void {
  remembered = snapshot
}

export function recallOverview(locationKey: string): OverviewSnapshot | undefined {
  return remembered?.locationKey === locationKey ? remembered : undefined
}

export function forgetOverview(): void {
  remembered = undefined
}

/** Distance from the top of the page, however far it is scrolled. */
export function pageTop(element: Element | null): number {
  return element ? element.getBoundingClientRect().top + window.scrollY : 0
}

/** False when the browser opens the link elsewhere: a modifier key or another button. */
export function isPlainClick(click: MouseEvent): boolean {
  return click.button === 0 && !click.ctrlKey && !click.metaKey && !click.shiftKey && !click.altKey
}
