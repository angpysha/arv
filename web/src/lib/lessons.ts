// What the lesson block of a thread card shows (specs/007-lessons/spec.md FR-022, data-model.md "Derived states").

import type { LessonProposal, ReviewStatus, Thread } from '../api/types'

export type LessonBlock =
  /** Not a lesson, or nothing to show: no block. */
  | { state: 'none' }
  /** Marked and waiting for the agent's proposal; the human can write it instead. */
  | { state: 'waiting' }
  /** A proposal waits for the human's decision. */
  | { state: 'proposed'; proposal: LessonProposal }
  /** Approved: linked to its lesson. Shown even if the mark was removed later (the lesson stays). */
  | { state: 'approved'; proposal: LessonProposal }
  /** The last proposal was rejected; marked, so the agent is asked again (with the note). */
  | { state: 'rejected'; proposal: LessonProposal }
  /** The mark was removed while a proposal was pending. */
  | { state: 'withdrawn'; proposal: LessonProposal }

/**
 * Derives the block from the thread's current proposal (`Thread.lesson`), its mark and the review status.
 * A closed review asks for nothing, so a marked thread without a decision shows no block there.
 */
export function lessonBlock(thread: Pick<Thread, 'is_lesson' | 'lesson'>, reviewStatus: ReviewStatus): LessonBlock {
  const p = thread.lesson
  if (p?.status === 'approved') return { state: 'approved', proposal: p }
  if (p?.status === 'pending') return { state: 'proposed', proposal: p }
  if (!thread.is_lesson) {
    return p?.status === 'withdrawn' ? { state: 'withdrawn', proposal: p } : { state: 'none' }
  }
  if (reviewStatus === 'closed') return { state: 'none' }
  if (p?.status === 'rejected') return { state: 'rejected', proposal: p }
  return { state: 'waiting' }
}

/** Whether the human can act on the block: approve, edit, reject or write the lesson. */
export function canDecide(block: LessonBlock, reviewStatus: ReviewStatus): boolean {
  return reviewStatus !== 'closed' && (block.state === 'proposed' || block.state === 'waiting' || block.state === 'rejected')
}

/** Lesson id the block links to: the approved lesson, or the lesson a repeat names. */
export function linkedLesson(block: LessonBlock): string | null {
  if (block.state === 'none' || block.state === 'waiting') return null
  return block.proposal.lesson ?? block.proposal.repeats
}

/**
 * Blank and multi-line checks of the human's title and text before sending; length limits are left to
 * the daemon, whose message is shown as is.
 */
export function lessonDraftError(title: string, body: string): string | null {
  const t = title.trim()
  if (t === '') return 'Give the lesson a title.'
  if (/[\r\n]/.test(t)) return 'The title must be one line.'
  if (body.trim() === '') return 'Write the text of the lesson.'
  return null
}
