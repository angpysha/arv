import { useEffect, useRef, useState, type KeyboardEvent } from 'react'
import { useDraft } from '../state/drafts'
import { Button, InlineError, Kbd, Spinner } from './kit'

/** Platform-neutral label of the submit chord. */
export const submitChord = typeof navigator !== 'undefined' && /Mac|iPhone|iPad/.test(navigator.platform) ? '⌘' : 'Ctrl'

/** Shared textarea look of the thread forms. */
export const textareaClass =
  'block w-full resize-y rounded-md border-0 bg-white px-3 py-2 text-sm leading-relaxed text-zinc-900 shadow-sm ring-1 ring-inset ring-zinc-300 placeholder:text-zinc-400 focus:ring-2 focus:ring-inset focus:ring-indigo-500 focus:outline-none dark:bg-zinc-950 dark:text-zinc-100 dark:ring-zinc-700 dark:placeholder:text-zinc-500'

export interface ReplyFormProps {
  thread: string
  /** Rejects with ApiError: the text stays and the message is shown. */
  onSubmit(body: string): Promise<void>
  onCancel(): void
  autoFocus?: boolean
}

/** Reply box of a thread (FR-018). The text lives in the drafts store under `reply:<thread>`. */
export function ReplyForm({ thread, onSubmit, onCancel, autoFocus = true }: ReplyFormProps) {
  const [body, setBody, clearBody] = useDraft(`reply:${thread}`)
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState<string | null>(null)
  const ref = useRef<HTMLTextAreaElement>(null)

  useEffect(() => {
    if (autoFocus) ref.current?.focus()
  }, [autoFocus])

  const canSend = body.trim() !== '' && !busy

  const submit = async () => {
    if (!canSend) return
    setBusy(true)
    setError(null)
    try {
      await onSubmit(body)
      clearBody()
      onCancel()
    } catch (e) {
      setError(e instanceof Error ? e.message : String(e))
      setBusy(false)
    }
  }

  const onKeyDown = (e: KeyboardEvent<HTMLTextAreaElement>) => {
    if (e.key === 'Enter' && (e.metaKey || e.ctrlKey)) {
      e.preventDefault()
      void submit()
    } else if (e.key === 'Escape') {
      e.preventDefault()
      e.stopPropagation()
      // The draft is kept: reopening the reply box brings it back.
      onCancel()
    }
  }

  return (
    <form
      className="space-y-2"
      onSubmit={(e) => {
        e.preventDefault()
        void submit()
      }}
    >
      <textarea
        ref={ref}
        rows={3}
        value={body}
        onChange={(e) => setBody(e.target.value)}
        onKeyDown={onKeyDown}
        placeholder="Write a reply…"
        aria-label="Reply"
        className={textareaClass}
      />
      {error && <InlineError message={error} />}
      <div className="flex items-center gap-2">
        <span className="hidden text-[11px] text-zinc-400 sm:inline dark:text-zinc-500">
          <Kbd>{submitChord}</Kbd> <Kbd>Enter</Kbd> to send · <Kbd>Esc</Kbd> to close
        </span>
        <div className="ml-auto flex gap-2">
          <Button size="sm" variant="ghost" onClick={onCancel}>
            Cancel
          </Button>
          <Button size="sm" variant="primary" type="submit" disabled={!canSend}>
            {busy && <Spinner className="size-3" />}
            Reply
          </Button>
        </div>
      </div>
    </form>
  )
}
