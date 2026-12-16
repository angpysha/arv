import { createContext, useContext, useState, type ReactNode } from 'react'
import type { AuthorLessonBody, Lesson, LessonList, LessonProposal, ReviewStatus, Thread } from '../api/types'
import { canDecide, lessonBlock, lessonDraftError, linkedLesson } from '../lib/lessons'
import { useDraft } from '../state/drafts'
import { Link } from '../state/router'
import { IconBot, IconCheck, IconPencil, IconStar, IconX } from './icons'
import { Button, InlineError, Spinner, focusRing } from './kit'
import { textareaClass } from './ReplyForm'

// The lesson block of a thread card (specs/007-lessons/spec.md FR-022): waiting for the agent, a proposal to
// approve, edit or reject, or the approved lesson.

/** Lesson writes; each rejects with ApiError (message shown, input kept). */
export interface LessonActions {
  approveLesson(thread: string, edit?: { title: string; body: string }): Promise<void>
  rejectLesson(thread: string, note: string): Promise<void>
  authorLesson(thread: string, lesson: AuthorLessonBody): Promise<void>
}

export interface LessonContextValue {
  reviewStatus: ReviewStatus
  /** `GET /api/lessons`, for repeat counts and the repeat picker; `null` while loading or unavailable. */
  lessons: LessonList | null
}

export const LessonContext = createContext<LessonContextValue>({ reviewStatus: 'open', lessons: null })

const box =
  'border-t border-amber-200/80 bg-amber-50/50 px-3 py-2.5 text-sm dark:border-amber-400/20 dark:bg-amber-400/[0.04]'

const inputClass =
  'block w-full rounded-md border-0 bg-white px-3 py-1.5 text-sm text-zinc-900 shadow-sm ring-1 ring-inset ring-zinc-300 placeholder:text-zinc-400 focus:ring-2 focus:ring-inset focus:ring-indigo-500 focus:outline-none dark:bg-zinc-950 dark:text-zinc-100 dark:ring-zinc-700 dark:placeholder:text-zinc-500'

type Mode = 'view' | 'edit' | 'reject' | 'author'

