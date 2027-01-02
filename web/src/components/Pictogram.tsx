import type { KeywordKind } from '../api'

export type PictogramName = KeywordKind | 'significance' | 'sensationalism' | 'negativity' | 'previous' | 'next' | 'overview' | 'markRead' | 'markUnread'

export const SHAPES: Record<PictogramName, string> = {
  // Ripples: how far it reaches.
  significance: 'M14 12a2 2 0 1 1-4 0a2 2 0 1 1 4 0M18 12a6 6 0 1 1-12 0a6 6 0 1 1 12 0M22 12a10 10 0 1 1-20 0a10 10 0 1 1 20 0',
  // Megaphone.
  sensationalism: 'M3 10v4h4l10 5V5L7 10zM7 14l1.5 6H11l-1.2-4.6M20.5 9.5v5',
  // Rain cloud.
  negativity: 'M7 15a4 4 0 0 1-.5-8a6 6 0 0 1 11.3 1.5A3.3 3.3 0 0 1 17.5 15zM8 18l-1 3M12.5 18l-1 3M17 18l-1 3',
  // Tag.
  topic: 'M3 4v7.5l9.5 9.5l8-8L11 4zM7.5 8v.5',
  // Head and shoulders.
  person: 'M16 8a4 4 0 1 1-8 0a4 4 0 1 1 8 0M4 21a8 7 0 0 1 16 0',
  // Building with columns.
  org: 'M3 9l9-6l9 6zM6 9v9M12 9v9M18 9v9M3 21h18',
  // Map pin.
  place: 'M12 22C7 16.5 5 13 5 10a7 7 0 0 1 14 0c0 3-2 6.5-7 12zM14.5 10a2.5 2.5 0 1 1-5 0a2.5 2.5 0 1 1 5 0',
  // Chevrons.
  previous: 'M15 5l-7 7l7 7',
  next: 'M9 5l7 7l-7 7',
  // List.
  overview: 'M8 6h13M8 12h13M8 18h13M3.5 6v.01M3.5 12v.01M3.5 18v.01',
  // Check mark.
  markRead: 'M4 12.5l5.5 5.5L20 6.5',
  // Return arrow.
  markUnread: 'M9 14L4 9l5-5M4 9h10a6 6 0 0 1 0 12h-3',
}

interface PictogramProps {
  name: PictogramName
  size?: number
  strokeWidth?: number
}

/** Hidden from screen readers: the same thing is always next to it in words, or is the name of the control it is in. */
export function Pictogram({ name, size = 16, strokeWidth = 1.5 }: PictogramProps) {
  return (
    <svg width={size} height={size} viewBox="0 0 24 24" aria-hidden="true" className="shrink-0">
      <path d={SHAPES[name]} fill="none" stroke="currentColor" strokeWidth={strokeWidth} strokeLinecap="round" strokeLinejoin="round" />
    </svg>
  )
}
