import { useEffect, useId, useRef, useState, type RefObject } from 'react'
import { dialogOpened, hideLine, requestInstall, useInstall, type InstallState } from '../install'

const INSTRUCTION = 'V prohlížeči klepni na Sdílet a vyber Přidat na plochu.'

const mainButtonClass = 'bg-ink px-6 py-3 text-mist hover:bg-deep'
const quietButtonClass = 'py-3 text-slate underline-offset-4 hover:underline'

interface FocusProps {
  /** Takes the focus when the pressed button disappears, which would otherwise drop it to the top of the page. */
  nextFocus: RefObject<HTMLElement | null>
}

const moveFocus = ({ current }: RefObject<HTMLElement | null>) => current?.focus({ preventScroll: true })

/** The offer left at the end of the overview once the dialog has been seen. */
export function InstallLine({ nextFocus }: FocusProps) {
  const { state, offer } = useInstall()
  if (offer !== 'line' || state === 'unavailable') return null

  const hide = () => {
    moveFocus(nextFocus)
    hideLine()
  }

  return (
    <div
      className="mt-10 flex flex-wrap items-center justify-center gap-x-4 text-center"
      style={{ viewTransitionName: 'install' }}
    >
      <p className="mb-3 w-full">Přehled můžeš mít na ploše jako aplikaci.</p>
      <InstallButton state={state} nextFocus={nextFocus} />
      <button type="button" className={quietButtonClass} onClick={hide}>
        Teď ne
      </button>
    </div>
  )
}

/** Stays in settings whatever was dismissed before. */
export function InstallSetting({ nextFocus }: FocusProps) {
  const { state } = useInstall()
  if (state === 'unavailable') return null
  return (
    <div className="my-4 flex flex-wrap items-center">
      <InstallButton state={state} nextFocus={nextFocus} />
    </div>
  )
}

function InstallButton({ state, nextFocus }: FocusProps & { state: Exclude<InstallState, 'unavailable'> }) {
  const [isExplained, setIsExplained] = useState(false)

  const press = () => {
    if (state === 'instructions') {
      setIsExplained(true)
      return
    }
    moveFocus(nextFocus)
    // Called straight from the click, the browser demands a user gesture.
    void requestInstall()
  }

  return (
    <>
      <button type="button" className="border border-ink px-5 py-2 hover:bg-haze" onClick={press}>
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
    // Withdrawn while open: a later install event must not bring the dialog back.
    if (state === 'unavailable') setIsOpen(false)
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
  const headingRef = useRef<HTMLHeadingElement>(null)
  const titleId = useId()
  const textId = useId()
  const instructionId = useId()
  useEffect(() => {
    // No cleanup that closes: StrictMode would run it and the close event would dismiss the dialog.
    if (ref.current?.open) return
    ref.current?.showModal()
    // Off the buttons: the dialog can open while the reader types, and Enter must not press one.
    headingRef.current?.focus()
  }, [])

  // Closed rather than just removed, which gives the focus back; onClose then updates the state.
  const close = () => ref.current?.close()

  const install = () => {
    // Called straight from the click, the browser demands a user gesture.
    void requestInstall()
    // Declining the system dialog counts as dismissing ours.
    close()
  }

  return (
    <dialog
      ref={ref}
      aria-labelledby={titleId}
      aria-describedby={state === 'instructions' ? `${textId} ${instructionId}` : textId}
      onClose={onClose}
      className="m-auto w-[calc(100%-2.5rem)] max-w-sm bg-mist p-6 text-ink backdrop:bg-black/40"
    >
      {/* Important, because the global focus ring would otherwise win. */}
      <h2 ref={headingRef} id={titleId} tabIndex={-1} className="font-serif text-2xl leading-snug outline-none!">
        Měj přehled po ruce
      </h2>
      <p id={textId} className="mt-3 leading-relaxed">
        Přidej si ho na plochu. Otevře se jako aplikace.
      </p>
      {state === 'instructions' && (
        <p id={instructionId} className="mt-3 leading-relaxed">
          {INSTRUCTION}
        </p>
      )}
      <div className="mt-6 flex flex-wrap items-center gap-4">
        {state === 'prompt' ? (
          <>
            <button type="button" className={mainButtonClass} onClick={install}>
              Přidat na plochu
            </button>
            <button type="button" className={quietButtonClass} onClick={close}>
              Teď ne
            </button>
          </>
        ) : (
          <button type="button" className={mainButtonClass} onClick={close}>
            Rozumím
          </button>
        )}
      </div>
    </dialog>
  )
}
