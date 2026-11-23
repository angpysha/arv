import type { ApiError } from '../api/client'
import { Link } from '../state/router'
import { IconAlert } from './icons'
import { Button, focusRing } from './kit'

/** Full-page error: not found, or an API failure with the daemon's own message (FR-004). */
export function ErrorView({ title, error, onRetry }: { title?: string; error?: ApiError | null; onRetry?: () => void }) {
  const notFound = !error || error.code === 'not_found' || error.code === 'invalid_id'
  return (
    <div className="mx-auto mt-16 max-w-lg rounded-xl border border-zinc-200 bg-white p-8 text-center shadow-sm dark:border-zinc-800 dark:bg-zinc-900">
      <div className="mx-auto mb-4 grid size-10 place-items-center rounded-full bg-rose-50 text-rose-600 dark:bg-rose-500/10 dark:text-rose-400">
        <IconAlert size={20} />
      </div>
      <h1 className="text-base font-semibold">{title ?? (notFound ? 'Not found' : 'Something went wrong')}</h1>
      {error && <p className="mt-2 break-words text-sm text-zinc-500 dark:text-zinc-400">{error.message}</p>}
      <div className="mt-6 flex justify-center gap-2">
        {!notFound && onRetry && (
          <Button variant="primary" onClick={onRetry}>
            Retry
          </Button>
        )}
        <Link
          to={{ kind: 'list' }}
          className={`inline-flex h-9 items-center rounded-md px-3.5 text-sm font-medium text-indigo-600 hover:bg-indigo-50 dark:text-indigo-400 dark:hover:bg-indigo-500/10 ${focusRing}`}
        >
          All reviews
        </Link>
      </div>
    </div>
  )
}
