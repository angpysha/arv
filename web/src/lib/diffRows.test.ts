import { describe, expect, it } from 'vitest'
import type { DiffFile, DiffLine } from '../api/types'
import {
  changeBlocks,
  collapsedByDefault,
  diffLineCount,
  fileAnchorId,
  filePlaceholder,
  hunkRange,
  lineSign,
  modeChange,
  preferredGutter,
  splitPath,
} from './diffRows'

const line = (kind: DiffLine['kind'], old_line: number | null, new_line: number | null): DiffLine => ({
  kind,
  old_line,
  new_line,
  text: 'x',
  no_newline_at_end: false,
})

function file(over: Partial<DiffFile> = {}): DiffFile {
  return {
    path: 'src/a.ts',
    old_path: null,
    status: 'modified',
    old_mode: '100644',
    new_mode: '100644',
    is_binary: false,
    is_too_large: false,
    added: 0,
    deleted: 0,
    hunks: [],
    ...over,
  }
}

describe('fileAnchorId', () => {
  it('keeps paths with backslashes, spaces and hashes distinct and id-safe', () => {
    expect(fileAnchorId('src\\a b.ts')).toBe('file-src%5Ca%20b.ts')
    expect(fileAnchorId('src/a#b')).not.toBe(fileAnchorId('src/a b'))
    expect(fileAnchorId('a/b')).not.toBe(fileAnchorId('a\\b'))
  })
})

describe('splitPath', () => {
  it('splits on the last / or \\ for display', () => {
    expect(splitPath('src/ui/App.tsx')).toEqual({ dir: 'src/ui/', base: 'App.tsx' })
    expect(splitPath('src\\ui\\App.tsx')).toEqual({ dir: 'src\\ui\\', base: 'App.tsx' })
    expect(splitPath('a/b\\c d.txt')).toEqual({ dir: 'a/b\\', base: 'c d.txt' })
    expect(splitPath('README')).toEqual({ dir: '', base: 'README' })
    expect(splitPath('weird/')).toEqual({ dir: '', base: 'weird/' })
  })
})

describe('sizes', () => {
  it('counts lines and collapses above 1500', () => {
    const hunk = (n: number) => ({ old_start: 1, old_count: n, new_start: 1, new_count: n, header: '', lines: Array.from({ length: n }, (_, i) => line('context', i + 1, i + 1)) })
    expect(diffLineCount(file({ hunks: [hunk(3), hunk(4)] }))).toBe(7)
    expect(collapsedByDefault(file({ hunks: [hunk(1500)] }))).toBe(false)
    expect(collapsedByDefault(file({ hunks: [hunk(1000), hunk(501)] }))).toBe(true)
  })
})

describe('hunkRange', () => {
  it('formats like git', () => {
    expect(hunkRange({ old_start: 3, old_count: 7, new_start: 3, new_count: 8, header: '', lines: [] })).toBe('@@ -3,7 +3,8 @@')
    expect(hunkRange({ old_start: 1, old_count: 1, new_start: 1, new_count: 1, header: '', lines: [] })).toBe('@@ -1 +1 @@')
    expect(hunkRange({ old_start: 0, old_count: 0, new_start: 1, new_count: 2, header: '', lines: [] })).toBe('@@ -0,0 +1,2 @@')
  })
})

describe('placeholders', () => {
  it('names each kind of file without lines', () => {
    expect(filePlaceholder(file({ is_binary: true }))).toBe('binary')
    expect(filePlaceholder(file({ is_too_large: true }))).toBe('too_large')
    expect(filePlaceholder(file({ status: 'renamed', old_path: 'b.ts' }))).toBe('renamed')
    expect(filePlaceholder(file({ new_mode: '100755' }))).toBe('mode_only')
    expect(filePlaceholder(file({ status: 'added', old_mode: null }))).toBe('empty')
    expect(modeChange(file({ new_mode: '100755' }))).toBe('100644 → 100755')
    expect(modeChange(file({ old_mode: null }))).toBeNull()
  })
})

describe('row helpers', () => {
  it('signs and preferred gutter', () => {
    expect(lineSign(line('added', null, 1))).toBe('+')
    expect(lineSign(line('deleted', 1, null))).toBe('−')
    expect(lineSign(line('context', 1, 1))).toBe(' ')
    expect(preferredGutter(line('deleted', 4, null))).toBe('old')
    expect(preferredGutter(line('context', 4, 5))).toBe('new')
  })

  it('change blocks are proportional and show every non-zero kind', () => {
    expect(changeBlocks(0, 0)).toEqual({ added: 0, deleted: 0, neutral: 5 })
    expect(changeBlocks(2, 1)).toEqual({ added: 2, deleted: 1, neutral: 2 })
    expect(changeBlocks(1000, 1)).toEqual({ added: 4, deleted: 1, neutral: 0 })
    expect(changeBlocks(1, 1000)).toEqual({ added: 1, deleted: 4, neutral: 0 })
    expect(changeBlocks(10, 0)).toEqual({ added: 5, deleted: 0, neutral: 0 })
  })
})
