import { useCallback, useEffect, useMemo, useRef, useState, type ReactNode } from 'react'
import type { DiffFile, Thread } from '../api/types'
import { COLLAPSE_THRESHOLD, diffLineCount, fileAnchorId, filePlaceholder, modeChange, splitPath, type FilePlaceholder } from '../lib/diffRows'
import { canCommentSide, lineKey, type LineKey } from '../lib/placement'
import type { View } from '../lib/route'
import { rejectionMessage, selectRange, type LinePick, type Selection } from '../lib/selection'
import { DiffTable, type LineRange } from './DiffTable'
import { isMarkdownPath } from '../lib/markdown'
import { MarkdownPreview } from './MarkdownPreview'
import { ChangeCounters, FileStatusIcon, FileTag } from './FileList'
import { IconChat, IconChevron, IconFile, IconFileBinary, IconLayers } from './icons'
import { Button, focusRing } from './kit'
import type { NewThreadInput } from './ReviewPage'
import type { ThreadActions } from './ThreadCard'

export type Commentable = { ok: true } | { ok: false; reason: string }

export interface FileDiffProps {
  /** Review id, for the markdown preview's file request. */
  review: string
  file: DiffFile
  /** Threads placed in this file: `"side:line"` (line_end) → threads, sorted by id. */
  placed: Map<LineKey, Thread[]>
  view: View
  /** Round on screen (round view n, or interdiff `to`): new threads anchor here; others get "from round N". */
  shownRound: number
  /** Whether lines of this file may get new threads, with the reason shown when not. */
  commentable: Commentable
  readOnly: boolean
  /** undefined = default (collapsed only when huge). */
  collapsed: boolean | undefined
  onToggle(collapsed: boolean): void
  /** Rejects with ApiError; the form keeps its text and shows the message. */
  onCreateThread(input: NewThreadInput): Promise<void>
  actions: ThreadActions
}

const HINT_MS = 2800

const placeholderText: Record<FilePlaceholder, { title: string; body: string }> = {
  binary: { title: 'Binary file not shown', body: 'Binary content cannot be displayed or commented on.' },
  too_large: { title: 'File is too large to display', body: 'The diff of this file exceeds the size limit. Lines cannot be commented on.' },
  renamed: { title: 'File renamed without changes', body: 'The content is identical; only the path changed.' },
  mode_only: { title: 'File mode changed', body: 'Only the file mode changed; the content is identical.' },
  empty: { title: 'Empty file', body: 'There are no lines to show.' },
}

