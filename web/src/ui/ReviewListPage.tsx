import type { ReviewSummary } from '../api/types'
import { Link } from '../state/router'
import { useReviewList } from '../state/useApi'
import { useLiveRefetch } from '../state/live'
import { formatTime } from '../lib/text'
import { Layout } from './Layout'
import { ReviewStatusBadge, VerdictBadge } from './badges'
import { IconArrowRight, IconBranch, IconChat, IconLayers } from './icons'
import { EmptyState, InlineError, Spinner, focusRing } from './kit'

/** FR-006, FR-007: every review of this work tree, newest first (order as the daemon returns). */
export function ReviewListPage() {
  const list = useReviewList()
  useLiveRefetch({ kind: 'list' }, { list: list.refetch })

  return (
    <Layout crumbs={[{ label: 'Reviews' }]}>
      <div className="mb-5 flex items-end justify-between gap-4">
        <div>
          <h1 className="text-xl font-semibold tracking-tight">Reviews</h1>
          <p className="mt-1 text-sm text-zinc-500 dark:text-zinc-400">Changes your coding agent submitted for review in this work tree.</p>
        </div>
        {list.loading && list.data && <Spinner />}
      </div>

      {list.error && <div className="mb-4"><InlineError message={list.error.message} onRetry={() => void list.refetch()} /></div>}

      {!list.data && list.loading && (
        <div className="space-y-3">
          {[0, 1, 2].map((i) => (
            <div key={i} className="h-24 animate-pulse rounded-xl bg-zinc-200/60 dark:bg-zinc-800/60" />
          ))}
        </div>
      )}

      {list.data && list.data.length === 0 && (
        <EmptyState icon={<IconLayers size={28} />} title="No reviews yet">
          Reviews appear here when the agent runs <code className="rounded bg-zinc-100 px-1 py-0.5 font-mono text-xs text-zinc-800 dark:bg-zinc-800 dark:text-zinc-200">arv submit -m "…"</code> in this repository.
          This page updates by itself.
        </EmptyState>
      )}

      {list.data && list.data.length > 0 && (
        <ul className="space-y-3">
          {list.data.map((s) => (
            <li key={s.review.id}>
              <ReviewCard summary={s} />
            </li>
          ))}
        </ul>
      )}
    </Layout>
  )
}

function ReviewCard({ summary }: { summary: ReviewSummary }) {
  const { review, latest_round: round, open_threads } = summary
  return (
    <Link
      to={{ kind: 'review', id: review.id, view: { mode: 'round', n: null } }}
      className={`group block rounded-xl border border-zinc-200 bg-white p-4 shadow-sm transition hover:border-indigo-300 hover:shadow-md dark:border-zinc-800 dark:bg-zinc-900 dark:hover:border-indigo-500/50 ${focusRing}`}
    >
      <div className="flex flex-wrap items-center gap-2">
        <span className="font-mono text-xs text-zinc-400">{review.id}</span>
        <span className="flex min-w-0 items-center gap-1.5 text-sm font-medium">
          <IconBranch className="shrink-0 text-zinc-400" />
          <span className="truncate">{review.branch}</span>
          <IconArrowRight size={12} className="shrink-0 text-zinc-400" />
          <span className="truncate text-zinc-500 dark:text-zinc-400">{review.target_branch}</span>
        </span>
        <span className="ml-auto flex items-center gap-2">
          <ReviewStatusBadge status={review.status} />
        </span>
      </div>
      <p className="mt-2 line-clamp-2 text-[15px] text-zinc-800 dark:text-zinc-200">{round.summary || <span className="italic text-zinc-400">No summary</span>}</p>
      <div className="mt-3 flex flex-wrap items-center gap-x-4 gap-y-2 text-xs text-zinc-500 dark:text-zinc-400">
        <span className="font-medium text-zinc-700 dark:text-zinc-300">Round {round.number}</span>
        <VerdictBadge verdict={round.verdict} />
        <span className={`flex items-center gap-1 ${open_threads > 0 ? 'text-zinc-700 dark:text-zinc-300' : ''}`}>
          <IconChat size={13} />
          {open_threads} open {open_threads === 1 ? 'thread' : 'threads'}
        </span>
        <span title={round.created_at}>{formatTime(round.created_at, Date.now()).relative}</span>
        <span className="ml-auto hidden items-center gap-1 text-indigo-600 opacity-0 transition group-hover:opacity-100 sm:flex dark:text-indigo-400">
          Open review <IconArrowRight size={12} />
        </span>
      </div>
    </Link>
  )
}
