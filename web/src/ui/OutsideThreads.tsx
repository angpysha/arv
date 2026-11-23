import { useState } from 'react'
import type { Thread } from '../api/types'
import type { View } from '../lib/route'
import { Link } from '../state/router'
import { IconChevron } from './icons'
import { focusRing } from './kit'
import { ThreadCard, type ThreadActions } from './ThreadCard'

/**
 * FR-020: threads that have no place in the shown diff (earlier rounds, lines outside the hunks,
 * old side in interdiff). They never disappear: each links to its own round's diff.
 */
export function OutsideThreads({
  id,
  threads,
  view,
  shownRound,
  readOnly,
  actions,
}: {
  id: string
  threads: Thread[]
  view: View
  shownRound: number
  readOnly: boolean
  actions: ThreadActions
}) {
  const [open, setOpen] = useState(true)
  return (
    <section className="rounded-xl border border-zinc-200 bg-white shadow-sm dark:border-zinc-800 dark:bg-zinc-900">
      <button
        type="button"
        aria-expanded={open}
        onClick={() => setOpen(!open)}
        className={`flex w-full items-center gap-2 rounded-xl px-4 py-3 text-left text-sm ${focusRing}`}
      >
        <IconChevron className={`text-zinc-400 transition-transform ${open ? 'rotate-90' : ''}`} />
        <span className="font-semibold">Threads outside this diff</span>
        <span className="rounded-full bg-zinc-100 px-1.5 text-xs tabular-nums text-zinc-600 dark:bg-zinc-800 dark:text-zinc-300">{threads.length}</span>
        <span className="ml-2 hidden text-xs text-zinc-500 sm:inline dark:text-zinc-400">
          {view.mode === 'interdiff' ? 'Old-side threads and lines not shown in this interdiff.' : 'Their lines are not part of this round’s diff.'}
        </span>
      </button>
      {open && (
        <ul className="space-y-3 border-t border-zinc-100 p-4 dark:border-zinc-800">
          {threads.map((t) => (
            <li key={t.id}>
              <div className="mb-1.5 flex flex-wrap items-center gap-2 font-mono text-xs text-zinc-500 dark:text-zinc-400">
                <span className="break-all text-zinc-700 dark:text-zinc-300">{t.file}</span>
                <span>
                  {t.side === 'old' ? 'old' : 'new'} {t.line_start === t.line_end ? `L${t.line_start}` : `L${t.line_start}–${t.line_end}`}
                </span>
                {!(view.mode === 'round' && t.round === shownRound) && (
                  <Link
                    to={{ kind: 'review', id, view: { mode: 'round', n: t.round } }}
                    className={`rounded font-sans text-indigo-600 hover:underline dark:text-indigo-400 ${focusRing}`}
                  >
                    Show in round {t.round}
                  </Link>
                )}
              </div>
              <ThreadCard thread={t} shownRound={shownRound} readOnly={readOnly} actions={actions} />
            </li>
          ))}
        </ul>
      )}
    </section>
  )
}