/** One file of the diff: sticky header, placeholder or hunks with threads (FR-009–FR-016). */
export function FileDiff({ review, file, placed, view, shownRound, commentable, readOnly, collapsed, onToggle, onCreateThread, actions }: FileDiffProps) {
  const lineCount = useMemo(() => diffLineCount(file), [file])
  const isCollapsed = collapsed ?? lineCount > COLLAPSE_THRESHOLD
  const placeholder = filePlaceholder(file)
  // Markdown files can be read rendered; the text comes from the shown round's snapshot.
  const canPreview = isMarkdownPath(file.path) && file.status !== 'deleted' && !file.is_binary
  const [preview, setPreview] = useState(false)
  const showPreview = canPreview && preview

  const [selection, setSelection] = useState<Selection | null>(null)
  const [hint, setHint] = useState<{ hunk: number; index: number; message: string } | null>(null)
  const [highlight, setHighlight] = useState<LineRange | null>(null)

  const anchor = useRef<LinePick | null>(null)
  // A selection belongs to one view: switching round/interdiff drops it (a refetch of the same view keeps it).
  const viewKey = view.mode === 'interdiff' ? `i:${view.from}:${view.to}` : `r:${shownRound}`
  const [seenView, setSeenView] = useState(viewKey)
  if (seenView !== viewKey) {
    setSeenView(viewKey)
    setSelection(null)
    setHint(null)
    setHighlight(null)
    anchor.current = null
  }
  const hintTimer = useRef<number | undefined>(undefined)
  const latest = useRef({ file, mode: view.mode })
  latest.current = { file, mode: view.mode }

  useEffect(() => () => window.clearTimeout(hintTimer.current), [])

  const showHint = useCallback((pick: LinePick, message: string) => {
    window.clearTimeout(hintTimer.current)
    setHint({ hunk: pick.hunk, index: pick.index, message })
    hintTimer.current = window.setTimeout(() => setHint(null), HINT_MS)
  }, [])

  // Stable across renders (reads the latest file/mode from a ref), so memoized rows don't re-render.
  const onPick = useCallback(
    (pick: LinePick, extend: boolean) => {
      const { file: f, mode } = latest.current
      const from = extend && anchor.current ? anchor.current : pick
      const lines = f.hunks[from.hunk]?.lines
      if (!lines) return
      const result = selectRange(lines, from, pick, mode)
      if ('error' in result) {
        showHint(pick, rejectionMessage(result.error))
        return
      }
      window.clearTimeout(hintTimer.current)
      setHint(null)
      if (from === pick) anchor.current = pick
      setSelection(result)
    },
    [showHint],
  )

  const onCloseForm = useCallback(() => {
    setSelection(null)
    anchor.current = null
  }, [])

  const onHighlight = useCallback((t: Thread, on: boolean) => {
    setHighlight((cur) =>
      on
        ? { side: t.side, start: t.line_start, end: t.line_end }
        : cur && cur.side === t.side && cur.start === t.line_start && cur.end === t.line_end
          ? null
          : cur,
    )
  }, [])

  // Quiet marker over the ranges of open threads in this file.
  const covered = useMemo(() => {
    const keys = new Set<LineKey>()
    for (const threads of placed.values()) {
      for (const t of threads) {
        if (t.status !== 'open') continue
        for (let n = t.line_start; n <= t.line_end; n++) keys.add(lineKey(t.side, n))
      }
    }
    return keys
  }, [placed])

  const threadCount = useMemo(() => {
    let open = 0
    for (const threads of placed.values()) for (const t of threads) if (t.status === 'open') open++
    return open
  }, [placed])

  const gutterWidth = useMemo(() => {
    let max = 0
    for (const h of file.hunks) max = Math.max(max, h.old_start + h.old_count, h.new_start + h.new_count)
    return Math.max(2, String(max).length) * 7.5 + 18
  }, [file])

  const canPick = commentable.ok && !readOnly
  const pickOld = canPick && canCommentSide('old', view.mode)
  const pickNew = canPick && canCommentSide('new', view.mode)

  const estimated = isCollapsed || placeholder ? 52 : 52 + file.hunks.length * 28 + lineCount * 20

  return (
    <section
      id={fileAnchorId(file.path)}
      aria-label={file.path}
      className="scroll-mt-[calc(var(--sticky-top,3rem)+0.5rem)] rounded-xl border border-zinc-200 bg-white shadow-sm [content-visibility:auto] dark:border-zinc-800 dark:bg-zinc-900"
      style={{ containIntrinsicSize: `auto ${estimated}px` }}
    >
      <FileHeader
        file={file}
        collapsed={isCollapsed}
        onToggle={() => onToggle(!isCollapsed)}
        openThreads={threadCount}
        preview={canPreview ? { on: showPreview, set: (on: boolean) => { setPreview(on); if (on && isCollapsed) onToggle(false) } } : null}
        note={!commentable.ok && !placeholder ? commentable.reason : null}
      />

      {!isCollapsed && showPreview && <MarkdownPreview review={review} round={shownRound} path={file.path} />}

      {!isCollapsed && !showPreview &&
        (placeholder ? (
          <Placeholder icon={placeholder === 'binary' ? <IconFileBinary size={22} /> : placeholder === 'too_large' ? <IconLayers size={22} /> : <IconFile size={22} />}>
            <p className="font-medium text-zinc-700 dark:text-zinc-300">{placeholderText[placeholder].title}</p>
            <p className="mt-0.5 text-xs text-zinc-500 dark:text-zinc-400">
              {placeholder === 'mode_only' ? `Mode ${modeChange(file)}. ` : ''}
              {placeholder === 'renamed' && file.old_path !== null ? `${file.old_path} → ${file.path}. ` : ''}
              {placeholderText[placeholder].body}
            </p>
          </Placeholder>
        ) : (
          <div className="overflow-hidden rounded-b-xl">
            <DiffTable
              file={file}
              placed={placed}
              shownRound={shownRound}
              readOnly={readOnly}
              actions={actions}
              selection={commentable.ok ? selection : null}
              highlight={highlight}
              covered={covered}
              pickOld={pickOld}
              pickNew={pickNew}
              onPick={onPick}
              hint={hint}
              gutterWidth={gutterWidth}
              onCreateThread={onCreateThread}
              onCloseForm={onCloseForm}
              onHighlight={onHighlight}
            />
          </div>
        ))}

      {isCollapsed && collapsed === undefined && !placeholder && !showPreview && (
        <div className="flex flex-wrap items-center justify-center gap-3 border-t border-zinc-100 px-4 py-5 text-sm text-zinc-500 dark:border-zinc-800 dark:text-zinc-400">
          <span>Large diff: {lineCount} lines, collapsed by default.</span>
          <Button size="sm" onClick={() => onToggle(false)}>
            Show diff
          </Button>
        </div>
      )}
    </section>
  )
}

