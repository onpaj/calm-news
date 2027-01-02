import { applyUpdate, useHasUpdate } from '../update'

export function UpdateBar() {
  const hasUpdate = useHasUpdate()
  return (
    <div className={hasUpdate ? 'flex items-center justify-between gap-4 border-b border-line py-3 text-sm' : undefined}>
      {/* Always present, because screen readers announce only what changes inside an existing region. */}
      <p role="status">{hasUpdate && 'Je tu nová verze.'}</p>
      {hasUpdate && (
        <button type="button" className="border border-ink px-4 py-2 hover:bg-haze" onClick={applyUpdate}>
          Obnovit
        </button>
      )}
    </div>
  )
}
