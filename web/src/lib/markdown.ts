// Markdown → HTML for the file preview. The text comes from the agent's work tree, so it is
// untrusted: raw HTML is escaped (never passed through), only http(s)/mailto links are clickable,
// and images become links, so the page never loads anything from outside the daemon (SC-004).

import { Marked, type Tokens } from 'marked'

const entities: Record<string, string> = { '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;' }

export function escapeHtml(text: string): string {
  return text.replace(/[&<>"']/g, (c) => entities[c] ?? c)
}

/** Files shown with a Preview toggle. */
export function isMarkdownPath(path: string): boolean {
  return /\.(md|markdown|mdown|mkd)$/i.test(path)
}

/**
 * The href when it is safe to open from the review UI: http, https or mailto. Anything else
 * (javascript:, data:, relative paths that would navigate the single-page app) gives null.
 * Browsers drop ASCII whitespace and control characters inside a scheme, so they are removed
 * before the check.
 */
export function safeHref(href: string | null | undefined): string | null {
  if (!href) return null
  // eslint-disable-next-line no-control-regex
  const compact = href.replace(/[\u0000- \u007f]/g, '')
  return /^(https?:\/\/|mailto:)/i.test(compact) ? compact : null
}

function linkHtml(href: string, title: string | null | undefined, inner: string): string {
  const titleAttr = title ? ` title="${escapeHtml(title)}"` : ''
  return `<a href="${escapeHtml(href)}"${titleAttr} target="_blank" rel="noopener noreferrer nofollow">${inner}</a>`
}

const md = new Marked({
  gfm: true,
  breaks: false,
  async: false,
  renderer: {
    // Block and inline raw HTML: shown as text.
    html({ text }: Tokens.HTML | Tokens.Tag): string {
      return escapeHtml(text)
    },
    link({ href, title, tokens }: Tokens.Link): string {
      const inner = this.parser.parseInline(tokens)
      const safe = safeHref(href)
      return safe ? linkHtml(safe, title, inner) : `<span class="md-link-off" title="${escapeHtml(href)}">${inner}</span>`
    },
    // Never an <img>: a remote image would be a request outside the daemon origin.
    image({ href, title, text }: Tokens.Image): string {
      const label = `<span class="md-image">image: ${escapeHtml(text || href)}</span>`
      const safe = safeHref(href)
      return safe && !safe.toLowerCase().startsWith('mailto:') ? linkHtml(safe, title, label) : label
    },
  },
})

/** Sanitized HTML for a markdown document. */
export function renderMarkdown(text: string): string {
  return md.parse(text.replace(/\r\n?/g, '\n')) as string
}
