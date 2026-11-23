import { IconLayers, IconX } from './icons'
import { Button } from './kit'

/** FR-030: a new round never switches the view by itself; this toast offers it. */
export function NewRoundNotice({
  round,
  onView,
  onInterdiff,
  onDismiss,
}: {
  round: number
  onView: () => void
  onInterdiff?: () => void
  onDismiss: () => void
}) {
  return (
    <div role="status" className="fixed bottom-5 right-5 z-40 flex max-w-sm items-start gap-3 rounded-xl border border-indigo-200 bg-white p-4 shadow-lg dark:border-indigo-500/40 dark:bg-zinc-900">
      <span className="grid size-8 shrink-0 place-items-center rounded-full bg-indigo-50 text-indigo-600 dark:bg-indigo-500/15 dark:text-indigo-300">
        <IconLayers />
      </span>
      <div className="min-w-0 flex-1">
        <p className="text-sm font-semibold">Round {round} submitted</p>
        <p className="mt-0.5 text-sm text-zinc-500 dark:text-zinc-400">The agent submitted new changes.</p>
        <div className="mt-3 flex gap-2">
          <Button size="sm" variant="primary" onClick={onView}>
            View round {round}
          </Button>
          {onInterdiff && (
            <Button size="sm" onClick={onInterdiff}>
              What changed
            </Button>
          )}
        </div>
      </div>
      <button type="button" aria-label="Dismiss" onClick={onDismiss} className="rounded p-0.5 text-zinc-400 hover:text-zinc-700 dark:hover:text-zinc-200">
        <IconX />
      </button>
    </div>
  )
}
