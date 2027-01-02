import { useEffect, useRef, useState, type DragEvent, type MouseEvent, type PointerEvent } from 'react'

/** Also the width of the strips: a strip is uncovered whole exactly when letting go does something. */
export const COMMIT_DISTANCE_PX = 96
const LOCK_DISTANCE_PX = 10
/** Long enough for the click that follows a release, short enough not to eat the next one. */
const CLICK_AFTER_DRAG_MS = 300

/** Marks what works with the open actions: a press there does not count as a press outside. */
export const ACTIONS_CONTROL = { 'data-actions-control': '' } as const
const isActionsControl = (target: EventTarget) => target instanceof Element && target.closest('[data-actions-control]') !== null

/** Back is the drag to the right that closes the open strip. */
type Direction = 'left' | 'right' | 'back'

interface Drag {
  readonly pointerId: number
  readonly x: number
  readonly y: number
  /** Undecided until the pointer has moved LOCK_DISTANCE_PX, null when the drag is not a swipe. */
  readonly direction?: Direction | null
}

/** How far the content is being dragged, and by which swipe. */
interface Pull {
  readonly direction: Direction
  readonly dx: number
}

interface SwipeOptions {
  onSwipe: () => void
  /** Without it there is nothing to open and a drag to the left does nothing. */
  onOpenActions?: () => void
  isActionsOpen: boolean
  onCloseActions?: () => void
}

function directionOf(dx: number, dy: number, isActionsOpen: boolean, hasActions: boolean): Direction | null {
  if (Math.abs(dx) <= Math.abs(dy)) return null
  if (dx < 0) return hasActions && !isActionsOpen ? 'left' : null
  return isActionsOpen ? 'back' : 'right'
}

function isFarEnough(direction: Direction, dx: number) {
  if (direction === 'left') return -dx >= COMMIT_DISTANCE_PX
  return dx >= (direction === 'right' ? COMMIT_DISTANCE_PX : LOCK_DISTANCE_PX)
}

const withinStrip = (offset: number) => Math.min(Math.max(offset, -COMMIT_DISTANCE_PX), 0)

/** Derived from isActionsOpen on every render, so the content cannot rest anywhere else than beside an open strip. */
function offsetOf(pull: Pull | null, isActionsOpen: boolean) {
  const isCurrent = pull !== null && (pull.direction === 'back') === isActionsOpen
  if (!isCurrent) return isActionsOpen ? -COMMIT_DISTANCE_PX : 0
  if (pull.direction === 'right') return Math.max(pull.dx, 0)
  return withinStrip(pull.direction === 'back' ? -COMMIT_DISTANCE_PX + pull.dx : pull.dx)
}

/** Swallows the click the browser sends after a drag. */
function useClickSwallowing() {
  const isSwallowing = useRef(false)
  const expiry = useRef<ReturnType<typeof setTimeout>>(undefined)
  useEffect(() => () => clearTimeout(expiry.current), [])

  const swallow = () => {
    isSwallowing.current = true
  }
  const allow = () => {
    clearTimeout(expiry.current)
    isSwallowing.current = false
  }
  // Often no click follows a touch drag, so nothing else would end the swallowing.
  const allowSoon = () => {
    if (isSwallowing.current) expiry.current = setTimeout(allow, CLICK_AFTER_DRAG_MS)
  }
  const onClickCapture = (event: MouseEvent) => {
    if (!isSwallowing.current) return
    event.preventDefault()
    event.stopPropagation()
  }

  return { swallow, allow, allowSoon, onClickCapture }
}

/**
 * Calls onPress for every pointer down except on the actions of this item and on the button that toggles them,
 * and except for a mouse on this item, where the click that follows closes the strip.
 */
