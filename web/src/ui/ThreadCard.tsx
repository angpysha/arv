import { useEffect, useRef, useState, type FocusEvent } from 'react'
import type { Comment, Thread, ThreadStatus } from '../api/types'
import { formatTime } from '../lib/text'
import { useDraft } from '../state/drafts'
import { LessonBadge, RoundBadge, ThreadStatusBadge, ThreadTypeBadge, threadTypeMeta } from './badges'
import { IconBot, IconCheck, IconChevron, IconReply, IconRotate, IconStar } from './icons'
import { Button, InlineError, Spinner, focusRing } from './kit'
import { LessonPanel, type LessonActions } from './LessonPanel'
import { ReplyForm } from './ReplyForm'

/** Write operations on a thread; each rejects with ApiError (message shown, input kept). */
export interface ThreadActions extends LessonActions {
  reply(thread: string, body: string): Promise<void>
  setStatus(thread: string, status: ThreadStatus): Promise<void>
  setLesson(thread: string, isLesson: boolean): Promise<void>
}

export interface ThreadCardProps {
  thread: Thread
  /** Round shown on screen; a thread from another round gets a "from round N" mark. */
  shownRound: number
  readOnly: boolean
  actions: ThreadActions
  /** Hover/expand callback for highlighting the thread's line range in the diff. */
  onHighlight?: (on: boolean) => void
}

/** `L12` or `L12–18`, with the side. */
export function rangeLabel(thread: Pick<Thread, 'side' | 'line_start' | 'line_end'>): string {
  const lines = thread.line_start === thread.line_end ? `L${thread.line_start}` : `L${thread.line_start}–${thread.line_end}`
  return `${lines} (${thread.side})`
}

type Pending = 'status' | 'lesson' | null

/** A thread with its comments, reply box and actions (FR-016–FR-018, FR-022). */
export function ThreadCard({ thread, shownRound, readOnly, actions, onHighlight }: ThreadCardProps) {
  const [replyDraft] = useDraft(`reply:${thread.id}`)
  const [replying, setReplying] = useState(() => !readOnly && replyDraft !== '')
  const [expanded, setExpanded] = useState(() => thread.status === 'open' || (!readOnly && replyDraft !== ''))
  // Resolving collapses the card, reopening expands it (derived from the status change).
  const [seenStatus, setSeenStatus] = useState(thread.status)
  if (seenStatus !== thread.status) {
    setSeenStatus(thread.status)
    setExpanded(thread.status === 'open')
  }
  const [pending, setPending] = useState<Pending>(null)
  // A card can unmount while hovered (e.g. resolved under the "open" filter): drop its highlight.
  const highlightRef = useRef(onHighlight)
  highlightRef.current = onHighlight
  useEffect(() => () => highlightRef.current?.(false), [])
  const [error, setError] = useState<string | null>(null)

  const run = async (kind: Exclude<Pending, null>, op: () => Promise<void>) => {
    setPending(kind)
    setError(null)
    try {
      await op()
    } catch (e) {
      setError(e instanceof Error ? e.message : String(e))
    } finally {
      setPending(null)
    }
  }

  const otherRound = thread.round !== shownRound
  const meta = threadTypeMeta[thread.type]
  const first = thread.comments[0]

  const highlightHandlers = onHighlight
    ? {
        onMouseEnter: () => onHighlight(true),
        onMouseLeave: () => onHighlight(false),
        onFocus: () => onHighlight(true),
        onBlur: (e: FocusEvent<HTMLElement>) => {
          if (!e.currentTarget.contains(e.relatedTarget as Node | null)) onHighlight(false)
        },
      }
    : {}

  if (!expanded) {
    return (
      <article
        aria-label={`Thread ${thread.id}, ${meta.label}, ${thread.status}`}
        className={`rounded-lg border border-l-4 border-zinc-200 bg-zinc-50/80 font-sans dark:border-zinc-800 dark:bg-zinc-900/60 ${meta.accent}`}
        {...highlightHandlers}
      >
        <button
          type="button"
          aria-expanded={false}
          onClick={() => setExpanded(true)}
          className={`flex w-full min-w-0 items-center gap-2 rounded-r-lg px-3 py-2 text-left text-xs text-zinc-600 hover:bg-zinc-100/80 dark:text-zinc-400 dark:hover:bg-zinc-800/60 ${focusRing}`}
        >
          <IconChevron size={14} className="shrink-0 text-zinc-400" />
          <ThreadStatusBadge status={thread.status} />
          <ThreadTypeBadge type={thread.type} />
          {thread.is_lesson && (
            <span className="shrink-0" title="Lesson">
              <IconStar size={13} className="fill-amber-400 text-amber-500" />
              <span className="sr-only">Lesson</span>
            </span>
          )}
          <span className="min-w-0 flex-1 truncate text-zinc-700 dark:text-zinc-300">{first ? firstLine(first.body) : ''}</span>
          <span className="shrink-0 tabular-nums text-zinc-400 dark:text-zinc-500">
            {thread.comments.length} {thread.comments.length === 1 ? 'comment' : 'comments'}
          </span>
        </button>
      </article>
    )
  }

  return (
    <article
      aria-label={`Thread ${thread.id}, ${meta.label}, ${thread.status}`}
      className={`overflow-hidden rounded-lg border border-l-4 border-zinc-200 bg-white font-sans shadow-sm dark:border-zinc-800 dark:bg-zinc-900 ${meta.accent}`}
      {...highlightHandlers}
    >
      <header className="flex flex-wrap items-center gap-1.5 border-b border-zinc-100 px-3 py-2 dark:border-zinc-800">
        {thread.status === 'resolved' && (
          <button
            type="button"
            aria-expanded={true}
            aria-label="Collapse thread"
            onClick={() => setExpanded(false)}
            className={`-ml-1 rounded p-0.5 text-zinc-400 hover:bg-zinc-100 hover:text-zinc-700 dark:hover:bg-zinc-800 dark:hover:text-zinc-200 ${focusRing}`}
          >
            <IconChevron size={14} className="rotate-90" />
          </button>
        )}
        <ThreadTypeBadge type={thread.type} />
        <ThreadStatusBadge status={thread.status} />
        {thread.is_lesson && <LessonBadge />}
        {otherRound && (
          <span className="inline-flex items-center gap-1 text-xs text-amber-700 dark:text-amber-400" title="The code may have changed since this thread was created.">
            <RoundBadge n={thread.round} />
            from round {thread.round}
          </span>
        )}
        <span className="ml-auto font-mono text-[11px] text-zinc-400 dark:text-zinc-500">{rangeLabel(thread)}</span>
      </header>

      <ol className="divide-y divide-zinc-100 dark:divide-zinc-800/80">
        {thread.comments.map((c) => (
          <CommentItem key={c.id} comment={c} />
        ))}
      </ol>

      <LessonPanel thread={thread} actions={actions} />

      {error && (
        <div className="px-3 pb-2">
          <InlineError message={error} />
        </div>
      )}

      <footer className="border-t border-zinc-100 bg-zinc-50/60 px-3 py-2 dark:border-zinc-800 dark:bg-zinc-950/30">
        {replying && !readOnly ? (
          <ReplyForm thread={thread.id} onSubmit={(body) => actions.reply(thread.id, body)} onCancel={() => setReplying(false)} />
        ) : (
          <div className="flex flex-wrap items-center gap-1.5">
            {!readOnly && (
              <button
                type="button"
                onClick={() => setReplying(true)}
                className={`mr-auto flex min-w-[10rem] flex-1 items-center gap-1.5 rounded-md bg-white px-2.5 py-1.5 text-left text-xs text-zinc-400 ring-1 ring-inset ring-zinc-200 hover:ring-zinc-300 dark:bg-zinc-900 dark:text-zinc-500 dark:ring-zinc-700 dark:hover:ring-zinc-600 ${focusRing}`}
              >
                <IconReply size={13} />
                Reply…
              </button>
            )}
            <div className={`flex items-center gap-1.5 ${readOnly ? 'ml-auto' : ''}`}>
              <Button
                size="sm"
                variant="ghost"
                aria-pressed={thread.is_lesson}
                disabled={readOnly || pending !== null}
                title={thread.is_lesson ? 'Unmark as lesson' : 'Mark as a lesson for the agent'}
                onClick={() => void run('lesson', () => actions.setLesson(thread.id, !thread.is_lesson))}
                className={thread.is_lesson ? 'text-amber-700 dark:text-amber-300' : ''}
              >
                {pending === 'lesson' ? (
                  <Spinner className="size-3" />
                ) : (
                  <IconStar size={13} className={thread.is_lesson ? 'fill-amber-400 text-amber-500' : ''} />
                )}
                Lesson
              </Button>
              {thread.status === 'open' ? (
                <Button
                  size="sm"
                  disabled={readOnly || pending !== null}
                  onClick={() => void run('status', () => actions.setStatus(thread.id, 'resolved'))}
                >
                  {pending === 'status' ? <Spinner className="size-3" /> : <IconCheck size={13} className="text-emerald-600 dark:text-emerald-400" />}
                  Resolve
                </Button>
              ) : (
                <Button
                  size="sm"
                  disabled={readOnly || pending !== null}
                  onClick={() => void run('status', () => actions.setStatus(thread.id, 'open'))}
                >
                  {pending === 'status' ? <Spinner className="size-3" /> : <IconRotate size={13} />}
                  Reopen
                </Button>
              )}
            </div>
          </div>
        )}
      </footer>
    </article>
  )
}

