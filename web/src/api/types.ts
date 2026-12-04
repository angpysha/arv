// Types of the daemon API (specs/003-daemon-api/contracts/rest-api.md, events.md).
// Keys are snake_case as on the wire; every key is always present, optional values are `null`.

export type ReviewStatus = 'open' | 'approved' | 'closed'
export type ReviewKind = 'code' | 'spec' | 'plan' | 'tasks'
export type Verdict = 'pending' | 'approved' | 'changes_requested'
export type ThreadType = 'blocking' | 'suggestion' | 'question' | 'nit'
export type ThreadStatus = 'open' | 'resolved'
export type Side = 'old' | 'new'
export type Author = 'human' | 'agent'
export type FileStatus = 'added' | 'modified' | 'deleted' | 'renamed'
export type LineKind = 'context' | 'added' | 'deleted'

/** Review id `r_<n>`. */
export type ReviewId = string
/** Thread id `t<n>`. */
export type ThreadId = string

export interface Review {
  id: ReviewId
  branch: string
  target_branch: string
  kind: ReviewKind
  feature: string | null
  status: ReviewStatus
  /** UtcTimestamp, e.g. `2026-11-17T10:21:03.123Z`. */
  created_at: string
}

export interface Round {
  number: number
  base_sha: string
  head_sha: string
  tree_hash: string
  summary: string
  verdict: Verdict
  verdict_note: string | null
  created_at: string
}

export interface Comment {
  id: number
  thread: ThreadId
  /** Latest round of the review at the time of writing. */
  round: number
  author: Author
  body: string
  created_at: string
}

export interface Thread {
  id: ThreadId
  review: ReviewId
  /** Round the thread was created on (immutable anchor). */
  round: number
  /** Opaque path string as in the diff (`/` or `\`, never normalized). */
  file: string
  side: Side
  line_start: number
  line_end: number
  type: ThreadType
  status: ThreadStatus
  is_lesson: boolean
  /** Ordered by id; the first one is the thread body. */
  comments: Comment[]
}

export interface ReviewState {
  review: Review
  /** Ascending by number. */
  rounds: Round[]
  /** Ascending by id; open and resolved. */
  threads: Thread[]
}

export interface LatestRound {
  number: number
  verdict: Verdict
  summary: string
  created_at: string
}

export interface ReviewSummary {
  review: Review
  latest_round: LatestRound
  open_threads: number
}

export interface ReviewList {
  reviews: ReviewSummary[]
}

export interface DiffLine {
  kind: LineKind
  old_line: number | null
  new_line: number | null
  /** Without `\n`; a CRLF line keeps its trailing `\r`. */
  text: string
  no_newline_at_end: boolean
}

export interface DiffHunk {
  old_start: number
  old_count: number
  new_start: number
  new_count: number
  header: string
  lines: DiffLine[]
}

export interface DiffFile {
  /** New-side path; for `deleted` the old one. */
  path: string
  /** Only for `renamed`. */
  old_path: string | null
  status: FileStatus
  old_mode: string | null
  new_mode: string | null
  is_binary: boolean
  is_too_large: boolean
  added: number
  deleted: number
  /** Empty for binary, too large, empty, mode-only and R100 files. */
  hunks: DiffHunk[]
}

export interface Diff {
  review: ReviewId
  /** `null` for a round diff (from the round's base), a round number for interdiff. */
  from: number | null
  to: number
  files: DiffFile[]
}

/** Error body of every response with status >= 400. */
export interface ErrorBody {
  error: { code: string; message: string }
}

export interface CreateThreadBody {
  round: number
  file: string
  side: Side
  line_start: number
  line_end: number
  type: ThreadType
  body: string
}

export interface PatchThreadBody {
  status?: ThreadStatus
  is_lesson?: boolean
}

/** Verdicts a human can set (`pending` is rejected by the daemon). */
export type SettableVerdict = Exclude<Verdict, 'pending'>

// SSE events (events.md). Hints to refetch, not state. Unknown types and keys are ignored.

export interface RoundCreatedEvent {
  type: 'round.created'
  data: { review: ReviewId; round: number }
}
export interface CommentCreatedEvent {
  type: 'comment.created'
  data: { review: ReviewId; thread: ThreadId; comment: number }
}
export interface VerdictChangedEvent {
  type: 'verdict.changed'
  data: { review: ReviewId; round: number; verdict: Verdict }
}
export interface ThreadUpdatedEvent {
  type: 'thread.updated'
  data: { review: ReviewId; thread: ThreadId; status: ThreadStatus; is_lesson: boolean }
}
export interface ReviewUpdatedEvent {
  type: 'review.updated'
  data: { review: ReviewId; status: ReviewStatus }
}

export type ApiEvent =
  | RoundCreatedEvent
  | CommentCreatedEvent
  | VerdictChangedEvent
  | ThreadUpdatedEvent
  | ReviewUpdatedEvent

export type ApiEventType = ApiEvent['type']

export const API_EVENT_TYPES: readonly ApiEventType[] = [
  'round.created',
  'comment.created',
  'verdict.changed',
  'thread.updated',
  'review.updated',
]

/** `GET /api/reviews/{id}/rounds/{n}/file?path=`: file text in that round's snapshot. */
export interface FileContent {
  review: string
  round: number
  path: string
  text: string
}
