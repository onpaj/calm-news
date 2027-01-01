import { useEffect, useId, useRef, useState } from 'react'
import { dialogOpened, requestInstall, useInstall, type InstallState } from '../install'

const INSTRUCTION = 'V prohlížeči klepni na Sdílet a vyber Přidat na plochu.'

const mainButtonClass = 'bg-ink px-6 py-3 text-mist hover:bg-deep'

export function InstallDialog() {
  const { state, offer } = useInstall()
  const [isOpen, setIsOpen] = useState(false)
  useEffect(() => {
    if (offer !== 'dialog' || state === 'unavailable') return
    setIsOpen(true)
    // Remembered as soon as it opens, so leaving the page cannot bring it back.
    dialogOpened()
  }, [offer, state])

  if (!isOpen || state === 'unavailable') return null
  return <Dialog state={state} onClose={() => setIsOpen(false)} />
}

function Dialog({ state, onClose }: { state: Exclude<InstallState, 'unavailable'>; onClose: () => void }) {
  const ref = useRef<HTMLDialogElement>(null)
  const titleId = useId()
  useEffect(() => {
    // No cleanup that closes: StrictMode would run it and the close event would dismiss the dialog.
    if (!ref.current?.open) ref.current?.showModal()
  }, [])

  const install = () => {
    // Called straight from the click, the browser demands a user gesture.
    void requestInstall()
    // Declining the system dialog counts as dismissing ours.
    onClose()
  }

  return (
    <dialog
      ref={ref}
      aria-labelledby={titleId}
      onClose={onClose}
      className="m-auto w-[calc(100%-2.5rem)] max-w-sm bg-mist p-6 text-ink backdrop:bg-black/40"
    >
      <h2 id={titleId} className="font-serif text-2xl leading-snug">
        Měj přehled po ruce
      </h2>
      <p className="mt-3 leading-relaxed">Přidej si ho na plochu. Otevře se jako aplikace.</p>
      {state === 'instructions' && <p className="mt-3 leading-relaxed">{INSTRUCTION}</p>}
      <div className="mt-6 flex flex-wrap items-center gap-4">
        {state === 'prompt' ? (
          <>
            <button type="button" className={mainButtonClass} onClick={install}>
              Přidat na plochu
            </button>
            <button type="button" className="py-3 text-slate underline-offset-4 hover:underline" onClick={onClose}>
              Teď ne
            </button>
          </>
        ) : (
          <button type="button" className={mainButtonClass} onClick={onClose}>
            Rozumím
          </button>
        )}
      </div>
    </dialog>
  )
}
