import type { Round } from '../api/types'
import type { View } from '../lib/route'
import { verdictLabel } from './badges'
import { focusRing } from './kit'

const select =
  `h-8 rounded-md border-0 bg-white py-0 pl-2.5 pr-8 text-sm shadow-sm ring-1 ring-inset ring-zinc-300 dark:bg-zinc-900 dark:ring-zinc-700 ${focusRing}`

/** FR-026–FR-027: diff of any round from its base, or interdiff between two rounds. */
export function RoundSwitcher({
  rounds,
  view,
  shownRound,
  onChange,
}: {
  rounds: Round[]
  view: View
  /** Round actually on screen ("latest" is pinned to the round that was latest on open). */
  shownRound: number
  onChange: (view: View) => void
}) {
  const last = rounds[rounds.length - 1]
  const canInterdiff = rounds.length >= 2
  const roundN = shownRound

  const tab = (active: boolean) =>
    `h-8 rounded-md px-3 text-sm font-medium transition ${focusRing} ${
      active
        ? 'bg-white text-zinc-900 shadow-sm ring-1 ring-zinc-200 dark:bg-zinc-800 dark:text-zinc-100 dark:ring-zinc-700'
        : 'text-zinc-500 hover:text-zinc-800 dark:text-zinc-400 dark:hover:text-zinc-200'
    }`

  return (
    <div className="flex flex-wrap items-center gap-2">
      <div role="tablist" aria-label="Diff mode" className="flex rounded-lg bg-zinc-100 p-0.5 dark:bg-zinc-900">
        <button role="tab" aria-selected={view.mode === 'round'} className={tab(view.mode === 'round')} onClick={() => onChange({ mode: 'round', n: roundN })}>
          Round diff
        </button>
        <button
          role="tab"
          aria-selected={view.mode === 'interdiff'}
          disabled={!canInterdiff}
          title={canInterdiff ? 'Changes between two rounds' : 'Needs at least two rounds'}
          className={`${tab(view.mode === 'interdiff')} disabled:cursor-not-allowed disabled:opacity-40`}
          onClick={() => onChange({ mode: 'interdiff', from: Math.max(1, last.number - 1), to: last.number })}
        >
          Interdiff
        </button>
      </div>

      {view.mode === 'round' ? (
        <label className="flex items-center gap-2 text-sm text-zinc-500 dark:text-zinc-400">
          <span className="sr-only">Round</span>
          <select className={select} value={roundN} onChange={(e) => onChange({ mode: 'round', n: Number(e.target.value) })}>
            {[...rounds].reverse().map((r) => (
              <option key={r.number} value={r.number}>
                {roundLabel(r, last)}
              </option>
            ))}
          </select>
        </label>
      ) : (
        <div className="flex items-center gap-1.5 text-sm text-zinc-500 dark:text-zinc-400">
          <label>
            <span className="sr-only">From round</span>
            <select
              className={select}
              value={view.from}
              onChange={(e) => {
                const from = Number(e.target.value)
                onChange({ mode: 'interdiff', from: Math.min(from, view.to - 1), to: from >= view.to ? from + 1 : view.to })
              }}
            >
              {rounds.slice(0, -1).map((r) => (
                <option key={r.number} value={r.number}>
                  Round {r.number}
                </option>
              ))}
            </select>
          </label>
          <span aria-hidden>→</span>
          <label>
            <span className="sr-only">To round</span>
            <select
              className={select}
              value={view.to}
              onChange={(e) => {
                const to = Number(e.target.value)
                onChange({ mode: 'interdiff', from: view.from >= to ? to - 1 : view.from, to })
              }}
            >
              {rounds.slice(1).map((r) => (
                <option key={r.number} value={r.number}>
                  Round {r.number}
                </option>
              ))}
            </select>
          </label>
        </div>
      )}
    </div>
  )
}

function roundLabel(r: Round, last: Round): string {
  const summary = r.summary.length > 48 ? r.summary.slice(0, 47) + '…' : r.summary
  return `Round ${r.number}${r.number === last.number ? ' (latest)' : ''} · ${verdictLabel[r.verdict]}${summary ? ' · ' + summary : ''}`
}
