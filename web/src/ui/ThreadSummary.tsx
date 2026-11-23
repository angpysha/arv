import type { Thread } from '../api/types'
import { threadCounts, type ThreadFilter } from '../lib/threads'
import { threadTypeMeta, threadTypes } from './badges'
import { IconStar } from './icons'
import { focusRing } from './kit'

/** FR-021: open threads by type, lessons, and the thread filter. */
export function ThreadSummary({ threads, filter, onFilter }: { threads: Thread[]; filter: ThreadFilter; onFilter: (f: ThreadFilter) => void }) {
  const c = threadCounts(threads)
  const options: { value: ThreadFilter; label: string; count: number }[] = [
    { value: 'open', label: 'Open', count: c.openTotal },
    { value: 'resolved', label: 'Resolved', count: c.resolved },
    { value: 'lessons', label: 'Lessons', count: c.lessons },
    { value: 'all', label: 'All', count: c.total },
  ]
  return (
    <div className="flex flex-wrap items-center gap-3">
      <div className="flex items-center gap-2 text-xs" aria-label="Open threads by type">
        {threadTypes.map((t) =>
          c.open[t] > 0 ? (
            <span key={t} className={`inline-flex items-center gap-1 rounded-full px-2 py-0.5 font-medium ring-1 ring-inset ${threadTypeMeta[t].className}`} title={`${c.open[t]} open ${threadTypeMeta[t].label.toLowerCase()}`}>
              {threadTypeMeta[t].icon(12)}
              {c.open[t]}
            </span>
          ) : null,
        )}
        {c.lessons > 0 && (
          <span className="inline-flex items-center gap-1 text-amber-700 dark:text-amber-300" title={`${c.lessons} lessons`}>
            <IconStar size={12} />
            {c.lessons}
          </span>
        )}
      </div>
      <div role="radiogroup" aria-label="Show threads" className="flex rounded-lg bg-zinc-100 p-0.5 text-sm dark:bg-zinc-900">
        {options.map((o) => (
          <button
            key={o.value}
            role="radio"
            aria-checked={filter === o.value}
            onClick={() => onFilter(o.value)}
            className={`h-7 rounded-md px-2.5 font-medium transition ${focusRing} ${
              filter === o.value
                ? 'bg-white text-zinc-900 shadow-sm ring-1 ring-zinc-200 dark:bg-zinc-800 dark:text-zinc-100 dark:ring-zinc-700'
                : 'text-zinc-500 hover:text-zinc-800 dark:text-zinc-400 dark:hover:text-zinc-200'
            }`}
          >
            {o.label} <span className="tabular-nums text-zinc-400">{o.count}</span>
          </button>
        ))}
      </div>
    </div>
  )
}
