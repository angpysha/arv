// Placing threads in the shown diff (R-PLACE-1, FR-016, FR-019, FR-020).

import type { Diff, DiffFile, Round, Side, Thread } from '../api/types'
import type { View } from './route'
import { compareThreadIds } from './threads'

/** Key of a line slot within a file: `"new:41"`, `"old:12"`. */
export type LineKey = `${Side}:${number}`

export function lineKey(side: Side, line: number): LineKey {
  return `${side}:${line}`
}

export interface Placement {
  /** File `path` → line slot → threads anchored at that slot's `line_end`, sorted by id. */
  byFile: Map<string, Map<LineKey, Thread[]>>
  /** Threads that have no place in this diff, sorted by id. */
  outside: Thread[]
  /** True when the thread was created on a round other than the shown one (`diff.to`). */
  fromOtherRound: (thread: Thread) => boolean
}

/** Every `side:line` number present in the hunks of a file. */
function presentLines(file: DiffFile): Set<LineKey> {
  const keys = new Set<LineKey>()
  for (const hunk of file.hunks) {
    for (const line of hunk.lines) {
      if (line.old_line !== null) keys.add(lineKey('old', line.old_line))
      if (line.new_line !== null) keys.add(lineKey('new', line.new_line))
    }
  }
  return keys
}

/**
 * Distributes threads over the diff. The shown round is `diff.to`; the diff is an interdiff when
 * `diff.from !== null`. A thread is placed in the file whose `path` equals `thread.file` (ordinal,
 * no separator normalization) at `line_end` on its side, if that number exists in some hunk.
 * - Round diff `n`: new side is placed by the new number for any round (marked when `round ≠ n`);
 *   old side of round `k ≠ n` only if rounds `k` and `n` share `base_sha` (else the old side is a
 *   different snapshot).
 * - Interdiff: new side by the new number; old side always outside.
 * Everything else goes to `outside`.
 */
export function placeThreads(diff: Diff, threads: readonly Thread[], rounds: readonly Round[]): Placement {
  const shown = diff.to
  const interdiff = diff.from !== null
  const baseOf = new Map(rounds.map((r) => [r.number, r.base_sha]))
  const filesByPath = new Map<string, Set<LineKey>>()
  for (const file of diff.files) filesByPath.set(file.path, presentLines(file))

  const byFile = new Map<string, Map<LineKey, Thread[]>>()
  const outside: Thread[] = []

  for (const thread of [...threads].sort((a, b) => compareThreadIds(a.id, b.id))) {
    const lines = filesByPath.get(thread.file)
    const key = lineKey(thread.side, thread.line_end)
    let placeable = lines !== undefined && lines.has(key)
    if (placeable && thread.side === 'old') {
      if (interdiff) placeable = false
      else if (thread.round !== shown) {
        const base = baseOf.get(thread.round)
        placeable = base !== undefined && base === baseOf.get(shown)
      }
    }
    if (!placeable) {
      outside.push(thread)
      continue
    }
    let slots = byFile.get(thread.file)
    if (!slots) byFile.set(thread.file, (slots = new Map()))
    const list = slots.get(key)
    if (list) list.push(thread)
    else slots.set(key, [thread])
  }

  return { byFile, outside, fromOtherRound: (t) => t.round !== shown }
}

export type CommentBlock = 'binary' | 'too_large' | 'no_hunks'

/** Whether lines of `file` can get new threads at all (FR-011). Checked: binary, too large, no hunks. */
export function canComment(file: DiffFile): { ok: true } | { ok: false; reason: CommentBlock } {
  if (file.is_binary) return { ok: false, reason: 'binary' }
  if (file.is_too_large) return { ok: false, reason: 'too_large' }
  if (file.hunks.length === 0) return { ok: false, reason: 'no_hunks' }
  return { ok: true }
}

/** Whether `side` is commentable in the view: in interdiff only the new side is (FR-015). */
export function canCommentSide(side: Side, mode: View['mode']): boolean {
  return side === 'new' || mode === 'round'
}

/** Explanation shown instead of a comment affordance. */
export function commentBlockMessage(reason: CommentBlock): string {
  switch (reason) {
    case 'binary':
      return 'Binary file: lines cannot be commented.'
    case 'too_large':
      return 'File is too large to show: lines cannot be commented.'
    case 'no_hunks':
      return 'No changed lines to comment on.'
  }
}