export function LessonPanel({ thread, actions }: { thread: Thread; actions: LessonActions }) {
  const { reviewStatus, lessons } = useContext(LessonContext)
  const block = lessonBlock(thread, reviewStatus)
  const [mode, setMode] = useState<Mode>('view')
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState<string | null>(null)

  if (block.state === 'none') return null
  const decide = canDecide(block, reviewStatus)
  const lessonId = linkedLesson(block)
  const lesson = lessonId ? lessons?.lessons.find((l) => l.id === lessonId) ?? null : null

  /** Runs a write; true on success (the form closes), false with the message shown (the text stays). */
  const run = async (op: () => Promise<void>): Promise<boolean> => {
    setBusy(true)
    setError(null)
    try {
      await op()
      setMode('view')
      return true
    } catch (e) {
      setError(e instanceof Error ? e.message : String(e))
      return false
    } finally {
      setBusy(false)
    }
  }

  const close = () => {
    setMode('view')
    setError(null)
  }

  let content: ReactNode
  if (mode === 'edit' && block.state === 'proposed') {
    content = (
      <LessonForm
        thread={thread.id}
        initial={{ title: block.proposal.title ?? '', body: block.proposal.body ?? '' }}
        submitLabel="Approve"
        busy={busy}
        onSubmit={(draft) => run(() => actions.approveLesson(thread.id, draft))}
        onCancel={close}
      />
    )
  } else if (mode === 'reject' && block.state === 'proposed') {
    content = <RejectForm thread={thread.id} busy={busy} onSubmit={(note) => run(() => actions.rejectLesson(thread.id, note))} onCancel={close} />
  } else if (mode === 'author') {
    content = (
      <AuthorForm
        thread={thread.id}
        initial={block.state === 'proposed' ? { title: block.proposal.title ?? '', body: block.proposal.body ?? '' } : null}
        lessons={lessons?.lessons ?? []}
        busy={busy}
        onSubmit={(body) => run(() => actions.authorLesson(thread.id, body))}
        onCancel={close}
      />
    )
  } else {
    content = (
      <>
        <BlockBody state={block.state} proposal={'proposal' in block ? block.proposal : null} lesson={lesson} lessonId={lessonId} />
        {decide && (
          <div className="mt-2.5 flex flex-wrap items-center gap-1.5">
            {block.state === 'proposed' ? (
              <>
                <Button size="sm" variant="success" disabled={busy} onClick={() => void run(() => actions.approveLesson(thread.id))}>
                  {busy ? <Spinner className="size-3" /> : <IconCheck size={13} />}
                  Approve
                </Button>
                {block.proposal.kind === 'new' && (
                  <Button size="sm" disabled={busy} onClick={() => setMode('edit')}>
                    <IconPencil size={13} />
                    Edit
                  </Button>
                )}
                <Button size="sm" variant="ghost" disabled={busy} onClick={() => setMode('reject')}>
                  <IconX size={13} />
                  Reject
                </Button>
                {block.proposal.kind === 'repeat' && (
                  <Button size="sm" variant="ghost" disabled={busy} onClick={() => setMode('author')} className="ml-auto">
                    <IconPencil size={13} />
                    Write it yourself
                  </Button>
                )}
              </>
            ) : (
              <Button size="sm" disabled={busy} onClick={() => setMode('author')}>
                <IconPencil size={13} />
                Write it yourself
              </Button>
            )}
          </div>
        )}
      </>
    )
  }

  return (
    <section aria-label="Lesson" className={box}>
      {content}
      {error && (
        <div className="mt-2">
          <InlineError message={error} />
        </div>
      )}
    </section>
  )
}

function Heading({ children }: { children: ReactNode }) {
  return (
    <div className="flex items-center gap-1.5 text-xs font-medium text-amber-800 dark:text-amber-300">
      <IconStar size={13} className="fill-amber-400 text-amber-500" />
      {children}
    </div>
  )
}

function AuthorMark({ proposal }: { proposal: LessonProposal }) {
  return proposal.author === 'agent' ? (
    <span className="inline-flex items-center gap-1 text-zinc-500 dark:text-zinc-400">
      <IconBot size={12} /> Agent · round {proposal.round}
    </span>
  ) : (
    <span className="text-zinc-500 dark:text-zinc-400">You · round {proposal.round}</span>
  )
}

export function LessonLink({ id, title }: { id: string; title?: string }) {
  return (
    <Link
      to={{ kind: 'lessons' }}
      hash={id}
      className={`rounded font-medium text-indigo-700 underline-offset-2 hover:underline dark:text-indigo-300 ${focusRing}`}
    >
      {title ?? id}
    </Link>
  )
}

export function timesLabel(count: number): string {
  return count === 1 ? 'once' : count === 2 ? 'twice' : `${count} times`
}

