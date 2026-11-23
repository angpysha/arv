// CONTRACT STUB (replaced by wave B, T018). Keep the exported names and props.
import type { Thread, ThreadStatus } from '../api/types'

/** Write operations on a thread; each rejects with ApiError (message shown, input kept). */
export interface ThreadActions {
  reply(thread: string, body: string): Promise<void>
  setStatus(thread: string, status: ThreadStatus): Promise<void>
  setLesson(thread: string, isLesson: boolean): Promise<void>
}

export interface ThreadCardProps {
  thread: Thread
  /** Round shown on screen; a thread from another round gets a "from round N" mark. */
  shownRound: number
  readOnly: boolean
  actions: ThreadActions
  /** Hover/expand callback for highlighting the thread's line range in the diff. */
  onHighlight?: (on: boolean) => void
}

export function ThreadCard({ thread }: ThreadCardProps) {
  return <div>{thread.id}</div>
}
