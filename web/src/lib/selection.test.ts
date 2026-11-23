import { describe, it, expect } from 'vitest'
import type { DiffLine } from '../api/types'
import { isSelected, lineSide, rejectionMessage, selectRange } from './selection'

const ctx = (o: number, n: number, text = 'x'): DiffLine => ({ kind: 'context', old_line: o, new_line: n, text, no_newline_at_end: false })
const del = (o: number): DiffLine => ({ kind: 'deleted', old_line: o, new_line: null, text: 'd', no_newline_at_end: false })
const add = (n: number, text = 'a'): DiffLine => ({ kind: 'added', old_line: null, new_line: n, text, no_newline_at_end: false })

// Hunk: 0 ctx(10,10) 1 del(11) 2 del(12) 3 add(11) 4 add(12, CRLF) 5 ctx(13,13)
const hunk: DiffLine[] = [ctx(10, 10), del(11), del(12), add(11), add(12, 'abc\r'), ctx(13, 13)]
const pick = (index: number, gutter: 'old' | 'new' = 'new', h = 0) => ({ hunk: h, index, gutter })

describe('lineSide', () => {
  it('maps kinds to sides', () => {
    expect(lineSide(del(3), 'new')).toBe('old')
    expect(lineSide(add(3), 'old')).toBe('new')
    expect(lineSide(ctx(3, 4), 'new')).toBe('new')
    expect(lineSide(ctx(3, 4), 'old')).toBe('old')
  })
  it('returns null for a missing number', () => {
    const broken: DiffLine = { kind: 'context', old_line: null, new_line: 5, text: '', no_newline_at_end: false }
    expect(lineSide(broken, 'old')).toBeNull()
  })
})

describe('selectRange', () => {
  it('selects a single line', () => {
    expect(selectRange(hunk, pick(3), pick(3), 'round')).toEqual({ hunk: 0, side: 'new', line_start: 11, line_end: 11 })
  })

  it('selects a context line on the old side via the old gutter', () => {
    expect(selectRange(hunk, pick(0, 'old'), pick(0, 'old'), 'round')).toEqual({ hunk: 0, side: 'old', line_start: 10, line_end: 10 })
  })

  it('skips deleted lines on the new side', () => {
    expect(selectRange(hunk, pick(0), pick(5), 'round')).toEqual({ hunk: 0, side: 'new', line_start: 10, line_end: 13 })
  })

  it('skips added lines on the old side', () => {
    expect(selectRange(hunk, pick(1, 'old'), pick(5, 'old'), 'round')).toEqual({ hunk: 0, side: 'old', line_start: 11, line_end: 13 })
  })

  it('normalizes a reversed range', () => {
    expect(selectRange(hunk, pick(4), pick(0), 'round')).toEqual({ hunk: 0, side: 'new', line_start: 10, line_end: 12 })
  })

  it('selects a deleted-only range', () => {
    expect(selectRange(hunk, pick(2, 'old'), pick(1, 'old'), 'round')).toEqual({ hunk: 0, side: 'old', line_start: 11, line_end: 12 })
  })

  it('rejects a range across hunks', () => {
    expect(selectRange(hunk, pick(0), pick(0, 'new', 1), 'round')).toEqual({ error: 'different_hunk' })
  })

  it('rejects a range across sides', () => {
    expect(selectRange(hunk, pick(3), pick(1, 'old'), 'round')).toEqual({ error: 'different_side' })
    expect(selectRange(hunk, pick(0, 'new'), pick(5, 'old'), 'round')).toEqual({ error: 'different_side' })
  })

  it('rejects the old side in interdiff, even for one line', () => {
    expect(selectRange(hunk, pick(1, 'old'), pick(1, 'old'), 'interdiff')).toEqual({ error: 'old_side_in_interdiff' })
    expect(selectRange(hunk, pick(0, 'old'), pick(0, 'old'), 'interdiff')).toEqual({ error: 'old_side_in_interdiff' })
  })

  it('allows the new side in interdiff', () => {
    expect(selectRange(hunk, pick(0), pick(4), 'interdiff')).toEqual({ hunk: 0, side: 'new', line_start: 10, line_end: 12 })
  })

  it('rejects out-of-range indices', () => {
    expect(selectRange(hunk, pick(99), pick(0), 'round')).toEqual({ error: 'no_line_number' })
    expect(selectRange(hunk, pick(0), pick(99), 'round')).toEqual({ error: 'no_line_number' })
  })

  it('has a message for each rejection', () => {
    for (const r of ['different_hunk', 'different_side', 'no_line_number', 'old_side_in_interdiff'] as const) {
      expect(rejectionMessage(r).length).toBeGreaterThan(0)
    }
  })
})

describe('isSelected', () => {
  const sel = { hunk: 0, side: 'new' as const, line_start: 10, line_end: 12 }
  it('highlights lines of the side within the range', () => {
    expect(hunk.map((l) => isSelected(sel, 0, l))).toEqual([true, false, false, true, true, false])
    expect(isSelected(sel, 1, hunk[0])).toBe(false)
    expect(isSelected(null, 0, hunk[0])).toBe(false)
  })
})
