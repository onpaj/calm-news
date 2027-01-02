import { useRef, useState } from 'react'
import type { AdminInvite } from '../../api'
import { asApiError } from '../../useLoad'

export interface Notice {
  text: string
  isError?: boolean
}

/** What to tell the owner about an invitation that was just created or sent. */
export function sendingResult({ isSent }: AdminInvite) {
  if (isSent === undefined) return 'Pozvánka je vytvořená. Zkopíruj odkaz a pošli ho.'
  return isSent ? 'Pozvánka odeslána.' : 'Pozvánka je vytvořená, ale e-mail se nepodařilo odeslat. Zkopíruj odkaz a pošli ho jinak.'
}

/**
 * Runs one action at a time, so that a double click sends one request. The lists are loaded again after it,
 * also after a failure, which can mean that what they show is out of date.
 */
export function useAction(reload: () => Promise<void>) {
  const isRunning = useRef(false)
  const [isBusy, setIsBusy] = useState(false)
  const [notice, setNotice] = useState<Notice | null>(null)
  const run = async (action: () => Promise<string | void>) => {
    if (isRunning.current) return
    isRunning.current = true
    setIsBusy(true)
    setNotice(null)
    try {
      const text = await action()
      if (text) setNotice({ text })
    } catch (error) {
      setNotice({ text: asApiError(error).message, isError: true })
    }
    await reload()
    isRunning.current = false
    setIsBusy(false)
  }
  return { isBusy, notice, setNotice, run }
}
