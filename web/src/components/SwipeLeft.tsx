import { useEffect, useRef, useState, type PointerEvent, type ReactNode } from 'react'

const COMMIT_DISTANCE_PX = 96
const LOCK_DISTANCE_PX = 10
/** Long enough for the click that follows a release, short enough not to eat the next one. */
const CLICK_AFTER_DRAG_MS = 300

interface Drag {
  readonly pointerId: number
  readonly x: number
  readonly y: number
  /** Undecided until the pointer has moved LOCK_DISTANCE_PX. */
  readonly isSwipe?: boolean
}

export function SwipeLeft({ label, onSwipe, children }: { label: string; onSwipe: () => void; children: ReactNode }) {
  const [offset, setOffset] = useState(0)
  const drag = useRef<Drag | null>(null)
  const isClickSwallowed = useRef(false)
  const expiry = useRef<ReturnType<typeof setTimeout>>(undefined)
  useEffect(() => () => clearTimeout(expiry.current), [])

  const allowClicks = () => {
    clearTimeout(expiry.current)
    isClickSwallowed.current = false
  }

  const start = (event: PointerEvent) => {
    // A second finger is ignored. A primary pointer replaces a drag whose end never arrived.
    if (drag.current && !event.isPrimary) return
    allowClicks()
    setOffset(0)
    const isDraggable = event.pointerType === 'touch' || event.pointerType === 'pen'
    drag.current = isDraggable ? { pointerId: event.pointerId, x: event.clientX, y: event.clientY } : null
  }

  const move = (event: PointerEvent) => {
    const current = drag.current
    if (current?.pointerId !== event.pointerId) return
    const dx = event.clientX - current.x
    const dy = event.clientY - current.y
    if (current.isSwipe === undefined) {
      if (Math.hypot(dx, dy) < LOCK_DISTANCE_PX) return
      drag.current = { ...current, isSwipe: -dx > Math.abs(dy) }
      isClickSwallowed.current = true
      // Not on pointer down, which would take the click of a plain tap away from the link and the button.
      if (drag.current.isSwipe) event.currentTarget.setPointerCapture?.(event.pointerId)
    }
    if (drag.current?.isSwipe) setOffset(Math.min(dx, 0))
  }

  const end = (event: PointerEvent, isReleased: boolean) => {
    const current = drag.current
    if (current?.pointerId !== event.pointerId) return
    drag.current = null
    setOffset(0)
    // Often no click follows a touch drag, so nothing else would end the swallowing.
    if (isClickSwallowed.current) expiry.current = setTimeout(allowClicks, CLICK_AFTER_DRAG_MS)
    if (isReleased && current.isSwipe && current.x - event.clientX >= COMMIT_DISTANCE_PX) onSwipe()
  }

  // Only the way back is animated; during the swipe the content stays under the finger.
  const isResting = offset === 0

  return (
    // Pinch zoom stays available: pan-y alone would switch it off over the whole list.
    <div
      className="relative touch-pan-y touch-pinch-zoom"
      onPointerDown={start}
      onPointerMove={move}
      onPointerUp={(event) => end(event, true)}
      onPointerCancel={(event) => end(event, false)}
      onClickCapture={(event) => {
        if (!isClickSwallowed.current) return
        event.preventDefault()
        event.stopPropagation()
      }}
      // The browser would otherwise drag the link itself away with a pen or a finger.
      onDragStart={(event) => drag.current && event.preventDefault()}
    >
      {/* As wide as what the content has uncovered, so it never shows through the see-through article. */}
      <div
        aria-hidden="true"
        className={`absolute inset-y-0 right-0 flex items-center justify-end overflow-hidden bg-deep text-mist ${isResting ? 'motion-safe:transition-[width]' : ''}`}
        style={{ width: -offset }}
      >
        <span className="shrink-0 px-1 text-center text-sm font-semibold" style={{ width: COMMIT_DISTANCE_PX }}>
          {label}
        </span>
      </div>
      <div className={isResting ? 'motion-safe:transition-transform' : ''} style={{ transform: isResting ? undefined : `translateX(${offset}px)` }}>
        {children}
      </div>
    </div>
  )
}
