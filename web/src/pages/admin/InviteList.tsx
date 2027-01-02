import { useState } from 'react'
import { api, ApiError, type AdminInvite } from '../../api'
import { ConfirmRow } from './ConfirmRow'
import { isWorking, shortDate, stateLabel } from './inviteState'
import { NoticeLine } from './NoticeLine'
import { resendingResult, useAction } from './useAction'

const buttonClass = 'border border-ink px-3 py-2 text-sm hover:bg-haze disabled:opacity-60'
const CONFLICT = 409

async function sendAgain(token: string) {
  try {
    return resendingResult(await api.admin.sendInvite(token))
  } catch (error) {
    if (!(error instanceof ApiError) || error.status !== CONFLICT) throw error
    throw new ApiError(CONFLICT, 'Pozvánku už nejde poslat: je zrušená, vyčerpaná nebo nemá adresu.')
  }
}

export function InviteList({ invites, reload }: { invites: AdminInvite[]; reload: () => Promise<void> }) {
  return (
    <ul className="mt-6">
      {invites.map((invite) => (
        <InviteRow key={invite.token} invite={invite} reload={reload} />
      ))}
    </ul>
  )
}

function InviteRow({ invite, reload }: { invite: AdminInvite; reload: () => Promise<void> }) {
  const [isConfirming, setIsConfirming] = useState(false)
  const [isLinkShown, setIsLinkShown] = useState(false)
  const { isBusy, notice, setNotice, run } = useAction(reload)
  const canUse = isWorking(invite)

  const copy = async () => {
    try {
      await navigator.clipboard.writeText(invite.url)
      setIsLinkShown(false)
      setNotice({ text: 'Zkopírováno.' })
    } catch {
      // No clipboard or no permission: the link is there to be copied by hand.
      setIsLinkShown(true)
      setNotice(null)
    }
  }
  // The confirmation closes only inside an action that runs, so a confirmed one is never dropped unnoticed.
  const revoke = () =>
    run(async () => {
      setIsConfirming(false)
      await api.admin.revokeInvite(invite.token)
    })

  return (
    <li className="border-b border-line py-3">
      <div className="flex flex-wrap items-baseline gap-x-4 gap-y-2">
        <span className="font-semibold break-words">{invite.note || 'Bez poznámky'}</span>
        <span className="text-sm text-slate">{stateLabel(invite)}</span>
        <span className="text-sm break-all text-slate">{invite.email ?? shortDate(invite.createdAt)}</span>
        {canUse && (
          <div className="ml-auto flex flex-wrap gap-2">
            {invite.email !== null && (
              <button type="button" className={buttonClass} disabled={isBusy} onClick={() => void run(() => sendAgain(invite.token))}>
                Poslat znovu
              </button>
            )}
            <button type="button" className={buttonClass} onClick={() => void copy()}>
              Kopírovat
            </button>
            <button type="button" className={buttonClass} disabled={isBusy} onClick={() => setIsConfirming(true)}>
              Zrušit
            </button>
          </div>
        )}
      </div>
      {isConfirming && canUse && (
        <ConfirmRow
          question="Pozvánka přestane platit. Kdo ji už použil, čte dál."
          confirmLabel="Opravdu zrušit"
          isDisabled={isBusy}
          onConfirm={() => void revoke()}
          onCancel={() => setIsConfirming(false)}
        />
      )}
      {isLinkShown && canUse && <p className="mt-2 font-mono text-sm break-all select-all">{invite.url}</p>}
      <NoticeLine notice={notice} />
    </li>
  )
}
