import { describe, it, expect } from 'vitest'
import type { Diff, DiffFile, DiffLine, Round, Side, Thread } from '../api/types'
import { canComment, canCommentSide, commentBlockMessage, placeThreads } from './placement'

const ctx = (o: number, n: number): DiffLine => ({ kind: 'context', old_line: o, new_line: n, text: 'x', no_newline_at_end: false })
const del = (o: number): DiffLine => ({ kind: 'deleted', old_line: o, new_line: null, text: 'd', no_newline_at_end: false })
const add = (n: number): DiffLine => ({ kind: 'added', old_line: null, new_line: n, text: 'abc\r', no_newline_at_end: false })

function file(path: string, lines: DiffLine[], extra: Partial<DiffFile> = {}): DiffFile {
  return {
    path, old_path: null, status: 'modified', old_mode: '100644', new_mode: '100644',
    is_binary: false, is_too_large: false, added: 1, deleted: 1,
    hunks: lines.length ? [{ old_start: 10, old_count: 3, new_start: 10, new_count: 3, header: '', lines }] : [],
    ...extra,
  }
}

const WIN = 'src\\Auth\\X.cs'
const POSIX = 'src/Auth/X.cs'
// old 10,11,12(ctx) ; new 10,11(added),12(ctx)
const winFile = file(WIN, [ctx(10, 10), del(11), add(11), ctx(12, 12)])
const posixFile = file(POSIX, [ctx(1, 1), add(2)])

function thread(id: string, f: string, side: Side, line_end: number, round = 2, extra: Partial<Thread> = {}): Thread {
  return {
    id, review: 'r_1', round, file: f, side, line_start: line_end, line_end,
    type: 'suggestion', status: 'open', is_lesson: false, lesson: null, comments: [], ...extra,
  }
}

function round(number: number, base_sha: string): Round {
  return { number, base_sha, head_sha: `h${number}`, tree_hash: `t${number}`, summary: '', verdict: 'pending', verdict_note: null, created_at: '2026-11-17T10:00:00.000Z' }
}

const roundDiff = (to: number, files: DiffFile[]): Diff => ({ review: 'r_1', from: null, to, files })
const interdiff = (from: number, to: number, files: DiffFile[]): Diff => ({ review: 'r_1', from, to, files })
const ids = (ts: Thread[] | undefined) => (ts ?? []).map((t) => t.id)

