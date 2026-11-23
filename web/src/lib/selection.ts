// Line and range selection in a diff hunk (R-SEL-1, FR-013, FR-015).

import type { DiffLine, Side } from '../api/types'
import type { View } from './route'

/** A clicked line number: hunk index within the file, line index within the hunk, gutter clicked. */
export interface LinePick {
  hunk: number
  index: number
  gutter: Side
}

export interface Selection {
  hunk: number
  side: Side
  line_start: number
  line_end: number
}

export type SelectionRejection =
  | 'different_hunk'
  | 'different_side'
  | 'no_line_number'
  | 'old_side_in_interdiff'

export type SelectionResult = Selection | { error: SelectionRejection }

/** The line number of `line` on `side`, or null when the line has none there. */
export function lineNumber(line: DiffLine, side: Side): number | null {
  return side === 'old' ? line.old_line : line.new_line
}

/**
 * Side a click on `gutter` selects: deleted → old, added → new, context → the clicked gutter.
 * Null when the line has no number on that side (defensive; malformed data).
 */
export function lineSide(line: DiffLine, gutter: Side): Side | null {
  const side: Side = line.kind === 'deleted' ? 'old' : line.kind === 'added' ? 'new' : gutter
  return lineNumber(line, side) === null ? null : side
}

/** Human-readable explanation of a rejection, for the hint next to the gutter. */
export function rejectionMessage(reason: SelectionRejection): string {
  switch (reason) {
    case 'different_hunk':
      return 'A range must stay within one hunk.'
    case 'different_side':
      return 'A range must stay on one side (old or new).'
    case 'no_line_number':
      return 'This line has no number on that side.'
    case 'old_side_in_interdiff':
      return 'The old side cannot be commented in an interdiff.'
  }
}

/**
 * Selects the range between `anchor` and `target` (a single line when they are equal) within one
 * hunk. `lines` are the lines of the anchor's hunk. The side comes from the anchor; the target must
 * be on the same side. Lines in between without a number on the side (deleted lines on `new`,
 * added lines on `old`) are skipped: the core counts lines of the side's file. The result is
 * ascending regardless of click order. In interdiff only the new side is commentable.
 */
export function selectRange(
  lines: readonly DiffLine[],
  anchor: LinePick,
  target: LinePick,
  mode: View['mode'],
): SelectionResult {
  const anchorLine = lines[anchor.index]
  if (!anchorLine) return { error: 'no_line_number' }
  const side = lineSide(anchorLine, anchor.gutter)
  if (side === null) return { error: 'no_line_number' }
  if (mode === 'interdiff' && side === 'old') return { error: 'old_side_in_interdiff' }
  if (target.hunk !== anchor.hunk) return { error: 'different_hunk' }

  const targetLine = lines[target.index]
  if (!targetLine) return { error: 'no_line_number' }
  const targetSide = lineSide(targetLine, target.gutter)
  if (targetSide === null) return { error: 'no_line_number' }
  if (targetSide !== side) return { error: 'different_side' }

  const a = lineNumber(anchorLine, side)!
  const b = lineNumber(targetLine, side)!
  return { hunk: anchor.hunk, side, line_start: Math.min(a, b), line_end: Math.max(a, b) }
}

/** True when `line` is inside `selection` on its side (for highlighting). */
export function isSelected(selection: Selection | null, hunk: number, line: DiffLine): boolean {
  if (!selection || selection.hunk !== hunk) return false
  const n = lineNumber(line, selection.side)
  return n !== null && n >= selection.line_start && n <= selection.line_end
}
