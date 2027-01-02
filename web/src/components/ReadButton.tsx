import { Pictogram } from './Pictogram'

interface ReadButtonProps {
  label: string
  isRead: boolean
  /** Id of the heading that says which event the button belongs to. */
  describedBy: string
  onClick: () => void
}

/** With a mouse an icon under the moon; on touch screens words, which are easier to hit and explain the swipe. */
export function ReadButton({ label, isRead, describedBy, onClick }: ReadButtonProps) {
  return (
    // Above the stretched link, otherwise a click would open the detail.
    <button
      type="button"
      title={label}
      aria-describedby={describedBy}
      onClick={onClick}
      className="relative z-10 cursor-pointer py-1 text-ink underline decoration-line underline-offset-4 hover:decoration-ink pointer-fine:absolute pointer-fine:top-14 pointer-fine:-left-1 pointer-fine:p-1 pointer-fine:text-slate pointer-fine:hover:text-deep"
    >
      <span className="hidden pointer-fine:block">
        <Pictogram name={isRead ? 'markUnread' : 'markRead'} size={20} strokeWidth={2} />
      </span>
      <span className="pointer-fine:sr-only">{label}</span>
    </button>
  )
}
