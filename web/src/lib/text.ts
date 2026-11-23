// Text and formatting helpers. Locale-independent: no Intl defaults (FR-035).

/** Line text without its trailing `\r` (exactly one is removed) and whether it had one (R-CRLF-1). */
export function splitCr(text: string): { text: string; crlf: boolean } {
  return text.endsWith('\r') ? { text: text.slice(0, -1), crlf: true } : { text, crlf: false }
}

/** First `length` characters of a commit sha. */
export function shortSha(sha: string, length = 7): string {
  return sha.slice(0, length)
}

const pad = (n: number, width = 2) => String(n).padStart(width, '0')

/** Absolute UTC time `YYYY-MM-DD HH:MM:SS UTC`; the input string if it is not a valid date. */
export function formatAbsolute(iso: string): string {
  const d = new Date(iso)
  if (Number.isNaN(d.getTime())) return iso
  return `${d.getUTCFullYear()}-${pad(d.getUTCMonth() + 1)}-${pad(d.getUTCDate())} `
    + `${pad(d.getUTCHours())}:${pad(d.getUTCMinutes())}:${pad(d.getUTCSeconds())} UTC`
}

/**
 * Relative time like `just now`, `3m ago`, `5h ago`, `2d ago`; older than 30 days → the UTC date.
 * Future timestamps (clock skew) read as `just now`; an invalid date returns the input.
 */
export function formatRelative(iso: string, now: number): string {
  const t = new Date(iso).getTime()
  if (Number.isNaN(t)) return iso
  const sec = Math.floor((now - t) / 1000)
  if (sec < 60) return 'just now'
  const min = Math.floor(sec / 60)
  if (min < 60) return `${min}m ago`
  const hours = Math.floor(min / 60)
  if (hours < 24) return `${hours}h ago`
  const days = Math.floor(hours / 24)
  if (days <= 30) return `${days}d ago`
  return formatAbsolute(iso).slice(0, 10)
}

/** Relative text for display plus absolute text for a tooltip. `now` is explicit for testability. */
export function formatTime(iso: string, now: number): { relative: string; absolute: string } {
  return { relative: formatRelative(iso, now), absolute: formatAbsolute(iso) }
}

/** `1 thread`, `2 threads`; `plural` defaults to `singular + 's'`. */
export function pluralize(count: number, singular: string, plural = `${singular}s`): string {
  return `${count} ${count === 1 ? singular : plural}`
}
