import type { Notice } from './useAction'

export function NoticeLine({ notice }: { notice: Notice | null }) {
  return (
    <>
      {/* Always there, so that screen readers announce what appears in it. */}
      <p role="status" className="text-sm text-slate">
        {notice && !notice.isError && notice.text}
      </p>
      {notice?.isError && (
        <p role="alert" className="text-sm text-rust">
          {notice.text}
        </p>
      )}
    </>
  )
}
