import { useRef, useState } from 'react'
import type { AdminInvite } from '../../api'
import { asApiError } from '../../useLoad'

export interface Notice {
  text: string
  isError?: boolean
}

const SENT = 'Pozvánka odeslána.'

/** What to tell the owner about a new invitation. */
export function creationResult({ isSent }: AdminInvite) {
  if (isSent === undefined) return 'Pozvánka je vytvořená. Zkopíruj odkaz a pošli ho.'
  return isSent ? SENT : 'Pozvánka je vytvořená, ale e-mail se nepodařilo odeslat. Zkopíruj odkaz a pošli ho jinak.'
}

/** What to tell the owner after sending an existing invitation again. */
export const resendingResult = ({ isSent }: AdminInvite) =>
  isSent === false ? 'E-mail se nepodařilo odeslat. Zkopíruj odkaz a pošli ho jinak.' : SENT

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
