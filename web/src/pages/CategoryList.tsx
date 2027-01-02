import { closestCenter, DndContext, type DragEndEvent, KeyboardSensor, type Modifier, PointerSensor, useSensor, useSensors } from '@dnd-kit/core'
import { SortableContext, sortableKeyboardCoordinates, useSortable, verticalListSortingStrategy } from '@dnd-kit/sortable'
import { CSS } from '@dnd-kit/utilities'
import { useEffect, useId, useState } from 'react'
import type { Thresholds } from '../api'
import { fullOrder, moveTo } from '../categoryOrder'
import { CATEGORIES } from '../labels'
import { announcementsFor, DRAG_INSTRUCTIONS, movedText } from './categoryAnnouncements'

const WEIGHTS = [
  { value: 0, label: 'Skrýt' },
  { value: 0.7, label: 'Méně' },
  { value: 1, label: 'Běžně' },
  { value: 1.3, label: 'Více' },
]
/** A press that moves less than this opens the menu instead of dragging. */
const DRAG_DISTANCE_PX = 5

const nearestWeight = (value: number) =>
  WEIGHTS.reduce((best, { value: option }) => (Math.abs(option - value) < Math.abs(best - value) ? option : best), 1)

const onlyVertically: Modifier = ({ transform }) => ({ ...transform, x: 0 })

interface CategoryListProps {
  thresholds: Thresholds
  onChange: (part: Partial<Thresholds>) => void
}

/** Categories in the reader's order. Hidden ones stay here, so that they can be shown again. */
export function CategoryList({ thresholds, onChange }: CategoryListProps) {
  const [openKey, setOpenKey] = useState<string | null>(null)
  const [menuMove, setMenuMove] = useState('')
  const sensors = useSensors(
    useSensor(PointerSensor, { activationConstraint: { distance: DRAG_DISTANCE_PX } }),
    useSensor(KeyboardSensor, { coordinateGetter: sortableKeyboardCoordinates }),
  )
  const order = fullOrder(thresholds.categoryOrder)

  const startDrag = () => {
    setOpenKey(null)
    setMenuMove('')
  }
  const endDrag = ({ active, over }: DragEndEvent) => {
    if (!over || over.id === active.id) return
    onChange({ categoryOrder: moveTo(order, String(active.id), order.indexOf(String(over.id))) })
  }
  const moveFromMenu = (key: string, index: number) => {
    onChange({ categoryOrder: moveTo(order, key, index) })
    setMenuMove(movedText(key, index, order.length))
  }

  return (
    <DndContext
      sensors={sensors}
      collisionDetection={closestCenter}
      modifiers={[onlyVertically]}
      accessibility={{ announcements: announcementsFor(order), screenReaderInstructions: { draggable: DRAG_INSTRUCTIONS } }}
      onDragStart={startDrag}
      onDragEnd={endDrag}
    >
      <SortableContext items={order} strategy={verticalListSortingStrategy}>
        <ul className="mt-3">
          {order.map((key, index) => (
            <CategoryRow
              key={key}
              id={key}
              index={index}
              count={order.length}
              weight={nearestWeight(thresholds.categories[key] ?? 1)}
              isMenuOpen={openKey === key}
              onWeight={(weight) => onChange({ categories: { ...thresholds.categories, [key]: weight } })}
              onToggleMenu={() => setOpenKey(openKey === key ? null : key)}
              onMove={(to) => moveFromMenu(key, to)}
            />
          ))}
        </ul>
      </SortableContext>
      <p aria-live="polite" className="sr-only">
        {menuMove}
      </p>
    </DndContext>
  )
}

interface CategoryRowProps {
  id: string
  index: number
  count: number
  weight: number
  isMenuOpen: boolean
  onWeight: (weight: number) => void
  onToggleMenu: () => void
  onMove: (index: number) => void
}

function CategoryRow({ id, index, count, weight, isMenuOpen, onWeight, onToggleMenu, onMove }: CategoryRowProps) {
  const label = CATEGORIES[id]
  const menuId = useId()
  const { attributes, listeners, node, setNodeRef, setActivatorNodeRef, transform, transition, isDragging } = useSortable({
    id,
    attributes: { roleDescription: 'přesouvatelná položka' },
  })
  // The menu can send the row off the screen, and an open menu may not fit below the last visible row.
  useEffect(() => {
    if (isMenuOpen) node.current?.scrollIntoView?.({ block: 'nearest' })
  }, [isMenuOpen, index, node])
  return (
    <li
      ref={setNodeRef}
      style={{ transform: CSS.Translate.toString(transform), transition }}
      className={`border-b border-line py-1 ${isDragging ? 'relative z-10 bg-haze shadow-lg' : ''}`}
    >
      <div className="flex items-center gap-2">
        <label className={`flex flex-1 items-center justify-between gap-4 ${weight === 0 ? 'text-slate' : ''}`}>
          {label}
          <select className="bg-mist py-1 text-sm text-ink" value={weight} onChange={(event) => onWeight(Number(event.target.value))}>
            {WEIGHTS.map((option) => (
              <option key={option.value} value={option.value}>
                {option.label}
              </option>
            ))}
          </select>
        </label>
        <button
          {...attributes}
          {...listeners}
          ref={setActivatorNodeRef}
          type="button"
          aria-label={`Přesunout ${label}`}
          aria-expanded={isMenuOpen}
          aria-controls={isMenuOpen ? menuId : undefined}
          // Without touch-none the browser would scroll the page instead of dragging.
          className="size-11 shrink-0 cursor-grab touch-none text-slate select-none hover:bg-haze active:cursor-grabbing"
          onClick={onToggleMenu}
        >
          ⠿
        </button>
      </div>
      {isMenuOpen && <MoveMenu id={menuId} label={`Přesunout ${label}`} index={index} last={count - 1} onMove={onMove} />}
    </li>
  )
}

interface MoveMenuProps {
  id: string
  label: string
  index: number
  last: number
  onMove: (index: number) => void
}

/** Stays open after a move, so that the reader can go on. */
function MoveMenu({ id, label, index, last, onMove }: MoveMenuProps) {
  const moves = [
    { name: 'Výš', to: index - 1, isPossible: index > 0 },
    { name: 'Níž', to: index + 1, isPossible: index < last },
    { name: 'Na začátek', to: 0, isPossible: index > 0 },
    { name: 'Na konec', to: last, isPossible: index < last },
  ]
  return (
    <div id={id} role="group" aria-label={label} className="flex flex-wrap justify-end gap-1 pb-1 text-sm">
      {moves.map(({ name, to, isPossible }) => (
        <button
          key={name}
          type="button"
          // Not disabled, which would drop the keyboard focus once the category reaches the end.
          aria-disabled={!isPossible}
          className="min-h-11 px-3 hover:bg-haze aria-disabled:opacity-30"
          onClick={() => isPossible && onMove(to)}
        >
          {name}
        </button>
      ))}
    </div>
  )
}
