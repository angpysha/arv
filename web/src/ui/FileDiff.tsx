// CONTRACT STUB (replaced by wave B, T016–T018). Keep the exported names and props.
import type { DiffFile, Thread } from '../api/types'
import type { LineKey } from '../lib/placement'
import type { View } from '../lib/route'
import type { NewThreadInput } from './ReviewPage'
import type { ThreadActions } from './ThreadCard'

export type Commentable = { ok: true } | { ok: false; reason: string }

export interface FileDiffProps {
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

export function FileDiff({ file }: FileDiffProps) {
  return <section id={`file-${file.path}`}>{file.path}</section>
}