describe('placeThreads, round view', () => {
  const rounds = [round(1, 'b1'), round(2, 'b1'), round(3, 'b3')]

  it('places by line_end on its side, with Windows paths as-is', () => {
    const t = thread('t1', WIN, 'new', 11, 2, { line_start: 10 })
    const p = placeThreads(roundDiff(2, [winFile, posixFile]), [t], rounds)
    expect(ids(p.byFile.get(WIN)?.get('new:11'))).toEqual(['t1'])
    expect(p.outside).toEqual([])
    expect(p.fromOtherRound(t)).toBe(false)
  })

  it('does not normalize separators', () => {
    const p = placeThreads(roundDiff(2, [winFile]), [thread('t1', POSIX, 'new', 11)], rounds)
    expect(p.byFile.size).toBe(0)
    expect(ids(p.outside)).toEqual(['t1'])
    const q = placeThreads(roundDiff(2, [posixFile]), [thread('t2', 'src\\Auth\\X.cs', 'new', 2)], rounds)
    expect(ids(q.outside)).toEqual(['t2'])
  })

  it('places old-side threads of the shown round', () => {
    const p = placeThreads(roundDiff(2, [winFile]), [thread('t1', WIN, 'old', 11)], rounds)
    expect(ids(p.byFile.get(WIN)?.get('old:11'))).toEqual(['t1'])
  })

  it('places new-side threads from another round and marks them', () => {
    const t = thread('t1', WIN, 'new', 12, 1)
    const p = placeThreads(roundDiff(3, [winFile]), [t], rounds)
    expect(ids(p.byFile.get(WIN)?.get('new:12'))).toEqual(['t1'])
    expect(p.fromOtherRound(t)).toBe(true)
  })

  it('places old-side threads of another round only with the same base_sha', () => {
    const same = placeThreads(roundDiff(2, [winFile]), [thread('t1', WIN, 'old', 11, 1)], rounds)
    expect(ids(same.byFile.get(WIN)?.get('old:11'))).toEqual(['t1'])
    const other = placeThreads(roundDiff(3, [winFile]), [thread('t1', WIN, 'old', 11, 1)], rounds)
    expect(ids(other.outside)).toEqual(['t1'])
  })

  it('sends old-side threads of an unknown round outside', () => {
    const p = placeThreads(roundDiff(2, [winFile]), [thread('t1', WIN, 'old', 11, 9)], rounds)
    expect(ids(p.outside)).toEqual(['t1'])
  })

  it('sends threads beyond the hunks outside', () => {
    const p = placeThreads(roundDiff(2, [winFile]), [thread('t1', WIN, 'new', 40), thread('t2', WIN, 'old', 9)], rounds)
    expect(ids(p.outside)).toEqual(['t1', 't2'])
  })

  it('anchors at line_end, not line_start', () => {
    const p = placeThreads(roundDiff(2, [winFile]), [thread('t1', WIN, 'new', 40, 2, { line_start: 11 })], rounds)
    expect(ids(p.outside)).toEqual(['t1'])
  })

  it('does not place a new-side thread at a deleted line number', () => {
    // old 11 exists (deleted), but new 13 does not exist at all.
    const p = placeThreads(roundDiff(2, [winFile]), [thread('t1', WIN, 'new', 13)], rounds)
    expect(ids(p.outside)).toEqual(['t1'])
  })

  it('matches renamed files by the new path only (as the core does)', () => {
    const renamed = file('src/New.cs', [ctx(1, 1), add(2)], { status: 'renamed', old_path: 'src/Old.cs' })
    const p = placeThreads(roundDiff(2, [renamed]), [thread('t1', 'src/New.cs', 'old', 1), thread('t2', 'src/Old.cs', 'old', 1)], rounds)
    expect(ids(p.byFile.get('src/New.cs')?.get('old:1'))).toEqual(['t1'])
    expect(ids(p.outside)).toEqual(['t2'])
  })

  it('puts everything outside for an empty diff', () => {
    const p = placeThreads(roundDiff(2, []), [thread('t1', WIN, 'new', 1)], rounds)
    expect(p.byFile.size).toBe(0)
    expect(ids(p.outside)).toEqual(['t1'])
  })

  it('sorts threads numerically by id in slots and outside', () => {
    const ts = [thread('t10', WIN, 'new', 11), thread('t2', WIN, 'new', 11), thread('t11', WIN, 'new', 99), thread('t3', WIN, 'new', 99)]
    const p = placeThreads(roundDiff(2, [winFile]), ts, rounds)
    expect(ids(p.byFile.get(WIN)?.get('new:11'))).toEqual(['t2', 't10'])
    expect(ids(p.outside)).toEqual(['t3', 't11'])
  })

  it('keeps threads of different files and sides apart', () => {
    const p = placeThreads(roundDiff(2, [winFile, posixFile]), [thread('t1', WIN, 'new', 10), thread('t2', WIN, 'old', 10), thread('t3', POSIX, 'new', 2)], rounds)
    expect(ids(p.byFile.get(WIN)?.get('new:10'))).toEqual(['t1'])
    expect(ids(p.byFile.get(WIN)?.get('old:10'))).toEqual(['t2'])
    expect(ids(p.byFile.get(POSIX)?.get('new:2'))).toEqual(['t3'])
  })
})

describe('placeThreads, interdiff', () => {
  const rounds = [round(1, 'b1'), round(2, 'b1')]

  it('places new-side threads by the new number and marks other rounds', () => {
    const t1 = thread('t1', WIN, 'new', 11, 1)
    const t2 = thread('t2', WIN, 'new', 12, 2)
    const p = placeThreads(interdiff(1, 2, [winFile]), [t1, t2], rounds)
    expect(ids(p.byFile.get(WIN)?.get('new:11'))).toEqual(['t1'])
    expect(ids(p.byFile.get(WIN)?.get('new:12'))).toEqual(['t2'])
    expect(p.fromOtherRound(t1)).toBe(true)
    expect(p.fromOtherRound(t2)).toBe(false)
  })

  it('always sends old-side threads outside, even with the same base and round', () => {
    const p = placeThreads(interdiff(1, 2, [winFile]), [thread('t1', WIN, 'old', 11, 2), thread('t2', WIN, 'old', 11, 1)], rounds)
    expect(p.byFile.size).toBe(0)
    expect(ids(p.outside)).toEqual(['t1', 't2'])
  })
})

describe('canComment', () => {
  it('rejects binary, too large and hunk-less files, in that order', () => {
    expect(canComment(file('a.png', [], { is_binary: true, is_too_large: true }))).toEqual({ ok: false, reason: 'binary' })
    expect(canComment(file('big.txt', [], { is_too_large: true }))).toEqual({ ok: false, reason: 'too_large' })
    expect(canComment(file('mode.sh', []))).toEqual({ ok: false, reason: 'no_hunks' })
    expect(canComment(winFile)).toEqual({ ok: true })
  })

  it('allows the old side only in round view', () => {
    expect(canCommentSide('old', 'round')).toBe(true)
    expect(canCommentSide('new', 'round')).toBe(true)
    expect(canCommentSide('old', 'interdiff')).toBe(false)
    expect(canCommentSide('new', 'interdiff')).toBe(true)
  })

  it('explains each block', () => {
    for (const r of ['binary', 'too_large', 'no_hunks'] as const) expect(commentBlockMessage(r).length).toBeGreaterThan(0)
  })
})
