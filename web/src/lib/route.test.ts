import { describe, it, expect } from 'vitest'
import { formatRoute, isReviewId, parseRoute } from './route'

describe('parseRoute', () => {
  it('parses the list', () => {
    expect(parseRoute('/', '')).toEqual({ route: { kind: 'list' }, rewrite: false })
  })

  it('parses a review with the latest round', () => {
    expect(parseRoute('/reviews/r_12', '').route).toEqual({ kind: 'review', id: 'r_12', view: { mode: 'round', n: null } })
  })

  it('parses the lessons page, with or without a trailing slash', () => {
    expect(parseRoute('/lessons', '')).toEqual({ route: { kind: 'lessons' }, rewrite: false })
    expect(parseRoute('/lessons/', '?x=1')).toEqual({ route: { kind: 'lessons' }, rewrite: false })
  })

  it('tolerates a trailing slash', () => {
    expect(parseRoute('/reviews/r_1/', '').route.kind).toBe('review')
  })

  it('parses ?round with or without leading ?', () => {
    const view = { mode: 'round', n: 2 }
    expect(parseRoute('/reviews/r_1', '?round=2').route).toEqual({ kind: 'review', id: 'r_1', view })
    expect(parseRoute('/reviews/r_1', 'round=2').route).toEqual({ kind: 'review', id: 'r_1', view })
  })

  it('parses an interdiff', () => {
    expect(parseRoute('/reviews/r_1', '?from=1&to=3')).toEqual({
      route: { kind: 'review', id: 'r_1', view: { mode: 'interdiff', from: 1, to: 3 } },
      rewrite: false,
    })
  })

  it('normalizes from > to and asks for a rewrite', () => {
    expect(parseRoute('/reviews/r_1', '?from=3&to=1')).toEqual({
      route: { kind: 'review', id: 'r_1', view: { mode: 'interdiff', from: 1, to: 3 } },
      rewrite: true,
    })
  })

  it('keeps from = to (empty interdiff)', () => {
    expect(parseRoute('/reviews/r_1', '?from=2&to=2').route).toEqual({
      kind: 'review', id: 'r_1', view: { mode: 'interdiff', from: 2, to: 2 },
    })
  })

  it('lets from/to win over round and rewrites', () => {
    expect(parseRoute('/reviews/r_1', '?round=5&from=1&to=2')).toEqual({
      route: { kind: 'review', id: 'r_1', view: { mode: 'interdiff', from: 1, to: 2 } },
      rewrite: true,
    })
  })

  it.each([
    ['/reviews/r12', ''],
    ['/reviews/r_0', ''],
    ['/reviews/r_01', ''],
    ['/reviews/t3', ''],
    ['/reviews/', ''],
    ['/reviews', ''],
    ['/reviews/r_1/extra', ''],
    ['/other', ''],
    ['/lessons/x', ''],
    ['/Lessons', ''],
    ['/reviews/%E0%A4%A', ''],
    ['/reviews/r_1', '?round=0'],
    ['/reviews/r_1', '?round=01'],
    ['/reviews/r_1', '?round=abc'],
    ['/reviews/r_1', '?round='],
    ['/reviews/r_1', '?round=-1'],
    ['/reviews/r_1', '?round=1.5'],
    ['/reviews/r_1', '?round=1&round=2'],
    ['/reviews/r_1', '?from=1'],
    ['/reviews/r_1', '?to=2'],
    ['/reviews/r_1', '?from=0&to=2'],
    ['/reviews/r_1', '?from=x&to=2'],
    ['/reviews/r_1', '?from=1&to=2&to=3'],
    ['/reviews/r_1', '?round=x&from=1&to=2'],
  ])('%s%s → not_found', (path, search) => {
    expect(parseRoute(path, search)).toEqual({ route: { kind: 'not_found' }, rewrite: false })
  })

  it('ignores unknown query parameters', () => {
    expect(parseRoute('/reviews/r_1', '?foo=bar').route.kind).toBe('review')
  })
})

describe('isReviewId', () => {
  it('follows the strict 003 rule', () => {
    expect(isReviewId('r_1')).toBe(true)
    expect(isReviewId('r_120')).toBe(true)
    expect(isReviewId('r_0')).toBe(false)
    expect(isReviewId('r_01')).toBe(false)
    expect(isReviewId('r12')).toBe(false)
    expect(isReviewId('R_1')).toBe(false)
  })
})

describe('formatRoute', () => {
  it('formats every route kind', () => {
    expect(formatRoute({ kind: 'list' })).toBe('/')
    expect(formatRoute({ kind: 'not_found' })).toBe('/')
    expect(formatRoute({ kind: 'lessons' })).toBe('/lessons')
    expect(formatRoute({ kind: 'review', id: 'r_3', view: { mode: 'round', n: null } })).toBe('/reviews/r_3')
    expect(formatRoute({ kind: 'review', id: 'r_3', view: { mode: 'round', n: 2 } })).toBe('/reviews/r_3?round=2')
    expect(formatRoute({ kind: 'review', id: 'r_3', view: { mode: 'interdiff', from: 1, to: 2 } })).toBe('/reviews/r_3?from=1&to=2')
  })

  it.each(['/', '/lessons', '/reviews/r_7', '/reviews/r_7?round=4', '/reviews/r_7?from=2&to=5'])('round-trips %s', (url) => {
    const q = url.indexOf('?')
    const path = q < 0 ? url : url.slice(0, q)
    const search = q < 0 ? '' : url.slice(q)
    const parsed = parseRoute(path, search)
    expect(parsed.rewrite).toBe(false)
    expect(formatRoute(parsed.route)).toBe(url)
  })

  it('formats the rewrite target of a reversed interdiff', () => {
    expect(formatRoute(parseRoute('/reviews/r_1', '?from=4&to=2').route)).toBe('/reviews/r_1?from=2&to=4')
  })
})
