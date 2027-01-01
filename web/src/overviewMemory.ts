import type { MouseEvent } from 'react'
import type { EventSummary } from './api'

export interface OverviewSnapshot {
  /** The history entry it belongs to. */
  locationKey: string
  filter: { q: string; category: string; includeRead: boolean }
  /** Everything loaded, with the read marks applied. */
  events: EventSummary[]
  scrollY: number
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

/** False when the browser opens the link elsewhere: a modifier key or another button. */
export function isPlainClick(click: MouseEvent): boolean {
  return click.button === 0 && !click.ctrlKey && !click.metaKey && !click.shiftKey && !click.altKey
}
