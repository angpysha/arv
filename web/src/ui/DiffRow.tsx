import { memo, type KeyboardEvent, type MouseEvent } from 'react'
import type { DiffLine, Side } from '../api/types'
import { lineSign, preferredGutter } from '../lib/diffRows'
import type { LinePick } from '../lib/selection'
import { splitCr } from '../lib/text'
import { IconPlus } from './icons'

/** Picks a line number; `extend` = Shift held (range from the anchor). */
export type PickHandler = (pick: LinePick, extend: boolean) => void

export interface DiffRowProps {
  line: DiffLine
  hunk: number
  index: number
  /** Inside the current selection. */
  selected: boolean
  /** Inside the line range of a hovered/focused thread. */
  highlighted: boolean
  /** Inside the range of an open thread placed in this file (quiet marker). */
  covered: boolean
  /** Old / new gutter is a button (commentable on that side). */
  pickOld: boolean
  pickNew: boolean
  onPick: PickHandler
}

const rowTone = {
  added: {
    gutter: 'bg-emerald-100/60 text-emerald-800/60 dark:bg-emerald-500/15 dark:text-emerald-300/50',
    code: 'bg-emerald-50 dark:bg-emerald-500/[0.08]',
    sign: 'text-emerald-700 dark:text-emerald-400',
  },
  deleted: {
    gutter: 'bg-rose-100/60 text-rose-800/60 dark:bg-rose-500/15 dark:text-rose-300/50',
    code: 'bg-rose-50 dark:bg-rose-500/[0.08]',
    sign: 'text-rose-700 dark:text-rose-400',
  },
  context: {
    gutter: 'bg-white text-zinc-400 dark:bg-zinc-900 dark:text-zinc-500',
    code: 'bg-white dark:bg-zinc-900',
    sign: 'text-zinc-300 dark:text-zinc-600',
  },
} as const

const selectedGutter = 'bg-indigo-100 text-indigo-700 dark:bg-indigo-500/25 dark:text-indigo-200'
const selectedCode = 'bg-indigo-50 dark:bg-indigo-500/[0.14]'
const highlightGutter = 'bg-amber-100 text-amber-800 dark:bg-amber-400/20 dark:text-amber-200'
const highlightCode = 'bg-amber-50 dark:bg-amber-400/[0.09]'

function GutterCell({
  n,
  side,
  pickable,
  tone,
  accent,
  onPick,
  pick,
}: {
  n: number | null
  side: Side
  pickable: boolean
  tone: string
  accent: string
  onPick: PickHandler
  pick: LinePick
}) {
  const cell = `select-none border-r border-zinc-100 px-0 text-right align-top tabular-nums dark:border-zinc-800/70 ${tone} ${accent}`
  if (n === null) return <td className={cell} />
  if (!pickable) {
    return (
      <td className={cell}>
        <span className="block px-2">{n}</span>
      </td>
    )
  }
  const onKeyDown = (e: KeyboardEvent<HTMLButtonElement>) => {
    if (e.key === 'Enter') {
      // Handled here so Shift+Enter extends reliably (a key-synthesized click may lose shiftKey).
      e.preventDefault()
      onPick(pick, e.shiftKey)
    }
  }
  const onClick = (e: MouseEvent<HTMLButtonElement>) => onPick(pick, e.shiftKey)
  return (
    <td className={cell}>
      <button
        type="button"
        aria-label={`Comment on ${side} line ${n}`}
        title={`Comment on ${side} line ${n} · Shift+click to select a range`}
        onMouseDown={(e) => e.shiftKey && e.preventDefault()}
        onClick={onClick}
        onKeyDown={onKeyDown}
        className="block w-full cursor-pointer px-2 text-right hover:bg-indigo-500/10 hover:text-indigo-700 focus-visible:relative focus-visible:z-10 focus-visible:outline-2 focus-visible:-outline-offset-2 focus-visible:outline-indigo-500 dark:hover:text-indigo-300"
      >
        {n}
      </button>
    </td>
  )
}

/** One diff line: two gutters, sign, verbatim text (FR-009, FR-010). Memoized: rows are the bulk. */
export const DiffRow = memo(function DiffRow({ line, hunk, index, selected, highlighted, covered, pickOld, pickNew, onPick }: DiffRowProps) {
  const tone = rowTone[line.kind]
  const gutterTone = selected ? selectedGutter : highlighted ? highlightGutter : tone.gutter
  const codeTone = selected ? selectedCode : highlighted ? highlightCode : tone.code
  const accent = selected
    ? 'shadow-[inset_3px_0_0_var(--color-indigo-500)]'
    : highlighted
      ? 'shadow-[inset_3px_0_0_var(--color-amber-400)]'
      : covered
        ? 'shadow-[inset_3px_0_0_var(--color-indigo-200)] dark:shadow-[inset_3px_0_0_var(--color-indigo-800)]'
        : ''
  const { text, crlf } = splitCr(line.text)

  const plusGutter = preferredGutter(line)
  const plusEnabled = plusGutter === 'new' ? pickNew : pickOld
  const n = plusGutter === 'new' ? line.new_line : line.old_line

  return (
    <tr className="group/row">
      <GutterCell n={line.old_line} side="old" pickable={pickOld} tone={gutterTone} accent={accent} onPick={onPick} pick={{ hunk, index, gutter: 'old' }} />
      <GutterCell n={line.new_line} side="new" pickable={pickNew} tone={gutterTone} accent="" onPick={onPick} pick={{ hunk, index, gutter: 'new' }} />
      <td className={`relative select-none pl-2 pr-1 text-center align-top ${codeTone} ${tone.sign}`}>
        <span aria-hidden="true">{lineSign(line)}</span>
        <span className="sr-only">{line.kind === 'added' ? 'added' : line.kind === 'deleted' ? 'deleted' : ''}</span>
        {plusEnabled && n !== null && (
          // Mouse affordance like GitHub; keyboard users use the line-number buttons.
          <span
            aria-hidden="true"
            onMouseDown={(e) => e.shiftKey && e.preventDefault()}
            onClick={(e) => onPick({ hunk, index, gutter: plusGutter }, e.shiftKey)}
            className="absolute top-0.5 left-0.5 z-[1] grid size-4 scale-75 cursor-pointer place-items-center rounded bg-indigo-600 text-white opacity-0 shadow-sm transition group-hover/row:scale-100 group-hover/row:opacity-100 hover:bg-indigo-500"
          >
            <IconPlus size={11} strokeWidth={3} />
          </span>
        )}
      </td>
      <td className={`w-full py-0 pr-6 pl-1 align-top whitespace-pre text-zinc-800 [tab-size:4] dark:text-zinc-200 ${codeTone}`}>
        {text}
        {crlf && (
          <span
            title="This line ends with CRLF (\r\n)"
            className="ml-2 inline-block rounded bg-zinc-200/80 px-1 align-[1px] font-sans text-[9px] leading-[14px] font-semibold tracking-wide text-zinc-500 select-none dark:bg-zinc-700/70 dark:text-zinc-400"
          >
            CRLF
          </span>
        )}
        {line.no_newline_at_end && (
          <span
            title="No newline at end of file"
            className="ml-2 inline-flex items-center gap-1 rounded bg-rose-100/70 px-1 align-[1px] font-sans text-[9px] leading-[14px] font-medium text-rose-700/80 select-none dark:bg-rose-500/15 dark:text-rose-300/80"
          >
            <span aria-hidden="true">⊘</span>no newline at end of file
          </span>
        )}
      </td>
    </tr>
  )
})