function firstLine(body: string): string {
  const i = body.indexOf('\n')
  return (i < 0 ? body : body.slice(0, i)).replace(/\r$/, '')
}

function CommentItem({ comment }: { comment: Comment }) {
  const time = formatTime(comment.created_at, Date.now())
  const agent = comment.author === 'agent'
  return (
    <li className="flex gap-2.5 px-3 py-2.5">
      <span
        aria-hidden="true"
        className={`mt-0.5 grid size-6 shrink-0 place-items-center rounded-full text-[10px] font-semibold ${
          agent
            ? 'bg-emerald-100 text-emerald-700 ring-1 ring-emerald-600/20 dark:bg-emerald-400/15 dark:text-emerald-300 dark:ring-emerald-400/30'
            : 'bg-indigo-600 text-white dark:bg-indigo-500'
        }`}
      >
        {agent ? <IconBot size={13} /> : 'Y'}
      </span>
      <div className="min-w-0 flex-1">
        <div className="flex items-baseline gap-2 text-xs">
          <span className="font-semibold text-zinc-800 dark:text-zinc-200">{agent ? 'Agent' : 'You'}</span>
          {agent && (
            <span className="rounded bg-emerald-50 px-1 text-[10px] font-medium uppercase tracking-wide text-emerald-700 dark:bg-emerald-400/10 dark:text-emerald-300">
              bot
            </span>
          )}
          <time dateTime={comment.created_at} title={time.absolute} className="text-zinc-400 dark:text-zinc-500">
            {time.relative}
          </time>
        </div>
        <p className="mt-0.5 text-sm leading-relaxed whitespace-pre-wrap break-words text-zinc-800 dark:text-zinc-200">{comment.body}</p>
      </div>
    </li>
  )
}
