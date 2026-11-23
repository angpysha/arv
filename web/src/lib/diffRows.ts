// Pure helpers for rendering diff files: anchors, path display, sizes, hunk headers (R-PERF-1).

import type { DiffFile, DiffHunk, DiffLine, Side } from '../api/types'

/** Files with more diff lines than this are collapsed by default (R-PERF-1). */
export const COLLAPSE_THRESHOLD = 1500

/**
 * DOM id of a file section. The path is an opaque string (may contain `\`, `/`, spaces, `#`), so it
 * is percent-encoded as a whole; different paths always give different ids.
 */
export function fileAnchorId(path: string): string {
  return `file-${encodeURIComponent(path)}`
}

/**
 * Splits a path for display only: directory prefix (with its trailing separator) and basename.
 * Both `/` and `\` count as separators; the path itself is never normalized.
 */
export function splitPath(path: string): { dir: string; base: string } {
  const i = Math.max(path.lastIndexOf('/'), path.lastIndexOf('\\'))
  if (i < 0 || i === path.length - 1) return { dir: '', base: path }
  return { dir: path.slice(0, i + 1), base: path.slice(i + 1) }
}

/** Number of diff lines over all hunks of a file. */
export function diffLineCount(file: DiffFile): number {
  let n = 0
  for (const hunk of file.hunks) n += hunk.lines.length
  return n
}

/** True when the file is collapsed by default (no explicit choice yet). */
export function collapsedByDefault(file: DiffFile): boolean {
  return diffLineCount(file) > COLLAPSE_THRESHOLD
}

/** `@@ -a,b +c,d @@` as in git (the count is omitted when it is 1). */
export function hunkRange(hunk: DiffHunk): string {
  const part = (start: number, count: number) => (count === 1 ? `${start}` : `${start},${count}`)
  return `@@ -${part(hunk.old_start, hunk.old_count)} +${part(hunk.new_start, hunk.new_count)} @@`
}

/** Mode change `100644 → 100755`, or null when the modes are equal or unknown. */
export function modeChange(file: DiffFile): string | null {
  if (file.old_mode === null || file.new_mode === null || file.old_mode === file.new_mode) return null
  return `${file.old_mode} → ${file.new_mode}`
}

/** Why a file has no lines to show, or null when it has hunks. */
export type FilePlaceholder = 'binary' | 'too_large' | 'renamed' | 'mode_only' | 'empty'

export function filePlaceholder(file: DiffFile): FilePlaceholder | null {
  if (file.is_binary) return 'binary'
  if (file.is_too_large) return 'too_large'
  if (file.hunks.length > 0) return null
  if (file.status === 'renamed') return 'renamed'
  if (modeChange(file) !== null) return 'mode_only'
  return 'empty'
}

/** Sign shown in the sign column: never colour alone (FR-009). */
export function lineSign(line: DiffLine): '+' | '−' | ' ' {
  return line.kind === 'added' ? '+' : line.kind === 'deleted' ? '−' : ' '
}

/** Gutter preferred by a click on the row body: the new number if the line has one, else old. */
export function preferredGutter(line: DiffLine): Side {
  return line.new_line !== null ? 'new' : 'old'
}

/**
 * Five-block change bar like `+++−−`: counts of added, deleted and neutral blocks, proportional to
 * `added`/`deleted` (each non-zero kind gets at least one block).
 */
export function changeBlocks(added: number, deleted: number, blocks = 5): { added: number; deleted: number; neutral: number } {
  const total = added + deleted
  if (total === 0) return { added: 0, deleted: 0, neutral: blocks }
  const filled = Math.min(blocks, total)
  let a = Math.round((added / total) * filled)
  if (added > 0 && a === 0) a = 1
  if (deleted > 0 && a === filled) a = filled - 1
  return { added: a, deleted: filled - a, neutral: blocks - filled }
}