function BlockBody({
  state,
  proposal,
  lesson,
  lessonId,
}: {
  state: 'waiting' | 'proposed' | 'approved' | 'rejected' | 'withdrawn'
  proposal: LessonProposal | null
  lesson: Lesson | null
  lessonId: string | null
}) {
  switch (state) {
    case 'waiting':
      return (
        <>
          <Heading>Lesson</Heading>
          <p className="mt-1 text-zinc-600 dark:text-zinc-400">Waiting for the agent to propose a lesson from this thread.</p>
        </>
      )
    case 'rejected':
      return (
        <>
          <Heading>Lesson · proposal rejected</Heading>
          {proposal?.note && (
            <p className="mt-1 text-zinc-700 dark:text-zinc-300">
              Your note: <span className="whitespace-pre-wrap italic">{proposal.note}</span>
            </p>
          )}
          <p className="mt-1 text-zinc-600 dark:text-zinc-400">Waiting for a new proposal from the agent.</p>
        </>
      )
    case 'withdrawn':
      return (
        <>
          <Heading>Lesson · proposal withdrawn</Heading>
          <p className="mt-1 text-zinc-600 dark:text-zinc-400">The lesson mark was removed, so the agent's proposal no longer waits for a decision.</p>
        </>
      )
    case 'proposed':
    case 'approved': {
      const p = proposal!
      const approved = state === 'approved'
      if (p.kind === 'repeat') {
        return (
          <>
            <Heading>{approved ? 'Lesson · repeat approved' : 'Lesson · repeat proposed'}</Heading>
            <p className="mt-1 text-zinc-800 dark:text-zinc-200">
              {approved ? 'Counted as a repeat of ' : 'This repeats '}
              {lessonId ? <LessonLink id={lessonId} title={lesson?.title} /> : null}
              {lesson && <span className="text-zinc-500 dark:text-zinc-400"> — seen {timesLabel(lesson.count)} so far</span>}
            </p>
            <p className="mt-1 text-xs"><AuthorMark proposal={p} /></p>
          </>
        )
      }
      return (
        <>
          <Heading>{approved ? 'Lesson · approved' : 'Lesson · proposed'}</Heading>
          <h4 className="mt-1 font-semibold text-zinc-900 dark:text-zinc-100">
            {approved && lessonId ? <LessonLink id={lessonId} title={p.title ?? lessonId} /> : p.title}
          </h4>
          <p className="mt-0.5 whitespace-pre-wrap break-words leading-relaxed text-zinc-700 dark:text-zinc-300">{p.body}</p>
          <p className="mt-1.5 text-xs"><AuthorMark proposal={p} /></p>
        </>
      )
    }
  }
}

function FormButtons({ busy, label, disabled, onCancel, variant = 'success' }: {
  busy: boolean
  label: string
  disabled?: boolean
  onCancel(): void
  variant?: 'success' | 'danger'
}) {
  return (
    <div className="flex items-center justify-end gap-1.5">
      <Button size="sm" variant="ghost" disabled={busy} onClick={onCancel}>Cancel</Button>
      <Button size="sm" type="submit" variant={variant} disabled={busy || disabled}>
        {busy && <Spinner className="size-3" />}
        {label}
      </Button>
    </div>
  )
}

/** Title and text of a lesson; the text survives a remount in the drafts store. */
function LessonForm({
  thread,
  initial,
  submitLabel,
  busy,
  onSubmit,
  onCancel,
}: {
  thread: string
  initial: { title: string; body: string }
  submitLabel: string
  busy: boolean
  /** Resolves true once saved; false keeps the text for another try. */
  onSubmit(draft: { title: string; body: string }): Promise<boolean>
  onCancel(): void
}) {
  // A fresh form starts from the proposal; an unsent draft wins.
  const [title, setTitle, clearTitle] = useDraft(`lesson-title:${thread}`, initial.title)
  const [body, setBody, clearBody] = useDraft(`lesson-body:${thread}`, initial.body)
  const [problem, setProblem] = useState<string | null>(null)

  const cancel = () => {
    clearTitle()
    clearBody()
    onCancel()
  }

  return (
    <form
      className="space-y-2"
      onSubmit={(e) => {
        e.preventDefault()
        const error = lessonDraftError(title, body)
        setProblem(error)
        if (error) return
        void onSubmit({ title: title.trim(), body }).then((ok) => {
          if (ok) {
            clearTitle()
            clearBody()
          }
        })
      }}
    >
      <Heading>Lesson</Heading>
      <label className="block">
        <span className="sr-only">Title</span>
        <input
          autoFocus
          value={title}
          onChange={(e) => {
            setTitle(e.target.value)
            setProblem(null)
          }} placeholder="Title, one line" className={inputClass} />
      </label>
      <label className="block">
        <span className="sr-only">Text</span>
        <textarea
          rows={4}
          value={body}
          onChange={(e) => {
            setBody(e.target.value)
            setProblem(null)
          }} placeholder="What the agent should do next time" className={textareaClass} />
      </label>
      {problem && <InlineError message={problem} />}
      <FormButtons busy={busy} label={submitLabel} onCancel={cancel} />
    </form>
  )
}

