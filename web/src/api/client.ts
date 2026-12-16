// Thin fetch client for the daemon REST API (specs/003-daemon-api/contracts/rest-api.md).
// Same origin, relative `/api/...` paths. Abort and network errors propagate unchanged.

import type {
  AuthorLessonBody,
  CreateThreadBody,
  Comment,
  Diff,
  FileContent,
  LessonList,
  PatchThreadBody,
  ReviewList,
  ReviewState,
  ReviewSummary,
  SettableVerdict,
  Thread,
} from './types'

/** Error response of the daemon: HTTP status plus `error.code` / `error.message`. */
export class ApiError extends Error {
  readonly status: number
  readonly code: string

  constructor(status: number, code: string, message: string) {
    super(message)
    this.name = 'ApiError'
    this.status = status
    this.code = code
  }
}

const enc = encodeURIComponent

async function toApiError(res: Response): Promise<ApiError> {
  let body: unknown = null
  try {
    body = await res.json()
  } catch {
    body = null
  }
  const error = (body as { error?: { code?: unknown; message?: unknown } } | null)?.error
  if (error && typeof error.code === 'string') {
    const message = typeof error.message === 'string' ? error.message : res.statusText
    return new ApiError(res.status, error.code, message)
  }
  return new ApiError(res.status, 'internal', res.statusText || `HTTP ${res.status}`)
}

async function request<T>(method: string, path: string, body?: unknown, signal?: AbortSignal): Promise<T> {
  const init: RequestInit = { method, signal, headers: { Accept: 'application/json' } }
  if (body !== undefined) {
    init.headers = { Accept: 'application/json', 'Content-Type': 'application/json' }
    init.body = JSON.stringify(body)
  }
  const res = await fetch(path, init)
  if (!res.ok) throw await toApiError(res)
  return (await res.json()) as T
}

/** `GET /api/reviews`, unwrapped from `{reviews}`; newest first. */
export async function listReviews(signal?: AbortSignal): Promise<ReviewSummary[]> {
  const list = await request<ReviewList>('GET', '/api/reviews', undefined, signal)
  return list.reviews
}

/** `GET /api/reviews/{id}`. */
export function getReview(id: string, signal?: AbortSignal): Promise<ReviewState> {
  return request<ReviewState>('GET', `/api/reviews/${enc(id)}`, undefined, signal)
}

/** `GET /api/reviews/{id}/rounds/{n}/diff` (round diff from its base). */
export function getRoundDiff(id: string, n: number, signal?: AbortSignal): Promise<Diff> {
  return request<Diff>('GET', `/api/reviews/${enc(id)}/rounds/${n}/diff`, undefined, signal)
}

/** `GET /api/reviews/{id}/rounds/{n}/file?path=` (file text of a round snapshot, for the preview). */
export function getRoundFile(id: string, n: number, path: string, signal?: AbortSignal): Promise<FileContent> {
  return request<FileContent>('GET', `/api/reviews/${enc(id)}/rounds/${n}/file?path=${enc(path)}`, undefined, signal)
}

/** `GET /api/reviews/{id}/diff?from=&to=` (interdiff). */
export function getInterdiff(id: string, from: number, to: number, signal?: AbortSignal): Promise<Diff> {
  return request<Diff>('GET', `/api/reviews/${enc(id)}/diff?from=${from}&to=${to}`, undefined, signal)
}

/** `POST /api/reviews/{id}/threads`; sends exactly the contract keys. */
export function createThread(id: string, body: CreateThreadBody): Promise<Thread> {
  const { round, file, side, line_start, line_end, type } = body
  return request<Thread>('POST', `/api/reviews/${enc(id)}/threads`, {
    round, file, side, line_start, line_end, type, body: body.body,
  })
}

/** `POST /api/threads/{t}/comments`. */
export function addComment(threadId: string, body: string): Promise<Comment> {
  return request<Comment>('POST', `/api/threads/${enc(threadId)}/comments`, { body })
}

/** `PATCH /api/threads/{t}`; only defined keys are sent (the daemon rejects `null`). */
export function patchThread(threadId: string, patch: PatchThreadBody): Promise<Thread> {
  const body: PatchThreadBody = {}
  if (patch.status !== undefined) body.status = patch.status
  if (patch.is_lesson !== undefined) body.is_lesson = patch.is_lesson
  return request<Thread>('PATCH', `/api/threads/${enc(threadId)}`, body)
}

/** `POST /api/reviews/{id}/rounds/{n}/verdict`; a blank note is sent as `null`. */
export function setVerdict(id: string, n: number, verdict: SettableVerdict, note: string | null): Promise<ReviewState> {
  const trimmed = note === null || note.trim() === '' ? null : note
  return request<ReviewState>('POST', `/api/reviews/${enc(id)}/rounds/${n}/verdict`, { verdict, note: trimmed })
}

// Lessons (specs/007-lessons/contracts/rest-api.md).

/** `GET /api/lessons`. */
export function getLessons(signal?: AbortSignal): Promise<LessonList> {
  return request<LessonList>('GET', '/api/lessons', undefined, signal)
}

/** `POST /api/threads/{t}/lesson/approve`: as proposed, or with the human's title and text (both or neither). */
export function approveLesson(threadId: string, edit?: { title: string; body: string }): Promise<Thread> {
  const body = edit ? { title: edit.title, body: edit.body } : {}
  return request<Thread>('POST', `/api/threads/${enc(threadId)}/lesson/approve`, body)
}

/** `POST /api/threads/{t}/lesson/reject` with a note for the agent. */
export function rejectLesson(threadId: string, note: string): Promise<Thread> {
  return request<Thread>('POST', `/api/threads/${enc(threadId)}/lesson/reject`, { note })
}

/** `POST /api/threads/{t}/lesson`: the human writes the lesson (or names the one it repeats); approved at once. */
export function authorLesson(threadId: string, lesson: AuthorLessonBody): Promise<Thread> {
  const body = 'repeats' in lesson ? { repeats: lesson.repeats } : { title: lesson.title, body: lesson.body }
  return request<Thread>('POST', `/api/threads/${enc(threadId)}/lesson`, body)
}
