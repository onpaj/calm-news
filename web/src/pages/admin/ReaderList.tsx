import { useRef, useState } from 'react'
import { api, ApiError, type AdminInvite, type AdminReader } from '../../api'
import { buttonClass } from './buttonClass'
import { ConfirmRow } from './ConfirmRow'
import { isWorking, shortDate } from './inviteState'
import { NoticeLine } from './NoticeLine'
import { useAction } from './useAction'

const REMOVAL_FAILED = 'Odebrání se nepovedlo.'

function origin({ isAdmin, inviteToken, inviteNote }: AdminReader) {
  if (isAdmin) return 'správce'
  if (inviteToken === null) return 'původ neznámý'
  return inviteNote ? `z pozvánky „${inviteNote}“` : 'z pozvánky'
}

interface ReaderListProps {
  readers: AdminReader[]
  invites: AdminInvite[]
  reload: () => Promise<void>
}

export function ReaderList({ readers, invites, reload }: ReaderListProps) {
  return (
    <ul className="mt-6">
      {readers.map((reader) => {
        const invite = invites.find(({ token }) => token === reader.inviteToken)
        const others = readers.filter(({ adminId, inviteToken }) => adminId !== reader.adminId && inviteToken === reader.inviteToken)
        return (
          <ReaderRow
            key={reader.adminId}
            reader={reader}
            canRevokeInvite={invite !== undefined && isWorking(invite)}
            otherReaders={others.length}
            reload={reload}
          />
        )
      })}
    </ul>
  )
}

interface ReaderRowProps {
  reader: AdminReader
  /** The reader's invitation still lets somebody in. */
  canRevokeInvite: boolean
  /** How many others came through the same invitation. */
  otherReaders: number
  reload: () => Promise<void>
}

function ReaderRow({ reader, canRevokeInvite, otherReaders, reload }: ReaderRowProps) {
  const [isConfirming, setIsConfirming] = useState(false)
  const [shouldRevokeInvite, setShouldRevokeInvite] = useState(true)
  const { isBusy, notice, run } = useAction(reload)
  const removeButton = useRef<HTMLButtonElement>(null)

  const ask = () => {
    setShouldRevokeInvite(true)
    setIsConfirming(true)
  }
  // The confirmation closes only inside an action that runs, so a confirmed one is never dropped unnoticed.
  const remove = () =>
    run(async () => {
      setIsConfirming(false)
      try {
        await api.admin.removeReader(reader.adminId, canRevokeInvite && shouldRevokeInvite)
      } catch (error) {
        if (!(error instanceof ApiError)) throw error
        throw new ApiError(error.status, REMOVAL_FAILED)
      }
    })

  return (
    <li className="border-b border-line py-3">
      <div className="flex flex-wrap items-baseline gap-x-4 gap-y-2">
        <span className="min-w-0 font-semibold wrap-anywhere">{reader.name || 'Beze jména'}</span>
        <span className="min-w-0 text-sm wrap-anywhere text-slate">{origin(reader)}</span>
        <span className="text-sm text-slate">od {shortDate(reader.createdAt)}</span>
        {!reader.isAdmin && (
          <button
            ref={removeButton}
            type="button"
            className={`ml-auto ${buttonClass}`}
            aria-label={`Odebrat čtenáře ${reader.name || 'beze jména'}`}
            disabled={isBusy}
            onClick={ask}
          >
            Odebrat
          </button>
        )}
      </div>
      {isConfirming && !reader.isAdmin && (
        <ConfirmRow
          question="Čtenář přijde o přístup i o své nastavení."
          confirmLabel="Opravdu odebrat"
          isDisabled={isBusy}
          onConfirm={() => void remove()}
          onCancel={() => setIsConfirming(false)}
          openerRef={removeButton}
        >
          {canRevokeInvite && (
            <InviteChoice isRevoking={shouldRevokeInvite} onChange={setShouldRevokeInvite} otherReaders={otherReaders} />
          )}
        </ConfirmRow>
      )}
      <NoticeLine notice={notice} />
    </li>
  )
}

function InviteChoice({ isRevoking, onChange, otherReaders }: { isRevoking: boolean; onChange: (isRevoking: boolean) => void; otherReaders: number }) {
  return (
    <>
      <label className="flex items-center gap-2 py-2">
        <input type="checkbox" checked={isRevoking} onChange={(event) => onChange(event.target.checked)} />
        Zrušit i pozvánku
      </label>
      {otherReaders > 0 && <p>Další čtenáři z téže pozvánky: {otherReaders}. Přístup jim zůstane.</p>}
    </>
  )
}
