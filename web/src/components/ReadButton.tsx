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
      <svg
        width="20"
        height="20"
        viewBox="0 0 24 24"
        aria-hidden="true"
        fill="none"
        stroke="currentColor"
        strokeWidth="2"
        strokeLinecap="round"
        strokeLinejoin="round"
        className="hidden pointer-fine:block"
      >
        {isRead ? <path d="M9 14 4 9l5-5M4 9h10a6 6 0 0 1 0 12h-3" /> : <path d="m4 12.5 5.5 5.5L20 6.5" />}
      </svg>
      <span className="pointer-fine:sr-only">{label}</span>
    </button>
  )
}
