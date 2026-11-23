import { Fragment, memo, type CSSProperties, type ReactNode } from 'react'
import type { DiffFile, Side, Thread } from '../api/types'
import { hunkRange } from '../lib/diffRows'
import { lineKey, type LineKey } from '../lib/placement'
import { isSelected, lineNumber, type Selection } from '../lib/selection'
import { DiffRow, type PickHandler } from './DiffRow'
import { NewThreadForm } from './NewThreadForm'
import type { NewThreadInput } from './ReviewPage'
import { ThreadCard, type ThreadActions } from './ThreadCard'

export interface LineRange {
  side: Side
  start: number
  end: number
}

export interface DiffTableProps {
  file: DiffFile
  placed: Map<LineKey, Thread[]>
  shownRound: number
  readOnly: boolean
  actions: ThreadActions
  selection: Selection | null
  /** Line range of the hovered/focused thread. */
  highlight: LineRange | null
  /** `side:line` slots covered by open threads (quiet marker). */
  covered: Set<LineKey>
  /** Whether a gutter side is clickable (commentable file and side allowed in the view). */
  pickOld: boolean
  pickNew: boolean
  onPick: PickHandler
  /** Rejection hint shown under the clicked row. */
  hint: { hunk: number; index: number; message: string } | null
  /** Width of one line-number gutter, px. */
  gutterWidth: number
  onCreateThread(input: NewThreadInput): Promise<void>
  onCloseForm(): void
  onHighlight(thread: Thread, on: boolean): void
}

function inRange(range: LineRange | null, n: number | null): boolean {
  return range !== null && n !== null && n >= range.start && n <= range.end
}

/** Full-width row under a diff line (threads, form, hint). Content stays in view on horizontal scroll. */
function WideRow({ children, tone = '' }: { children: ReactNode; tone?: string }) {
  return (
    <tr>
      <td colSpan={4} className={`border-y border-zinc-100 p-0 dark:border-zinc-800 ${tone}`}>
        <div className="sticky left-0 w-[100cqw] py-2.5 pr-3 pl-3 font-sans text-sm sm:pl-[var(--diff-indent)]">
          <div className="max-w-3xl">{children}</div>
        </div>
      </td>
    </tr>
  )
}

const ThreadsRow = memo(function ThreadsRow({
  threads,
  shownRound,
  readOnly,
  actions,
  onHighlight,
}: {
  threads: Thread[]
  shownRound: number
  readOnly: boolean
  actions: ThreadActions
  onHighlight(thread: Thread, on: boolean): void
}) {
  return (
    <WideRow tone="bg-zinc-50/80 dark:bg-zinc-950/40">
      <div className="space-y-2.5">
        {threads.map((t) => (
          <ThreadCard
            key={t.id}
            thread={t}
            shownRound={shownRound}
            readOnly={readOnly}
            actions={actions}
            onHighlight={(on) => onHighlight(t, on)}
          />
        ))}
      </div>
    </WideRow>
  )
})

/** Hunks of one file as a unified table with threads and the new-thread form under their lines. */
export function DiffTable(props: DiffTableProps) {
  const { file, placed, selection, highlight, covered, pickOld, pickNew, onPick, hint, gutterWidth } = props
  const style = {
    '--diff-indent': `${gutterWidth * 2 + 12}px`,
  } as CSSProperties

  return (
    <div className="@container overflow-x-auto" style={style}>
      <table className="min-w-full border-collapse font-mono text-[12px] leading-5">
        <colgroup>
          <col style={{ width: gutterWidth }} />
          <col style={{ width: gutterWidth }} />
          <col style={{ width: 20 }} />
          <col />
        </colgroup>
        <tbody>
          {file.hunks.map((hunk, h) => (
            <Fragment key={h}>
              <tr>
                <td colSpan={2} className="border-y border-sky-100 bg-sky-50 select-none dark:border-sky-500/10 dark:bg-sky-500/[0.07]" />
                <td colSpan={2} className="border-y border-sky-100 bg-sky-50 py-1 pr-6 pl-3 whitespace-pre text-sky-800/70 dark:border-sky-500/10 dark:bg-sky-500/[0.07] dark:text-sky-300/70">
                  <span className="select-none">{hunkRange(hunk)}</span>
                  {hunk.header && <span className="ml-2 text-zinc-500 dark:text-zinc-400">{hunk.header}</span>}
                </td>
              </tr>
              {hunk.lines.map((line, i) => {
                const oldN = line.kind === 'added' ? null : line.old_line
                const newN = line.kind === 'deleted' ? null : line.new_line
                const oldThreads = oldN !== null ? placed.get(lineKey('old', oldN)) : undefined
                const newThreads = newN !== null ? placed.get(lineKey('new', newN)) : undefined
                const selected = isSelected(selection, h, line)
                const highlighted = highlight !== null && inRange(highlight, lineNumber(line, highlight.side))
                const isCovered =
                  covered.size > 0 &&
                  ((oldN !== null && covered.has(lineKey('old', oldN))) || (newN !== null && covered.has(lineKey('new', newN))))
                const formHere =
                  selection !== null && selection.hunk === h && lineNumber(line, selection.side) === selection.line_end
                const hintHere = hint !== null && hint.hunk === h && hint.index === i
                return (
                  <Fragment key={`${h}:${i}`}>
                    <DiffRow
                      line={line}
                      hunk={h}
                      index={i}
                      selected={selected}
                      highlighted={highlighted}
                      covered={isCovered}
                      pickOld={pickOld && oldN !== null}
                      pickNew={pickNew && newN !== null}
                      onPick={onPick}
                    />
                    {oldThreads && (
                      <ThreadsRow threads={oldThreads} shownRound={props.shownRound} readOnly={props.readOnly} actions={props.actions} onHighlight={props.onHighlight} />
                    )}
                    {newThreads && (
                      <ThreadsRow threads={newThreads} shownRound={props.shownRound} readOnly={props.readOnly} actions={props.actions} onHighlight={props.onHighlight} />
                    )}
                    {hintHere && (
                      <WideRow tone="bg-amber-50/80 dark:bg-amber-400/[0.06]">
                        <p role="status" className="text-xs text-amber-800 dark:text-amber-300">
                          {hint.message}
                        </p>
                      </WideRow>
                    )}
                    {formHere && selection && (
                      <WideRow tone="bg-indigo-50/40 dark:bg-indigo-500/[0.04]">
                        <NewThreadForm
                          key={`new:${file.path}:${selection.side}:${selection.line_start}-${selection.line_end}`}
                          file={file.path}
                          side={selection.side}
                          line_start={selection.line_start}
                          line_end={selection.line_end}
                          onCreateThread={props.onCreateThread}
                          onClose={props.onCloseForm}
                        />
                      </WideRow>
                    )}
                  </Fragment>
                )
              })}
            </Fragment>
          ))}
        </tbody>
      </table>
    </div>
  )
}
