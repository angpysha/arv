import { useState } from 'react'
import type { Round, Thread, Verdict } from '../api/types'
import { openBlockingCount } from '../lib/threads'
import { useDraft } from '../state/drafts'
import { verdictLabel } from './badges'
import { IconAlert, IconCheck, IconOctagon } from './icons'
import { Button, InlineError, focusRing } from './kit'

type Decision = Exclude<Verdict, 'pending'>

/**
 * FR-023–FR-025: verdict for the latest round with an optional note. Replacing a verdict is
 * allowed; approving with open blocking threads asks for confirmation first.
 */
export function VerdictPanel({
  reviewId,
  round,
  threads,
  onVerdict,
}: {
  reviewId: string
  round: Round
  threads: Thread[]
  onVerdict: (verdict: Decision, note: string | null) => Promise<void>
}) {
  const [note, setNote, clearNote] = useDraft(`verdict:${reviewId}`)
  const [busy, setBusy] = useState<Decision | null>(null)
  const [error, setError] = useState<string | null>(null)
  const [confirming, setConfirming] = useState(false)
  const blocking = openBlockingCount(threads)

  const submit = async (verdict: Decision) => {
    if (verdict === 'approved' && blocking > 0 && !confirming) {
      setConfirming(true)
      return
    }
    setConfirming(false)
    setBusy(verdict)
    setError(null)
    try {
      await onVerdict(verdict, note.trim() === '' ? null : note)
      clearNote()
    } catch (e) {
      setError(e instanceof Error ? e.message : String(e))
    } finally {
      setBusy(null)
    }
  }

  return (
    <div className="rounded-lg border border-zinc-200 bg-zinc-50/60 p-3 dark:border-zinc-800 dark:bg-zinc-950/40">
      <div className="mb-2 flex items-center justify-between text-xs">
        <span className="font-semibold uppercase tracking-wide text-zinc-500 dark:text-zinc-400">Verdict · round {round.number}</span>
        {round.verdict !== 'pending' && <span className="text-zinc-500 dark:text-zinc-400">now: {verdictLabel[round.verdict]}</span>}
      </div>
      <label className="sr-only" htmlFor={`verdict-note-${reviewId}`}>
        Note for the agent (optional)
      </label>
      <textarea
        id={`verdict-note-${reviewId}`}
        value={note}
        onChange={(e) => setNote(e.target.value)}
        rows={2}
        placeholder="Note for the agent (optional)"
        className={`block w-full resize-y rounded-md border-0 bg-white px-2.5 py-1.5 text-sm shadow-sm ring-1 ring-inset ring-zinc-300 placeholder:text-zinc-400 dark:bg-zinc-900 dark:ring-zinc-700 ${focusRing}`}
      />

      {confirming && (
        <div role="alertdialog" aria-label="Approve with blocking threads" className="mt-2 rounded-md bg-rose-50 p-2.5 text-sm text-rose-800 ring-1 ring-inset ring-rose-600/20 dark:bg-rose-500/10 dark:text-rose-200 dark:ring-rose-400/30">
          <p className="flex items-start gap-1.5">
            <IconAlert className="mt-0.5 shrink-0" />
            <span>
              {blocking} blocking {blocking === 1 ? 'thread is' : 'threads are'} still open. Approve anyway?
            </span>
          </p>
          <div className="mt-2 flex justify-end gap-2">
            <Button size="sm" variant="ghost" onClick={() => setConfirming(false)}>
              Cancel
            </Button>
            <Button size="sm" variant="success" onClick={() => void submit('approved')}>
              Approve anyway
            </Button>
          </div>
        </div>
      )}

      {error && <div className="mt-2"><InlineError message={error} /></div>}

      <div className="mt-2 grid grid-cols-2 gap-2 [&>button]:whitespace-nowrap">
        <Button
          variant="warning"
          disabled={busy !== null}
          onClick={() => void submit('changes_requested')}
          aria-pressed={round.verdict === 'changes_requested'}
        >
          <IconOctagon /> {busy === 'changes_requested' ? 'Sending…' : 'Request changes'}
        </Button>
        <Button variant="success" disabled={busy !== null} onClick={() => void submit('approved')} aria-pressed={round.verdict === 'approved'}>
          <IconCheck /> {busy === 'approved' ? 'Sending…' : 'Approve'}
        </Button>
      </div>
      {blocking > 0 && !confirming && (
        <p className="mt-2 text-xs text-zinc-500 dark:text-zinc-400">
          {blocking} open blocking {blocking === 1 ? 'thread' : 'threads'}.
        </p>
      )}
    </div>
  )
}
