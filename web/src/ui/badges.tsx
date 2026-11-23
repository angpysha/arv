import type { ReactNode } from 'react'
import type { ReviewStatus, ThreadStatus, ThreadType, Verdict } from '../api/types'
import { IconCheck, IconClock, IconDot, IconOctagon, IconBulb, IconQuestion, IconStar, IconX } from './icons'

// Status, verdict and thread-type badges. Each one carries text and an icon, never colour alone
// (FR-006, FR-009).

const pill = 'inline-flex items-center gap-1 rounded-full px-2 py-0.5 text-xs font-medium ring-1 ring-inset whitespace-nowrap'

function Pill({ className, children, title }: { className: string; children: ReactNode; title?: string }) {
  return (
    <span className={`${pill} ${className}`} title={title}>
      {children}
    </span>
  )
}

export function ReviewStatusBadge({ status }: { status: ReviewStatus }) {
  switch (status) {
    case 'open':
      return <Pill className="bg-sky-50 text-sky-700 ring-sky-600/20 dark:bg-sky-400/10 dark:text-sky-300 dark:ring-sky-400/30"><IconDot size={12} />Open</Pill>
    case 'approved':
      return <Pill className="bg-emerald-50 text-emerald-700 ring-emerald-600/20 dark:bg-emerald-400/10 dark:text-emerald-300 dark:ring-emerald-400/30"><IconCheck size={12} />Approved</Pill>
    case 'closed':
      return <Pill className="bg-zinc-100 text-zinc-600 ring-zinc-500/20 dark:bg-zinc-400/10 dark:text-zinc-400 dark:ring-zinc-400/30"><IconX size={12} />Closed</Pill>
  }
}

export const verdictLabel: Record<Verdict, string> = {
  pending: 'Awaiting review',
  approved: 'Approved',
  changes_requested: 'Changes requested',
}

export function VerdictBadge({ verdict }: { verdict: Verdict }) {
  switch (verdict) {
    case 'pending':
      return <Pill className="bg-zinc-100 text-zinc-700 ring-zinc-500/20 dark:bg-zinc-400/10 dark:text-zinc-300 dark:ring-zinc-400/30"><IconClock size={12} />{verdictLabel.pending}</Pill>
    case 'approved':
      return <Pill className="bg-emerald-50 text-emerald-700 ring-emerald-600/20 dark:bg-emerald-400/10 dark:text-emerald-300 dark:ring-emerald-400/30"><IconCheck size={12} />{verdictLabel.approved}</Pill>
    case 'changes_requested':
      return <Pill className="bg-amber-50 text-amber-800 ring-amber-600/25 dark:bg-amber-400/10 dark:text-amber-300 dark:ring-amber-400/30"><IconAlertSmall />{verdictLabel.changes_requested}</Pill>
  }
}

function IconAlertSmall() {
  return <IconOctagon size={12} />
}

export const threadTypes: ThreadType[] = ['blocking', 'suggestion', 'question', 'nit']

export const threadTypeMeta: Record<ThreadType, { label: string; hint: string; className: string; accent: string; icon: (size: number) => ReactNode }> = {
  blocking: {
    label: 'Blocking',
    hint: 'Must be fixed before approval',
    className: 'bg-rose-50 text-rose-700 ring-rose-600/20 dark:bg-rose-400/10 dark:text-rose-300 dark:ring-rose-400/30',
    accent: 'border-l-rose-500',
    icon: (s) => <IconOctagon size={s} />,
  },
  suggestion: {
    label: 'Suggestion',
    hint: 'Worth changing, not required',
    className: 'bg-indigo-50 text-indigo-700 ring-indigo-600/20 dark:bg-indigo-400/10 dark:text-indigo-300 dark:ring-indigo-400/30',
    accent: 'border-l-indigo-500',
    icon: (s) => <IconBulb size={s} />,
  },
  question: {
    label: 'Question',
    hint: 'Needs an answer',
    className: 'bg-violet-50 text-violet-700 ring-violet-600/20 dark:bg-violet-400/10 dark:text-violet-300 dark:ring-violet-400/30',
    accent: 'border-l-violet-500',
    icon: (s) => <IconQuestion size={s} />,
  },
  nit: {
    label: 'Nit',
    hint: 'Minor, optional',
    className: 'bg-zinc-100 text-zinc-600 ring-zinc-500/20 dark:bg-zinc-400/10 dark:text-zinc-400 dark:ring-zinc-400/30',
    accent: 'border-l-zinc-400',
    icon: (s) => <IconDot size={s} />,
  },
}

export function ThreadTypeBadge({ type }: { type: ThreadType }) {
  const m = threadTypeMeta[type]
  return (
    <Pill className={m.className} title={m.hint}>
      {m.icon(12)}
      {m.label}
    </Pill>
  )
}

export function ThreadStatusBadge({ status }: { status: ThreadStatus }) {
  return status === 'open' ? (
    <Pill className="bg-white text-zinc-700 ring-zinc-300 dark:bg-zinc-900 dark:text-zinc-300 dark:ring-zinc-700">Open</Pill>
  ) : (
    <Pill className="bg-emerald-50 text-emerald-700 ring-emerald-600/20 dark:bg-emerald-400/10 dark:text-emerald-300 dark:ring-emerald-400/30"><IconCheck size={12} />Resolved</Pill>
  )
}

export function LessonBadge() {
  return (
    <Pill className="bg-amber-50 text-amber-800 ring-amber-500/30 dark:bg-amber-400/10 dark:text-amber-300 dark:ring-amber-400/30" title="Marked as a lesson for the agent">
      <IconStar size={12} />Lesson
    </Pill>
  )
}

export function RoundBadge({ n, title }: { n: number; title?: string }) {
  return (
    <Pill className="bg-zinc-100 text-zinc-600 ring-zinc-400/20 dark:bg-zinc-800 dark:text-zinc-400 dark:ring-zinc-600/40" title={title}>
      R{n}
    </Pill>
  )
}
