import { useEffect, useRef, useState, type KeyboardEvent } from 'react'
import type { Side, ThreadType } from '../api/types'
import { useDraft } from '../state/drafts'
import { threadTypeMeta, threadTypes } from './badges'
import { Button, InlineError, Kbd, Spinner, focusRing } from './kit'
import type { NewThreadInput } from './ReviewPage'
import { submitChord, textareaClass } from './ReplyForm'

export interface NewThreadFormProps {
  file: string
  side: Side
  line_start: number
  line_end: number
  /** Rejects with ApiError: the text stays and the message is shown. */
  onCreateThread(input: NewThreadInput): Promise<void>
  onClose(): void
}

/** Draft key of a new thread (data-model.md `Draft.key`). */
export function newThreadDraftKey(file: string, side: Side, start: number, end: number): string {
  return `new:${file}:${side}:${start}-${end}`
}

/** Form for a new thread on the selected range, shown under its last line (FR-013, FR-014). */
export function NewThreadForm({ file, side, line_start, line_end, onCreateThread, onClose }: NewThreadFormProps) {
  const [body, setBody, clearBody] = useDraft(newThreadDraftKey(file, side, line_start, line_end))
  const [type, setType] = useState<ThreadType>('suggestion')
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState<string | null>(null)
  const ref = useRef<HTMLTextAreaElement>(null)

  useEffect(() => {
    ref.current?.focus({ preventScroll: true })
    ref.current?.scrollIntoView({ block: 'nearest' })
  }, [])

  const canSend = body.trim() !== '' && !busy

  const submit = async () => {
    if (!canSend) return
    setBusy(true)
    setError(null)
    try {
      await onCreateThread({ file, side, line_start, line_end, type, body })
      clearBody()
      onClose()
    } catch (e) {
      setError(e instanceof Error ? e.message : String(e))
      setBusy(false)
    }
  }

  const cancel = () => {
    if (body.trim() !== '' && !window.confirm('Discard this comment?')) return
    clearBody()
    onClose()
  }

  const onKeyDown = (e: KeyboardEvent<HTMLElement>) => {
    if (e.key === 'Enter' && (e.metaKey || e.ctrlKey)) {
      e.preventDefault()
      void submit()
    } else if (e.key === 'Escape') {
      e.preventDefault()
      e.stopPropagation()
      cancel()
    }
  }

  const lines = line_start === line_end ? `line ${line_start}` : `lines ${line_start}–${line_end}`

  return (
    <form
      aria-label={`New thread on ${lines} (${side})`}
      onKeyDown={onKeyDown}
      onSubmit={(e) => {
        e.preventDefault()
        void submit()
      }}
      className="overflow-hidden rounded-lg border border-indigo-200 bg-white font-sans shadow-md shadow-indigo-500/5 dark:border-indigo-500/30 dark:bg-zinc-900"
    >
      <div className="flex flex-wrap items-center gap-x-3 gap-y-2 border-b border-zinc-100 bg-indigo-50/50 px-3 py-2 dark:border-zinc-800 dark:bg-indigo-500/5">
        <span className="text-xs font-medium text-zinc-700 dark:text-zinc-300">
          Comment on {lines} <span className="text-zinc-400 dark:text-zinc-500">({side})</span>
        </span>
        <div role="group" aria-label="Thread type" className="ml-auto inline-flex rounded-md bg-zinc-100 p-0.5 dark:bg-zinc-800">
          {threadTypes.map((t) => {
            const m = threadTypeMeta[t]
            const active = t === type
            return (
              <button
                key={t}
                type="button"
                aria-pressed={active}
                title={m.hint}
                onClick={() => setType(t)}
                className={`inline-flex items-center gap-1 rounded px-2 py-1 text-xs font-medium transition-colors ${focusRing} ${
                  active
                    ? `shadow-sm ring-1 ring-inset ${m.className}`
                    : 'text-zinc-500 hover:text-zinc-800 dark:text-zinc-400 dark:hover:text-zinc-100'
                }`}
              >
                {m.icon(12)}
                {m.label}
              </button>
            )
          })}
        </div>
      </div>
      <div className="space-y-2 p-3">
        <textarea
          ref={ref}
          rows={4}
          value={body}
          onChange={(e) => setBody(e.target.value)}
          placeholder={`${threadTypeMeta[type].label}: ${threadTypeMeta[type].hint.toLowerCase()}…`}
          aria-label="Comment"
          className={textareaClass}
        />
        {error && <InlineError message={error} />}
        <div className="flex items-center gap-2">
          <span className="hidden text-[11px] text-zinc-400 sm:inline dark:text-zinc-500">
            <Kbd>{submitChord}</Kbd> <Kbd>Enter</Kbd> to submit · <Kbd>Esc</Kbd> to cancel
          </span>
          <div className="ml-auto flex gap-2">
            <Button size="sm" variant="ghost" onClick={cancel}>
              Cancel
            </Button>
            <Button size="sm" variant="primary" type="submit" disabled={!canSend}>
              {busy && <Spinner className="size-3" />}
              Start thread
            </Button>
          </div>
        </div>
      </div>
    </form>
  )
}
