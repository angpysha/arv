import { useCallback, useMemo, useState, type CSSProperties } from 'react'
import {
  addComment,
  ApiError,
  approveLesson,
  authorLesson,
  createThread,
  getLessons,
  getRoundDiff,
  patchThread,
  rejectLesson,
  setVerdict,
} from '../api/client'
import type { AuthorLessonBody, Side, ThreadStatus, ThreadType, Verdict } from '../api/types'
import type { View } from '../lib/route'
import { canComment, commentBlockMessage, placeThreads } from '../lib/placement'
import { matchesFilter, type ThreadFilter } from '../lib/threads'
import { useDraftPeek } from '../state/drafts'
import { useLiveRefetch } from '../state/live'
import { useRouter } from '../state/router'
import { useDiff, useResource, useReviewState } from '../state/useApi'
import { ErrorView } from './ErrorView'
import { FileDiff } from './FileDiff'
import { FileList } from './FileList'
import { Layout } from './Layout'
import { NewRoundNotice } from './NewRoundNotice'
import { OutsideThreads } from './OutsideThreads'
import { COMPACT_BAR_HEIGHT, ReviewHeader } from './ReviewHeader'
import { RoundSwitcher } from './RoundSwitcher'
import { ThreadSummary } from './ThreadSummary'
import { InlineError, Spinner, EmptyState } from './kit'
import { LessonContext } from './LessonPanel'
import { IconLayers } from './icons'
import type { ThreadActions } from './ThreadCard'
import type { Commentable } from './FileDiff'

export interface NewThreadInput {
  file: string
  side: Side
  line_start: number
  line_end: number
  type: ThreadType
  body: string
}