function RejectForm({ thread, busy, onSubmit, onCancel }: { thread: string; busy: boolean; onSubmit(note: string): Promise<boolean>; onCancel(): void }) {
  const [note, setNote, clearNote] = useDraft(`lesson-note:${thread}`)
  return (
    <form
      className="space-y-2"
      onSubmit={(e) => {
        e.preventDefault()
        if (note.trim() === '') return
        void onSubmit(note).then((ok) => {
          if (ok) clearNote()
        })
      }}
    >
      <Heading>Reject the proposal</Heading>
      <textarea
        autoFocus
        rows={2}
        value={note}
        onChange={(e) => setNote(e.target.value)}
        placeholder="Why? The agent sees this note when it proposes again."
        className={textareaClass}
      />
      <FormButtons busy={busy} label="Reject" variant="danger" disabled={note.trim() === ''} onCancel={onCancel} />
    </form>
  )
}

/** "Write it yourself" (US5): a new lesson, or a repeat of an existing one; approved at once. */
function AuthorForm({
  thread,
  initial,
  lessons,
  busy,
  onSubmit,
  onCancel,
}: {
  thread: string
  initial: { title: string; body: string } | null
  lessons: Lesson[]
  busy: boolean
  onSubmit(body: AuthorLessonBody): Promise<boolean>
  onCancel(): void
}) {
  const [kind, setKind] = useState<'new' | 'repeat'>('new')
  const [picked, setPicked] = useState('')
  // The list can arrive or change after the form opens: fall back to its first lesson.
  const repeats = lessons.some((l) => l.id === picked) ? picked : lessons[0]?.id ?? ''

  const tab = (value: 'new' | 'repeat', label: string) => (
    <button
      type="button"
      role="tab"
      aria-selected={kind === value}
      onClick={() => setKind(value)}
      className={`rounded-md px-2.5 py-1 text-xs font-medium ${focusRing} ${
        kind === value
          ? 'bg-white text-zinc-900 shadow-sm ring-1 ring-zinc-200 dark:bg-zinc-800 dark:text-zinc-100 dark:ring-zinc-700'
          : 'text-zinc-600 hover:text-zinc-900 dark:text-zinc-400 dark:hover:text-zinc-100'
      }`}
    >
      {label}
    </button>
  )

  return (
    <div className="space-y-2">
      {lessons.length > 0 && (
        <div role="tablist" aria-label="Lesson kind" className="inline-flex gap-0.5 rounded-lg bg-zinc-100 p-0.5 dark:bg-zinc-900">
          {tab('new', 'New lesson')}
          {tab('repeat', 'Repeat of a lesson')}
        </div>
      )}
      {kind === 'new' || lessons.length === 0 ? (
        <LessonForm
          thread={thread}
          initial={initial ?? { title: '', body: '' }}
          submitLabel="Approve"
          busy={busy}
          onSubmit={(draft) => onSubmit(draft)}
          onCancel={onCancel}
        />
      ) : (
        <form
          className="space-y-2"
          onSubmit={(e) => {
            e.preventDefault()
            if (repeats !== '') void onSubmit({ repeats })
          }}
        >
          <Heading>This thread repeats</Heading>
          <select value={repeats} onChange={(e) => setPicked(e.target.value)} className={inputClass} aria-label="Lesson">
            {lessons.map((l) => (
              <option key={l.id} value={l.id}>
                {l.title} ({l.count})
              </option>
            ))}
          </select>
          <FormButtons busy={busy} label="Approve" disabled={repeats === ''} onCancel={onCancel} />
        </form>
      )}
    </div>
  )
}
