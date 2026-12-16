import { describe, it, expect } from 'vitest'
import type { LessonProposal, LessonProposalStatus } from '../api/types'
import { canDecide, lessonBlock, lessonDraftError, linkedLesson } from './lessons'

function proposal(status: LessonProposalStatus, extra: Partial<LessonProposal> = {}): LessonProposal {
  return {
    kind: 'new', status, author: 'agent', round: 1, title: 'Compare strings ordinally', body: 'Pass Ordinal.',
    repeats: null, lesson: null, note: null, created_at: '2026-11-25T10:21:03.123Z', decided_at: null, ...extra,
  }
}

describe('lessonBlock', () => {
  it('shows nothing for an unmarked thread without proposals', () => {
    expect(lessonBlock({ is_lesson: false, lesson: null }, 'open')).toEqual({ state: 'none' })
  })

  it('waits for the agent on a marked thread without proposals', () => {
    expect(lessonBlock({ is_lesson: true, lesson: null }, 'open')).toEqual({ state: 'waiting' })
    expect(lessonBlock({ is_lesson: true, lesson: null }, 'approved')).toEqual({ state: 'waiting' })
  })

  it('asks nothing on a closed review', () => {
    expect(lessonBlock({ is_lesson: true, lesson: null }, 'closed')).toEqual({ state: 'none' })
    expect(lessonBlock({ is_lesson: true, lesson: proposal('rejected', { note: 'n' }) }, 'closed')).toEqual({ state: 'none' })
  })

  it('shows a pending proposal for a decision', () => {
    const p = proposal('pending')
    expect(lessonBlock({ is_lesson: true, lesson: p }, 'open')).toEqual({ state: 'proposed', proposal: p })
  })

  it('keeps an approved lesson even after the mark is removed or the review is closed', () => {
    const p = proposal('approved', { lesson: 'compare-strings-ordinally' })
    expect(lessonBlock({ is_lesson: true, lesson: p }, 'open')).toEqual({ state: 'approved', proposal: p })
    expect(lessonBlock({ is_lesson: false, lesson: p }, 'closed')).toEqual({ state: 'approved', proposal: p })
  })

  it('shows the rejection while the thread stays marked', () => {
    const p = proposal('rejected', { note: 'Too generic' })
    expect(lessonBlock({ is_lesson: true, lesson: p }, 'open')).toEqual({ state: 'rejected', proposal: p })
    expect(lessonBlock({ is_lesson: false, lesson: p }, 'open')).toEqual({ state: 'none' })
  })

  it('shows a withdrawn proposal of an unmarked thread, and waits again once it is marked', () => {
    const p = proposal('withdrawn')
    expect(lessonBlock({ is_lesson: false, lesson: p }, 'open')).toEqual({ state: 'withdrawn', proposal: p })
    expect(lessonBlock({ is_lesson: true, lesson: p }, 'open')).toEqual({ state: 'waiting' })
  })

  it('treats a superseded current proposal as nothing decided', () => {
    expect(lessonBlock({ is_lesson: true, lesson: proposal('superseded') }, 'open')).toEqual({ state: 'waiting' })
    expect(lessonBlock({ is_lesson: false, lesson: proposal('superseded') }, 'open')).toEqual({ state: 'none' })
  })
})

describe('canDecide', () => {
  it('allows a decision on waiting, proposed and rejected blocks of a review that is not closed', () => {
    expect(canDecide({ state: 'waiting' }, 'open')).toBe(true)
    expect(canDecide({ state: 'proposed', proposal: proposal('pending') }, 'approved')).toBe(true)
    expect(canDecide({ state: 'rejected', proposal: proposal('rejected') }, 'open')).toBe(true)
    expect(canDecide({ state: 'proposed', proposal: proposal('pending') }, 'closed')).toBe(false)
    expect(canDecide({ state: 'approved', proposal: proposal('approved') }, 'open')).toBe(false)
    expect(canDecide({ state: 'none' }, 'open')).toBe(false)
  })
})

describe('linkedLesson', () => {
  it('links the approved lesson, or the lesson a repeat names', () => {
    expect(linkedLesson({ state: 'approved', proposal: proposal('approved', { lesson: 'a' }) })).toBe('a')
    expect(linkedLesson({ state: 'proposed', proposal: proposal('pending', { kind: 'repeat', title: null, body: null, repeats: 'b' }) })).toBe('b')
    expect(linkedLesson({ state: 'proposed', proposal: proposal('pending') })).toBeNull()
    expect(linkedLesson({ state: 'waiting' })).toBeNull()
  })
})

describe('lessonDraftError', () => {
  it('accepts a one-line title and some text', () => {
    expect(lessonDraftError('  Compare strings ordinally ', 'Pass Ordinal.')).toBeNull()
  })

  it.each([
    ['', 'Text', 'Give the lesson a title.'],
    ['   ', 'Text', 'Give the lesson a title.'],
    ['Two\nlines', 'Text', 'The title must be one line.'],
    ['Title', '  \n ', 'Write the text of the lesson.'],
  ])('rejects %j / %j', (title, body, message) => {
    expect(lessonDraftError(title, body)).toBe(message)
  })
})
