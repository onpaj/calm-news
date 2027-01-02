/** What the overview passes to the detail in the history entry, so that it survives a reload. */
export interface FromOverview {
  readonly fromOverview: true
  /** Ids of the events on the page, as the reader saw them when leaving it. */
  readonly order: readonly number[]
}

interface Neighbours {
  readonly previous?: number
  readonly next?: number
}

/** Nothing for an event opened directly, or from a history entry older than the order. */
export function neighbours(order: readonly number[] | undefined, id: number): Neighbours {
  const index = order?.indexOf(id) ?? -1
  return order && index >= 0 ? { previous: order[index - 1], next: order[index + 1] } : {}
}
