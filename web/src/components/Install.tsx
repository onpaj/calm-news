import { useEffect, useId, useRef, useState } from 'react'
import { dialogOpened, hideLine, requestInstall, useInstall, type InstallState } from '../install'

const INSTRUCTION = 'V prohlížeči klepni na Sdílet a vyber Přidat na plochu.'

const mainButtonClass = 'bg-ink px-6 py-3 text-mist hover:bg-deep'
const quietButtonClass = 'py-3 text-slate underline-offset-4 hover:underline'

/** The offer left at the end of the overview once the dialog has been seen. */
export function InstallLine() {
  const { state, offer } = useInstall()
  if (offer !== 'line' || state === 'unavailable') return null
  return (
    <div className="mt-10 flex flex-wrap items-center justify-center gap-x-4 text-center">
      <p className="mb-3 w-full">Přehled můžeš mít na ploše jako aplikaci.</p>
      <InstallButton state={state} />
      <button type="button" className={quietButtonClass} onClick={hideLine}>
        Teď ne
      </button>
    </div>
  )
}

/** Stays in settings whatever was dismissed before. */
export function InstallSetting() {
  const { state } = useInstall()
  if (state === 'unavailable') return null
  return (
    <div className="my-4 flex flex-wrap items-center">
      <InstallButton state={state} />
    </div>
  )
}

function InstallButton({ state }: { state: Exclude<InstallState, 'unavailable'> }) {
  const [isExplained, setIsExplained] = useState(false)
  return (
    <>
      <button
        type="button"
        className="border border-ink px-5 py-2 hover:bg-haze"
        // Called straight from the click, the browser demands a user gesture.
        onClick={() => (state === 'prompt' ? void requestInstall() : setIsExplained(true))}
      >
        Přidat na plochu
      </button>
      {/* Present before it is filled, so that screen readers announce the text. Last, on a row of its own. */}
      {state === 'instructions' && (
        <p role="status" className="order-last w-full leading-relaxed text-balance not-empty:mt-3">
          {isExplained && INSTRUCTION}
        </p>
      )}
    </>
  )
}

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
            <button type="button" className={quietButtonClass} onClick={onClose}>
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