/** The review screen: header, verdict, round switcher, file list and diffs with threads. */
export function ReviewPage({ id, view }: { id: string; view: View }) {
  const { route, navigate } = useRouter()
  const state = useReviewState(id)
  const [filter, setFilter] = useState<ThreadFilter>('open')
  const [notice, setNotice] = useState<number | null>(null)
  const [collapsed, setCollapsed] = useState<Record<string, boolean>>({})
  // While the compact header bar is shown, sticky file headers and the file list sit below it.
  const [compactBar, setCompactBar] = useState(false)

  const rounds = state.data?.rounds ?? []
  const last = rounds.length > 0 ? rounds[rounds.length - 1] : null
  // "Latest round" is pinned to the round that was latest when the screen opened, so a new round
  // submitted meanwhile does not switch what the human is reading (FR-030); a notice offers it.
  const [pinnedLatest, setPinnedLatest] = useState<number | null>(null)
  if (pinnedLatest === null && last !== null) setPinnedLatest(last.number)
  const shownRoundNumber = view.mode === 'round' ? (view.n ?? pinnedLatest ?? last?.number ?? null) : view.to
  const roundExists = (n: number) => rounds.some((r) => r.number === n)
  const viewValid =
    state.data === null ||
    (view.mode === 'round' ? shownRoundNumber !== null && roundExists(shownRoundNumber) : roundExists(view.from) && roundExists(view.to))

  const diffSpec =
    state.data === null || !viewValid || shownRoundNumber === null
      ? null
      : view.mode === 'round'
        ? { round: shownRoundNumber }
        : { from: view.from, to: view.to }
  const diff = useDiff(id, diffSpec)

  // Interdiff: new threads anchor on round `to`, whose own diff (from base) must contain the file (FR-015).
  const toPaths = useResource(
    view.mode === 'interdiff' && viewValid && state.data ? `paths:${id}:${view.to}` : null,
    async (signal) => new Set((await getRoundDiff(id, view.mode === 'interdiff' ? view.to : 0, signal)).files.map((f) => f.path)),
  )

  // Lessons of the work tree: repeat counts and the repeat picker of the lesson blocks.
  const lessons = useResource('lessons', getLessons)

  useLiveRefetch(route, {
    state: state.refetch,
    lessons: lessons.refetch,
    diff: diff.refetch,
    onNewRound: (_review, round) => setNotice(round),
    knownRounds: rounds.map((r) => r.number),
  })

  const review = state.data?.review ?? null
  const readOnly = review?.status === 'closed'
  const threads = state.data?.threads ?? []

  // A thread with an unsent reply stays visible even if it no longer matches the filter (e.g. the
  // agent resolved it while the human was typing), so the draft is never hidden (FR-031).
  const peekDraft = useDraftPeek()
  const visibleThreads = threads.filter((t) => matchesFilter(t, filter) || peekDraft(`reply:${t.id}`).trim() !== '')
  const placement = diff.data && state.data ? placeThreads(diff.data, visibleThreads, rounds) : null

  // Writes: on success re-read the state (the event will come too, harmlessly); on conflict the
  // review was closed meanwhile, so re-read to switch to read-only. Errors are re-thrown so the
  // form keeps its text and shows the message (FR-004).
  const write = useCallback(
    async <T,>(op: () => Promise<T>): Promise<T> => {
      try {
        const result = await op()
        await state.refetch()
        return result
      } catch (e) {
        if (e instanceof ApiError && (e.code === 'conflict' || e.code === 'not_found' || e.code === 'invalid')) void state.refetch()
        throw e
      }
    },
    [state],
  )

  const actions: ThreadActions = useMemo(
    () => ({
      reply: (thread: string, body: string) => write(() => addComment(thread, body)).then(() => undefined),
      setStatus: (thread: string, status: ThreadStatus) => write(() => patchThread(thread, { status })).then(() => undefined),
      setLesson: (thread: string, is_lesson: boolean) => write(() => patchThread(thread, { is_lesson })).then(() => undefined),
      // An approval writes a lesson file, so the lessons are re-read too.
      approveLesson: (thread: string, edit?: { title: string; body: string }) =>
        write(() => approveLesson(thread, edit)).then(() => lessons.refetch()),
      rejectLesson: (thread: string, note: string) => write(() => rejectLesson(thread, note)).then(() => undefined),
      authorLesson: (thread: string, lesson: AuthorLessonBody) =>
        write(() => authorLesson(thread, lesson)).then(() => lessons.refetch()),
    }),
    [write, lessons],
  )
  const lessonContext = useMemo(
    () => ({ reviewStatus: review?.status ?? ('open' as const), lessons: lessons.data }),
    [review?.status, lessons.data],
  )

  const onCreateThread = useCallback(
    (input: NewThreadInput) =>
      write(() => createThread(id, { round: shownRoundNumber ?? 0, ...input })).then(() => undefined),
    [id, shownRoundNumber, write],
  )

  const onVerdict = useCallback(
    (verdict: Exclude<Verdict, 'pending'>, note: string | null) =>
      last ? write(() => setVerdict(id, last.number, verdict, note)).then(() => undefined) : Promise.resolve(),
    [id, last, write],
  )

  if (state.error && !state.data) {
    return (
      <Layout crumbs={[{ label: 'Reviews', to: { kind: 'list' } }, { label: id }]}>
        <ErrorView error={state.error} onRetry={() => void state.refetch()} />
      </Layout>
    )
  }

  const crumbs = [{ label: 'Reviews', to: { kind: 'list' as const } }, { label: id }]

  if (!state.data || !review || !last) {
    return (
      <Layout crumbs={crumbs}>
        <div className="flex items-center gap-2 py-20 text-sm text-zinc-500"><Spinner /> Loading review…</div>
      </Layout>
    )
  }

  const files = diff.data?.files ?? []
  const stickyTop = { '--sticky-top': compactBar ? `calc(3rem + ${COMPACT_BAR_HEIGHT})` : '3rem' } as CSSProperties

  return (
    <Layout crumbs={crumbs}>
      <LessonContext.Provider value={lessonContext}>
        <div style={stickyTop}>
          <ReviewHeader
            state={state.data}
            shownRound={view.mode === 'round' ? shownRoundNumber : null}
            readOnly={readOnly}
            onVerdict={onVerdict}
            onCompactChange={setCompactBar}
          />

          {state.error && <div className="mt-3"><InlineError message={state.error.message} onRetry={() => void state.refetch()} /></div>}

          <div className="mt-5 flex flex-wrap items-center gap-3">
            <RoundSwitcher rounds={rounds} view={view} shownRound={shownRoundNumber ?? last.number} onChange={(v) => navigate({ kind: 'review', id, view: v })} />
            <div className="ml-auto">
              <ThreadSummary threads={threads} filter={filter} onFilter={setFilter} />
            </div>
          </div>

          {!viewValid ? (
            <div className="mt-6">
              <EmptyState icon={<IconLayers size={28} />} title="Round not found">
                This review has rounds 1–{last.number}. Pick one above.
              </EmptyState>
            </div>
          ) : (
            <div className="mt-5 grid gap-5 lg:grid-cols-[280px_minmax(0,1fr)]">
              <aside className="lg:sticky lg:top-[calc(var(--sticky-top)+1rem)] lg:max-h-[calc(100vh-var(--sticky-top)-2rem)] lg:self-start lg:overflow-y-auto">
                <FileList files={files} threads={threads} loading={diff.loading && !diff.data} />
              </aside>

              <div className="min-w-0 space-y-4">
                {placement && placement.outside.length > 0 && (
                  <OutsideThreads id={id} threads={placement.outside} view={view} shownRound={shownRoundNumber ?? last.number} readOnly={readOnly} actions={actions} />
                )}

                {diff.error && !diff.data && (
                  <InlineError
                    message={diff.error.code === 'not_found' ? `The diff is not available: ${diff.error.message} Threads and comments are still shown above.` : diff.error.message}
                    onRetry={() => void diff.refetch()}
                  />
                )}

                {diff.loading && !diff.data && (
                  <div className="space-y-3">
                    {[0, 1].map((i) => <div key={i} className="h-40 animate-pulse rounded-xl bg-zinc-200/60 dark:bg-zinc-800/60" />)}
                  </div>
                )}

                {diff.data && files.length === 0 && (
                  <EmptyState icon={<IconLayers size={28} />} title={view.mode === 'interdiff' ? 'No changes between these rounds' : 'No changes in this round'}>
                    {view.mode === 'interdiff'
                      ? `Round ${view.to} has the same files as round ${view.from}.`
                      : 'The snapshot is identical to the base of the target branch.'}
                  </EmptyState>
                )}

                {diff.data && placement &&
                  files.map((file) => {
                    const base = canComment(file)
                    const commentable: Commentable = !base.ok
                      ? { ok: false, reason: commentBlockMessage(base.reason) }
                      : readOnly
                        ? { ok: false, reason: 'The review is closed.' }
                        : view.mode === 'interdiff' && toPaths.data && !toPaths.data.has(file.path)
                          ? { ok: false, reason: `This file is not in round ${view.to}'s diff from the base, so it cannot be commented here. Open round ${view.to} to comment on it.` }
                          : { ok: true }
                    return (
                      <FileDiff
                        key={file.path}
                        review={id}
                        file={file}
                        placed={placement.byFile.get(file.path) ?? new Map()}
                        view={view}
                        shownRound={shownRoundNumber ?? last.number}
                        commentable={commentable}
                        readOnly={readOnly}
                        collapsed={collapsed[file.path]}
                        onToggle={(c) => setCollapsed((m) => ({ ...m, [file.path]: c }))}
                        onCreateThread={onCreateThread}
                        actions={actions}
                      />
                    )
                  })}
              </div>
            </div>
          )}

          {notice !== null && notice > (shownRoundNumber ?? 0) && (
            <NewRoundNotice
              round={notice}
              onView={() => {
                setNotice(null)
                navigate({ kind: 'review', id, view: { mode: 'round', n: notice } })
              }}
              onInterdiff={
                notice > 1
                  ? () => {
                      setNotice(null)
                      navigate({ kind: 'review', id, view: { mode: 'interdiff', from: notice - 1, to: notice } })
                    }
                  : undefined
              }
              onDismiss={() => setNotice(null)}
            />
          )}
        </div>
      </LessonContext.Provider>
    </Layout>
  )
}
