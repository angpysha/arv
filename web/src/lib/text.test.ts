import { describe, it, expect } from 'vitest'
import { formatAbsolute, formatRelative, formatTime, pluralize, shortSha, splitCr } from './text'

describe('splitCr', () => {
  it('removes one trailing \\r', () => {
    expect(splitCr('abc\r')).toEqual({ text: 'abc', crlf: true })
  })
  it('removes exactly one of two', () => {
    expect(splitCr('a\r\r')).toEqual({ text: 'a\r', crlf: true })
  })
  it('keeps an inner \\r', () => {
    expect(splitCr('a\rb')).toEqual({ text: 'a\rb', crlf: false })
  })
  it('handles plain, empty and lone \\r', () => {
    expect(splitCr('\tx  ')).toEqual({ text: '\tx  ', crlf: false })
    expect(splitCr('')).toEqual({ text: '', crlf: false })
    expect(splitCr('\r')).toEqual({ text: '', crlf: true })
  })
})

describe('shortSha', () => {
  it('cuts to 7 by default', () => {
    expect(shortSha('9fceb02d0ae598e95dc970b74767f19372d61af8')).toBe('9fceb02')
    expect(shortSha('abc')).toBe('abc')
    expect(shortSha('9fceb02d0ae5', 10)).toBe('9fceb02d0a')
  })
})

describe('formatTime', () => {
  const now = Date.parse('2026-11-17T12:00:00.000Z')

  it('formats relative time', () => {
    expect(formatRelative('2026-11-17T11:59:30.000Z', now)).toBe('just now')
    expect(formatRelative('2026-11-17T11:57:00.000Z', now)).toBe('3m ago')
    expect(formatRelative('2026-11-17T07:00:00.000Z', now)).toBe('5h ago')
    expect(formatRelative('2026-11-15T12:00:00.000Z', now)).toBe('2d ago')
    expect(formatRelative('2026-09-01T12:00:00.000Z', now)).toBe('2026-09-01')
  })

  it('treats future times as just now', () => {
    expect(formatRelative('2026-11-17T12:05:00.000Z', now)).toBe('just now')
  })

  it('formats absolute UTC time independently of locale and time zone', () => {
    expect(formatAbsolute('2026-11-17T10:21:03.123Z')).toBe('2026-11-17 10:21:03 UTC')
    expect(formatAbsolute('2026-01-02T03:04:05.000Z')).toBe('2026-01-02 03:04:05 UTC')
  })

  it('returns invalid input as is', () => {
    expect(formatTime('nope', now)).toEqual({ relative: 'nope', absolute: 'nope' })
  })

  it('combines both', () => {
    expect(formatTime('2026-11-17T11:57:00.000Z', now)).toEqual({ relative: '3m ago', absolute: '2026-11-17 11:57:00 UTC' })
  })
})

describe('pluralize', () => {
  it('picks the form by count', () => {
    expect(pluralize(0, 'thread')).toBe('0 threads')
    expect(pluralize(1, 'thread')).toBe('1 thread')
    expect(pluralize(2, 'reply', 'replies')).toBe('2 replies')
  })
})