function Placeholder({ icon, children }: { icon: ReactNode; children: ReactNode }) {
  return (
    <div className="flex items-center gap-3 border-t border-zinc-100 px-5 py-6 text-sm dark:border-zinc-800">
      <span className="grid size-10 shrink-0 place-items-center rounded-lg bg-zinc-100 text-zinc-400 dark:bg-zinc-800 dark:text-zinc-500">{icon}</span>
      <div className="min-w-0">{children}</div>
    </div>
  )
}

function FileHeader({
  file,
  collapsed,
  onToggle,
  openThreads,
  preview,
  note,
}: {
  file: DiffFile
  collapsed: boolean
  onToggle(): void
  openThreads: number
  /** Diff/Preview switch for markdown files; null hides it. */
  preview: { on: boolean; set(on: boolean): void } | null
  note: string | null
}) {
  const { dir, base } = splitPath(file.path)
  const mode = modeChange(file)
  return (
    <header
      className={`sticky top-[var(--sticky-top,3rem)] z-10 flex min-w-0 flex-wrap items-center gap-x-2.5 gap-y-1 bg-white/95 px-3 py-2 backdrop-blur dark:bg-zinc-900/95 ${
        collapsed ? 'rounded-xl' : 'rounded-t-xl border-b border-zinc-200 dark:border-zinc-800'
      }`}
    >
      <button
        type="button"
        data-file-toggle
        aria-expanded={!collapsed}
        aria-label={`${collapsed ? 'Expand' : 'Collapse'} ${file.path}`}
        onClick={onToggle}
        className={`-ml-1 grid size-6 shrink-0 place-items-center rounded text-zinc-400 hover:bg-zinc-100 hover:text-zinc-700 dark:hover:bg-zinc-800 dark:hover:text-zinc-200 ${focusRing}`}
      >
        <IconChevron size={15} className={`transition-transform ${collapsed ? '' : 'rotate-90'}`} />
      </button>
      <FileStatusIcon status={file.status} />
      <h3 className="min-w-0 flex-1 basis-48 truncate font-mono text-[13px]" title={file.old_path !== null ? `${file.old_path} → ${file.path}` : file.path}>
        {file.old_path !== null && (
          <>
            <span className="text-zinc-400 line-through decoration-zinc-300 dark:text-zinc-500 dark:decoration-zinc-600">{file.old_path}</span>
            <span className="mx-1.5 text-zinc-400" aria-label="renamed to">→</span>
          </>
        )}
        <span className="text-zinc-500 dark:text-zinc-400">{dir}</span>
        <span className="font-semibold text-zinc-900 dark:text-zinc-100">{base}</span>
      </h3>
      <div className="flex shrink-0 items-center gap-2">
        {file.is_binary && <FileTag>binary</FileTag>}
        {file.is_too_large && <FileTag>too large</FileTag>}
        {mode && <FileTag title="File mode changed">{mode}</FileTag>}
        {openThreads > 0 && (
          <span
            title={`${openThreads} open thread${openThreads === 1 ? '' : 's'} in this view`}
            className="inline-flex items-center gap-1 rounded-full bg-indigo-50 px-1.5 py-px text-[11px] font-medium tabular-nums text-indigo-700 dark:bg-indigo-400/10 dark:text-indigo-300"
          >
            <IconChat size={11} />
            {openThreads}
          </span>
        )}
        <ChangeCounters added={file.added} deleted={file.deleted} bar />
        {preview && (
          <div role="group" aria-label={`View of ${file.path}`} className="inline-flex overflow-hidden rounded-md border border-zinc-200 text-[11px] font-medium dark:border-zinc-700">
            {(['Diff', 'Preview'] as const).map((label) => {
              const active = (label === 'Preview') === preview.on
              return (
                <button
                  key={label}
                  type="button"
                  aria-pressed={active}
                  onClick={() => preview.set(label === 'Preview')}
                  className={`px-2 py-0.5 ${focusRing} ${
                    active
                      ? 'bg-zinc-900 text-white dark:bg-zinc-100 dark:text-zinc-900'
                      : 'bg-white text-zinc-600 hover:bg-zinc-50 dark:bg-zinc-900 dark:text-zinc-300 dark:hover:bg-zinc-800'
                  }`}
                >
                  {label}
                </button>
              )
            })}
          </div>
        )}
      </div>
      {note && (
        <p className="w-full truncate pl-[3.25rem] text-[11px] text-zinc-500 dark:text-zinc-400" title={note}>
          {note}
        </p>
      )}
    </header>
  )
}
