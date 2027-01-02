import { VERDICTS } from '../labels'
import type { Verdict } from '../api'

const RADIUS = 9

/** Lit part of the moon = how much of the story is settled. Always next to the same thing in words. */
export function Moon({ verdict, size = 20 }: { verdict: Verdict | null; size?: number }) {
  const { light, isWarning } = VERDICTS[verdict ?? 'none']
  // The edge of the lit part is half an ellipse: bulging left above half light, right below it.
  const bulge = Math.abs(light * 2 - 1) * RADIUS
  const lit = `M12 ${12 - RADIUS}A${RADIUS} ${RADIUS} 0 0 1 12 ${12 + RADIUS}A${bulge} ${RADIUS} 0 0 ${light > 0.5 ? 1 : 0} 12 ${12 - RADIUS}`
  return (
    <svg width={size} height={size} viewBox="0 0 24 24" aria-hidden="true" className={`shrink-0 ${isWarning ? 'text-rust' : 'text-moon'}`}>
      {light > 0 && <path d={lit} fill="currentColor" />}
      <circle cx="12" cy="12" r={RADIUS} fill="none" stroke="currentColor" strokeWidth="1.5" />
    </svg>
  )
}

export function VerdictLabel({ verdict }: { verdict: Verdict | null }) {
  const { label, hint, isWarning } = VERDICTS[verdict ?? 'none']
  return (
    <span title={hint} className={isWarning ? 'font-semibold text-rust' : ''}>
      {label}
    </span>
  )
}
