import { useEffect, useState } from 'react'
import { getLessons } from '../api/client'
import type { Lesson, LessonOccurrence } from '../api/types'
import { useLiveRefetch } from '../state/live'
import { Link } from '../state/router'
import { useResource } from '../state/useApi'
import { IconAlert, IconBook, IconBranch, IconFile, IconStar } from './icons'
import { EmptyState, InlineError, Spinner, focusRing } from './kit'
import { Layout } from './Layout'
import { timesLabel } from './LessonPanel'

/**
 * `/lessons` (specs/007-lessons/spec.md FR-022, US4): every approved lesson of this work tree with its count, text
 * and occurrences. Lesson files give no events, so any known event re-reads the list (hand edits show up then or
 * on reload).
 */
export function LessonsPage() {
  const lessons = useResource('lessons', getLessons)
  useLiveRefetch({ kind: 'lessons' }, { lessons: lessons.refetch })
  const target = useHashTarget(lessons.data !== null)

  return (
    <Layout crumbs={[{ label: 'Lessons' }]}>
      <div className="mb-5 flex items-end justify-between gap-4">
        <div>
          <h1 className="text-xl font-semibold tracking-tight">Lessons</h1>
          <p className="mt-1 text-sm text-zinc-500 dark:text-zinc-400">
            Approved lessons from review threads, stored as files in <code className="font-mono text-xs">.arv/lessons/</code>. Most repeated first.
          </p>
        </div>
        {lessons.loading && lessons.data && <Spinner />}
      </div>

      {lessons.error && <div className="mb-4"><InlineError message={lessons.error.message} onRetry={() => void lessons.refetch()} /></div>}

      {!lessons.data && lessons.loading && (
        <div className="space-y-3">
          {[0, 1].map((i) => (
            <div key={i} className="h-32 animate-pulse rounded-xl bg-zinc-200/60 dark:bg-zinc-800/60" />
          ))}
        </div>
      )}

      {lessons.data && lessons.data.skipped.length > 0 && (
        <div role="status" className="mb-4 flex items-start gap-2 rounded-lg bg-amber-50 px-3 py-2 text-sm text-amber-900 ring-1 ring-inset ring-amber-500/30 dark:bg-amber-400/10 dark:text-amber-200 dark:ring-amber-400/30">
          <IconAlert size={16} className="mt-0.5 shrink-0" />
          <span>
            Skipped {lessons.data.skipped.length === 1 ? 'a file that cannot' : `${lessons.data.skipped.length} files that cannot`} be read:{' '}
            {lessons.data.skipped.map((f, i) => (
              <span key={f}>
                {i > 0 && ', '}
                <code className="font-mono text-xs">{f}</code>
              </span>
            ))}
          </span>
        </div>
      )}

      {lessons.data && lessons.data.lessons.length === 0 && (
        <EmptyState icon={<IconBook size={28} />} title="No lessons yet">
          Mark a thread as a lesson with the star. The agent proposes the wording, you approve it, and the lesson appears here.
          This page updates by itself.
        </EmptyState>
      )}

      {lessons.data && lessons.data.lessons.length > 0 && (
        <ul className="space-y-3">
          {lessons.data.lessons.map((l) => (
            <li key={l.id}>
              <LessonCard lesson={l} storeKey={lessons.data!.store_key} highlighted={target === l.id} />
            </li>
          ))}
        </ul>
      )}
    </Layout>
  )
}

function readHash(): string | null {
  const hash = window.location.hash.slice(1)
  try {
    return hash === '' ? null : decodeURIComponent(hash)
  } catch {
    return null
  }
}

/** The lesson id in the URL fragment (followed on `hashchange`), scrolled into view once the list is there. */
function useHashTarget(ready: boolean): string | null {
  const [target, setTarget] = useState(readHash)
  useEffect(() => {
    const onHash = () => setTarget(readHash())
    window.addEventListener('hashchange', onHash)
    return () => window.removeEventListener('hashchange', onHash)
  }, [])
  useEffect(() => {
    if (ready && target) document.getElementById(`lesson-${target}`)?.scrollIntoView({ block: 'center' })
  }, [ready, target])
  return target
}