function usePressOutside(isListening: boolean, onPress: (() => void) | undefined) {
  const container = useRef<HTMLDivElement>(null)

  useEffect(() => {
    if (!isListening) return
    const press = ({ target, pointerType }: globalThis.PointerEvent) => {
      const isInside = target instanceof Node && container.current?.contains(target)
      const isHandledByItem = isInside && (pointerType === 'mouse' || isActionsControl(target))
      if (!isHandledByItem) onPress?.()
    }
    // Bubbling to the document, so the item itself still sees its strip open when the press lands on it.
    document.addEventListener('pointerdown', press)
    return () => document.removeEventListener('pointerdown', press)
  }, [isListening, onPress])

  return container
}

/** Null for a mouse, which does not swipe. */
function pressOf({ pointerId, pointerType, clientX, clientY }: PointerEvent): Drag | null {
  const isDraggable = pointerType === 'touch' || pointerType === 'pen'
  return isDraggable ? { pointerId, x: clientX, y: clientY } : null
}

/** This press of a finger or a pen only closes the strip, whatever it does next. */
function pressOnOpenItem(event: PointerEvent, swallowClick: () => void): Drag {
  swallowClick()
  return { pointerId: event.pointerId, x: event.clientX, y: event.clientY, direction: null }
}

/** The pointer has moved far enough to tell a swipe from a tap or scrolling. */
function lock(event: PointerEvent, drag: Drag, direction: Direction | null, swallowClick: () => void): Drag {
  swallowClick()
  // Not on pointer down, which would take the click of a plain tap away from the link and the button.
  if (direction) event.currentTarget.setPointerCapture?.(event.pointerId)
  return { ...drag, direction }
}

export function useSwipe({ onSwipe, onOpenActions, isActionsOpen, onCloseActions }: SwipeOptions) {
  const [pull, setPull] = useState<Pull | null>(null)
  const drag = useRef<Drag | null>(null)
  const clicks = useClickSwallowing()
  const container = usePressOutside(isActionsOpen, onCloseActions)

  const start = (event: PointerEvent) => {
    // A second finger is ignored. A primary pointer replaces a drag whose end never arrived.
    if (drag.current && !event.isPrimary) return
    clicks.allow()
    setPull(null)
    const isClosing = isActionsOpen && event.pointerType !== 'mouse' && !isActionsControl(event.target)
    drag.current = isClosing ? pressOnOpenItem(event, clicks.swallow) : pressOf(event)
  }

  const move = (event: PointerEvent) => {
    const current = drag.current
    if (current?.pointerId !== event.pointerId) return
    const dx = event.clientX - current.x
    const dy = event.clientY - current.y
    if (current.direction === undefined) {
      if (Math.hypot(dx, dy) < LOCK_DISTANCE_PX) return
      drag.current = lock(event, current, directionOf(dx, dy, isActionsOpen, onOpenActions !== undefined), clicks.swallow)
    }
    const direction = drag.current?.direction
    if (direction) setPull({ direction, dx })
  }

  const end = (event: PointerEvent, isReleased: boolean) => {
    const current = drag.current
    if (current?.pointerId !== event.pointerId) return
    drag.current = null
    setPull(null)
    clicks.allowSoon()
    if (!isReleased || !current.direction || !isFarEnough(current.direction, event.clientX - current.x)) return
    const commit = { right: onSwipe, left: onOpenActions, back: onCloseActions }[current.direction]
    commit?.()
  }

  // Of a mouse: the click of a finger or a pen is swallowed, and one from the keyboard has no detail.
  // Not on pointer down, which would move the content away before the mouse is released.
  const closeAfterClick = (event: MouseEvent) => {
    if (isActionsOpen && event.detail > 0 && !isActionsControl(event.target)) onCloseActions?.()
  }

  const handlers = {
    onPointerDown: start,
    onPointerMove: move,
    onPointerUp: (event: PointerEvent) => end(event, true),
    onPointerCancel: (event: PointerEvent) => end(event, false),
    onClickCapture: clicks.onClickCapture,
    onClick: closeAfterClick,
    // The browser would otherwise drag the link itself away with a pen or a finger.
    onDragStart: (event: DragEvent) => drag.current && event.preventDefault(),
  }

  return { container, offset: offsetOf(pull, isActionsOpen), handlers }
}
