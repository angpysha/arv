import { describe, it, expect, vi, afterEach } from 'vitest'
import type { Route } from './route'
import { createCoalescer, mergePlans, planRefetch } from './refetch'
import type { RefetchPlan } from './refetch'

const list: Route = { kind: 'list' }
const review = (id: string, n: number | null = null): Route => ({ kind: 'review', id, view: { mode: 'round', n } })
const inter: Route = { kind: 'review', id: 'r_1', view: { mode: 'interdiff', from: 1, to: 2 } }
const nothing = { list: false, state: false, lessons: false, diff: false }

const events = [
  { type: 'round.created', data: { review: 'r_1', round: 3 } },
  { type: 'comment.created', data: { review: 'r_1', thread: 't3', comment: 17 } },
  { type: 'verdict.changed', data: { review: 'r_1', round: 2, verdict: 'approved' } },
  { type: 'thread.updated', data: { review: 'r_1', thread: 't3', status: 'resolved', is_lesson: false } },
  { type: 'review.updated', data: { review: 'r_1', status: 'approved' } },
  { type: 'lesson.updated', data: { review: 'r_1', thread: 't3', status: 'pending' } },
]
const lessonsPage: Route = { kind: 'lessons' }

describe('planRefetch', () => {
  it.each(events)('list refetches on $type', (e) => {
    expect(planRefetch(e, list)).toEqual({ ...nothing, list: true })
  })

  it.each(events.slice(1, -1))('review refetches state on its own $type, never the diff', (e) => {
    expect(planRefetch(e, review('r_1', 2))).toEqual({ ...nothing, state: true })
    expect(planRefetch(e, inter)).toEqual({ ...nothing, state: true })
  })

  it('review refetches state and lessons on its own lesson.updated (repeat counts)', () => {
    expect(planRefetch(events[5], review('r_1', 2))).toEqual({ ...nothing, state: true, lessons: true })
  })

  it.each(events)('the lessons page refetches lessons on $type of any review', (e) => {
    expect(planRefetch(e, lessonsPage)).toEqual({ ...nothing, lessons: true })
    expect(planRefetch({ ...e, data: { ...e.data, review: 'r_9' } }, lessonsPage)).toEqual({ ...nothing, lessons: true })
  })

  it('the lessons page ignores unknown types and malformed data', () => {
    expect(planRefetch({ type: 'lesson.moved', data: { review: 'r_1' } }, lessonsPage)).toEqual(nothing)
    expect(planRefetch({ type: 'lesson.updated', data: null }, lessonsPage)).toEqual(nothing)
  })

  it.each(events)('review ignores other reviews ($type)', (e) => {
    expect(planRefetch(e, review('r_2'))).toEqual(nothing)
  })

  it('round.created on the open review refetches state and shows a notice, without switching', () => {
    expect(planRefetch(events[0], review('r_1'), [1, 2])).toEqual({ ...nothing, state: true, notice: { review: 'r_1', round: 3 } })
    expect(planRefetch(events[0], review('r_1'))).toEqual({ ...nothing, state: true, notice: { review: 'r_1', round: 3 } })
  })

  it('no notice for an already known round', () => {
    expect(planRefetch(events[0], review('r_1'), [1, 2, 3])).toEqual({ ...nothing, state: true })
  })

  it('ignores unknown types, ready, malformed data and the not_found screen', () => {
    expect(planRefetch({ type: 'thread.moved', data: { review: 'r_1' } }, list)).toEqual(nothing)
    expect(planRefetch({ type: 'ready', data: {} }, list)).toEqual(nothing)
    expect(planRefetch({ type: 'round.created', data: null }, list)).toEqual(nothing)
    expect(planRefetch({ type: 'round.created', data: 'r_1' }, list)).toEqual(nothing)
    expect(planRefetch({ type: 'round.created', data: { review: 1 } }, review('r_1'))).toEqual(nothing)
    expect(planRefetch(events[1], { kind: 'not_found' })).toEqual(nothing)
  })

  it('ignores unknown keys', () => {
    expect(planRefetch({ type: 'comment.created', data: { review: 'r_1', extra: true } }, review('r_1'))).toEqual({ ...nothing, state: true })
  })
})

describe('mergePlans', () => {
  it('ORs flags and keeps the newest notice', () => {
    const a: RefetchPlan = { ...nothing, state: true, notice: { review: 'r_1', round: 2 } }
    const b: RefetchPlan = { ...nothing, list: true, notice: { review: 'r_1', round: 3 } }
    expect(mergePlans(a, b)).toEqual({ list: true, state: true, lessons: false, diff: false, notice: { review: 'r_1', round: 3 } })
    expect(mergePlans(b, a).notice).toEqual({ review: 'r_1', round: 3 })
    expect(mergePlans(nothing, { ...nothing, lessons: true })).toEqual({ ...nothing, lessons: true })
    expect(mergePlans(a, nothing).notice).toEqual({ review: 'r_1', round: 2 })
    expect(mergePlans(nothing, nothing)).toEqual(nothing)
  })
})

describe('createCoalescer', () => {
  afterEach(() => {
    vi.useRealTimers()
  })

  it('merges a burst into one call with all items', () => {
    vi.useFakeTimers()
    const run = vi.fn()
    const c = createCoalescer<number>(150, run)
    c.push(1)
    vi.advanceTimersByTime(100)
    c.push(2)
    vi.advanceTimersByTime(100)
    c.push(3)
    expect(run).not.toHaveBeenCalled()
    vi.advanceTimersByTime(150)
    expect(run).toHaveBeenCalledTimes(1)
    expect(run).toHaveBeenCalledWith([1, 2, 3])
  })

  it('starts a new batch after firing', () => {
    vi.useFakeTimers()
    const run = vi.fn()
    const c = createCoalescer<string>(150, run)
    c.push('a')
    vi.advanceTimersByTime(150)
    c.push('b')
    vi.advanceTimersByTime(150)
    expect(run.mock.calls).toEqual([[['a']], [['b']]])
  })

  it('cancel drops the pending call', () => {
    vi.useFakeTimers()
    const run = vi.fn()
    const c = createCoalescer<number>(150, run)
    c.push(1)
    c.cancel()
    vi.advanceTimersByTime(1000)
    expect(run).not.toHaveBeenCalled()
    c.push(2)
    vi.advanceTimersByTime(150)
    expect(run).toHaveBeenCalledWith([2])
  })

  it('keeps a notice when a burst mixes round.created and comment.created', () => {
    vi.useFakeTimers()
    let merged: RefetchPlan | null = null
    const c = createCoalescer<RefetchPlan>(150, (batch) => {
      merged = batch.reduce(mergePlans)
    })
    c.push(planRefetch(events[0], review('r_1'), [1, 2]))
    c.push(planRefetch(events[1], review('r_1'), [1, 2]))
    vi.advanceTimersByTime(150)
    expect(merged).toEqual({ ...nothing, state: true, notice: { review: 'r_1', round: 3 } })
  })
})