function LessonCard({ lesson, storeKey, highlighted }: { lesson: Lesson; storeKey: string; highlighted: boolean }) {
  return (
    <article
      id={`lesson-${lesson.id}`}
      aria-label={lesson.title}
      className={`scroll-mt-20 rounded-xl border bg-white p-4 shadow-sm dark:bg-zinc-900 ${
        highlighted ? 'border-amber-400 ring-2 ring-amber-400/40 dark:border-amber-400/60' : 'border-zinc-200 dark:border-zinc-800'
      }`}
    >
      <header className="flex flex-wrap items-start gap-x-3 gap-y-1">
        <h2 className="flex min-w-0 items-center gap-1.5 text-[15px] font-semibold text-zinc-900 dark:text-zinc-100">
          <IconStar size={15} className="shrink-0 fill-amber-400 text-amber-500" />
          <span className="break-words">{lesson.title}</span>
        </h2>
        <span
          className="ml-auto inline-flex items-center gap-1 rounded-full bg-amber-50 px-2 py-0.5 text-xs font-medium text-amber-800 ring-1 ring-inset ring-amber-500/30 dark:bg-amber-400/10 dark:text-amber-300 dark:ring-amber-400/30"
          title={`Seen ${timesLabel(lesson.count)} in reviews`}
        >
          <span className="tabular-nums">×{lesson.count}</span>
          <span className="sr-only">occurrences</span>
        </span>
      </header>
      <div className="mt-1 flex flex-wrap gap-x-3 text-xs text-zinc-500 dark:text-zinc-400">
        <code className="font-mono">{lesson.id}</code>
        <span>created {lesson.created}</span>
        {lesson.updated !== lesson.created && <span>updated {lesson.updated}</span>}
      </div>
      <p className="mt-2.5 whitespace-pre-wrap break-words text-sm leading-relaxed text-zinc-800 dark:text-zinc-200">{lesson.body}</p>
      {lesson.occurrences.length > 0 && (
        <details className="group mt-3 rounded-lg bg-zinc-50 dark:bg-zinc-950/40" open={lesson.occurrences.length <= 3}>
          <summary className={`cursor-pointer select-none rounded-lg px-3 py-1.5 text-xs font-medium text-zinc-600 dark:text-zinc-400 ${focusRing}`}>
            {lesson.occurrences.length === 1 ? '1 occurrence' : `${lesson.occurrences.length} occurrences`}
          </summary>
          <ul className="divide-y divide-zinc-200/70 px-3 pb-1 dark:divide-zinc-800">
            {lesson.occurrences.map((o, i) => (
              <li key={i}>
                <Occurrence occurrence={o} local={o.store_key === storeKey} />
              </li>
            ))}
          </ul>
        </details>
      )}
    </article>
  )
}

function Occurrence({ occurrence: o, local }: { occurrence: LessonOccurrence; local: boolean }) {
  const lines = o.line_start === o.line_end ? `${o.line_start}` : `${o.line_start}–${o.line_end}`
  const where = `${o.review} · ${o.thread}`
  return (
    <div className="flex flex-wrap items-center gap-x-3 gap-y-0.5 py-1.5 text-xs text-zinc-600 dark:text-zinc-400">
      <span className="tabular-nums text-zinc-400 dark:text-zinc-500">{o.date}</span>
      {local ? (
        <Link
          to={{ kind: 'review', id: o.review, view: { mode: 'round', n: null } }}
          className={`rounded font-mono font-medium text-indigo-700 hover:underline dark:text-indigo-300 ${focusRing}`}
        >
          {where}
        </Link>
      ) : (
        <span className="font-mono" title="A review from another work tree">{where}</span>
      )}
      <span className="flex min-w-0 items-center gap-1">
        <IconBranch size={12} className="shrink-0 text-zinc-400" />
        <span className="truncate">{o.branch}</span>
      </span>
      <span className="flex min-w-0 items-center gap-1 font-mono">
        <IconFile size={12} className="shrink-0 text-zinc-400" />
        <span className="truncate">{o.file}:{lines}</span>
      </span>
    </div>
  )
}
