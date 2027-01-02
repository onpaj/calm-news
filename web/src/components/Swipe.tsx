import type { ReactNode } from 'react'
import { ACTIONS_CONTROL, COMMIT_DISTANCE_PX, useSwipe } from './useSwipe'

interface SwipeProps {
  /** What a swipe to the right does. */
  label: string
  onSwipe: () => void
  /** The content of the strip a swipe to the left opens. Without it that swipe does nothing. */
  actions?: ReactNode
  isActionsOpen?: boolean
  onOpenActions?: () => void
  onCloseActions?: () => void
  children: ReactNode
}

export function Swipe({ label, onSwipe, actions, isActionsOpen = false, onOpenActions, onCloseActions, children }: SwipeProps) {
  const { container, offset, handlers } = useSwipe({
    onSwipe,
    isActionsOpen,
    onOpenActions: actions ? onOpenActions : undefined,
    onCloseActions,
  })
  // Only the way back is animated; during the swipe the content stays under the finger.
  const isResting = offset === 0
  const stripTransition = isResting ? 'motion-safe:transition-[width]' : ''

  return (
    // Pinch zoom stays available: pan-y alone would switch it off over the whole list.
    <div ref={container} className="relative touch-pan-y touch-pinch-zoom" {...handlers}>
      {/* Both strips are as wide as what the content has uncovered, so they never show through the see-through article,
          and a little lower than the item, or they would cover the descenders of the section heading above. */}
      <div
        aria-hidden="true"
        className={`absolute inset-y-1 left-0 flex items-center justify-start overflow-hidden bg-deep text-mist ${stripTransition}`}
        style={{ width: Math.max(offset, 0) }}
      >
        <span className="shrink-0 px-1 text-center text-sm font-semibold" style={{ width: COMMIT_DISTANCE_PX }}>
          {label}
        </span>
      </div>
      <div className={isResting ? 'motion-safe:transition-transform' : ''} style={{ transform: isResting ? undefined : `translateX(${offset}px)` }}>
        {children}
      </div>
      {/* After the content, so that Tab goes from the button that opens the strip on to the actions. */}
      {actions && (
        <div
          {...ACTIONS_CONTROL}
          inert={!isActionsOpen}
          className={`absolute inset-y-1 right-0 flex justify-end overflow-hidden bg-deep text-mist ${stripTransition}`}
          style={{ width: Math.max(-offset, 0) }}
        >
          {(isActionsOpen || offset < 0) && (
            <div className="h-full shrink-0" style={{ width: COMMIT_DISTANCE_PX }}>
              {actions}
            </div>
          )}
        </div>
      )}
    </div>
  )
}
