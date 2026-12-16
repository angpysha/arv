import { describe, it, expect } from 'vitest'
import type { Thread, ThreadStatus, ThreadType } from '../api/types'
import { compareThreadIds, filterThreads, hasOpenBlocking, openBlockingCount, threadCounts } from './threads'

function thread(id: string, type: ThreadType, status: ThreadStatus, is_lesson = false): Thread {
  return { id, review: 'r_1', round: 1, file: 'src\\Auth\\X.cs', side: 'new', line_start: 1, line_end: 1, type, status, is_lesson, lesson: null, comments: [] }
}

const threads = [
  thread('t1', 'blocking', 'open'),
  thread('t2', 'blocking', 'resolved', true),
  thread('t3', 'nit', 'open', true),
  thread('t4', 'question', 'open'),
  thread('t5', 'suggestion', 'resolved'),
  thread('t6', 'blocking', 'open'),
]

describe('threadCounts', () => {
  it('counts open by type, resolved, lessons', () => {
    expect(threadCounts(threads)).toEqual({
      open: { blocking: 2, suggestion: 0, question: 1, nit: 1 },
      openTotal: 4,
      resolved: 2,
      lessons: 2,
      total: 6,
    })
  })
  it('handles no threads', () => {
    expect(threadCounts([]).openTotal).toBe(0)
  })
})

describe('filterThreads', () => {
  const ids = (ts: Thread[]) => ts.map((t) => t.id)
  it('filters by status, lesson or nothing', () => {
    expect(ids(filterThreads(threads, 'open'))).toEqual(['t1', 't3', 't4', 't6'])
    expect(ids(filterThreads(threads, 'resolved'))).toEqual(['t2', 't5'])
    expect(ids(filterThreads(threads, 'lessons'))).toEqual(['t2', 't3'])
    expect(ids(filterThreads(threads, 'all'))).toHaveLength(6)
  })
})

describe('blocking', () => {
  it('counts only open blocking threads', () => {
    expect(openBlockingCount(threads)).toBe(2)
    expect(hasOpenBlocking(threads)).toBe(true)
    expect(hasOpenBlocking([thread('t1', 'blocking', 'resolved'), thread('t2', 'nit', 'open')])).toBe(false)
  })
})

describe('compareThreadIds', () => {
  it('orders numerically', () => {
    expect(['t10', 't2', 't1'].sort(compareThreadIds)).toEqual(['t1', 't2', 't10'])
    expect(compareThreadIds('t3', 't3')).toBe(0)
  })
})
