// Screen addresses (specs/004-review-ui/contracts/ui-routes.md).

/** What the review screen shows: a round diff (`n: null` = latest round) or an interdiff. */
export type View =
  | { mode: 'round'; n: number | null }
  | { mode: 'interdiff'; from: number; to: number }

export type Route =
  | { kind: 'list' }
  | { kind: 'review'; id: string; view: View }
  | { kind: 'lessons' }
  | { kind: 'not_found' }

export interface ParsedRoute {
  route: Route
  /** The address is not canonical (e.g. `from > to`); replace it with `formatRoute(route)`. */
  rewrite: boolean
}

const REVIEW_ID = /^r_[1-9]\d*$/
const POSITIVE_INT = /^[1-9]\d*$/

/** True for a strict review id `r_<n>` (n >= 1, no leading zero), as the daemon parses it. */
export function isReviewId(id: string): boolean {
  return REVIEW_ID.test(id)
}

const notFound: ParsedRoute = { route: { kind: 'not_found' }, rewrite: false }

type Param = { ok: true; value: number | null } | { ok: false }

/** Reads a positive-integer query parameter: absent → null; repeated or malformed → not ok. */
function intParam(params: URLSearchParams, name: string): Param {
  const all = params.getAll(name)
  if (all.length === 0) return { ok: true, value: null }
  if (all.length > 1 || !POSITIVE_INT.test(all[0])) return { ok: false }
  const value = Number(all[0])
  return Number.isSafeInteger(value) ? { ok: true, value } : { ok: false }
}

/**
 * Parses `location.pathname` and `location.search` (with or without `?`) into a route.
 * `/` → list; `/lessons` → lessons (007); `/reviews/{id}` (optional trailing slash) → review; `?from&to` wins over `?round`
 * and is normalized to `from <= to`. Anything malformed → not_found.
 */
export function parseRoute(pathname: string, search: string): ParsedRoute {
  if (pathname === '/' || pathname === '') return { route: { kind: 'list' }, rewrite: false }
  if (pathname === '/lessons' || pathname === '/lessons/') return { route: { kind: 'lessons' }, rewrite: false }

  const match = /^\/reviews\/([^/]+)\/?$/.exec(pathname)
  if (!match) return notFound
  let id: string
  try {
    id = decodeURIComponent(match[1])
  } catch {
    return notFound
  }
  if (!isReviewId(id)) return notFound

  const params = new URLSearchParams(search.startsWith('?') ? search.slice(1) : search)
  const round = intParam(params, 'round')
  const from = intParam(params, 'from')
  const to = intParam(params, 'to')
  if (!round.ok || !from.ok || !to.ok) return notFound

  if (from.value !== null || to.value !== null) {
    if (from.value === null || to.value === null) return notFound
    const a = Math.min(from.value, to.value)
    const b = Math.max(from.value, to.value)
    return {
      route: { kind: 'review', id, view: { mode: 'interdiff', from: a, to: b } },
      // Swapped order, or a `round` that loses to from/to, is rewritten to the canonical address.
      rewrite: from.value > to.value || round.value !== null,
    }
  }
  return { route: { kind: 'review', id, view: { mode: 'round', n: round.value } }, rewrite: false }
}

/** Inverse of `parseRoute`: the canonical address (path + query) of a route. */
export function formatRoute(route: Route): string {
  switch (route.kind) {
    case 'list':
      return '/'
    case 'not_found':
      return '/'
    case 'lessons':
      return '/lessons'
    case 'review': {
      const base = `/reviews/${encodeURIComponent(route.id)}`
      const v = route.view
      if (v.mode === 'interdiff') return `${base}?from=${v.from}&to=${v.to}`
      return v.n === null ? base : `${base}?round=${v.n}`
    }
  }
}
