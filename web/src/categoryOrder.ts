import { CATEGORIES } from './labels'

/** Listed keys first, then the rest of CATEGORIES in its own order. Unknown keys are dropped. */
export const fullOrder = (preferred: string[]): string[] => {
  const all = Object.keys(CATEGORIES)
  return [...new Set([...preferred.filter((key) => all.includes(key)), ...all])]
}

/** A new array with `key` one place up (-1) or down (1). Unchanged at either end. */
export const move = (order: string[], key: string, by: -1 | 1): string[] => {
  const from = order.indexOf(key)
  const neighbour = order[from + by]
  if (from < 0 || neighbour === undefined) return order
  return order.map((item) => (item === key ? neighbour : item === neighbour ? key : item))
}
