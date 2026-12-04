import { describe, expect, it } from 'vitest'
import { isMarkdownPath, renderMarkdown, safeHref } from './markdown'

describe('renderMarkdown', () => {
  it('renders headings, lists, emphasis, code and GFM tables', () => {
    const html = renderMarkdown('# Title\n\n- one\n- **two**\n\n`x < y`\n\n| a | b |\n|---|---|\n| 1 | 2 |\n')
    expect(html).toContain('<h1>Title</h1>')
    expect(html).toContain('<li><strong>two</strong></li>')
    expect(html).toContain('<code>x &lt; y</code>')
    expect(html).toContain('<table>')
    expect(html).toContain('<td>1</td>')
  })

  it('normalizes CRLF', () => {
    expect(renderMarkdown('# A\r\n\r\ntext\r\n')).toBe(renderMarkdown('# A\n\ntext\n'))
  })

  it('escapes block and inline raw HTML instead of passing it through', () => {
    const html = renderMarkdown('<script>alert(1)</script>\n\ntext <img src=x onerror=alert(1)> <b>bold</b>\n')
    expect(html).not.toMatch(/<script/i)
    expect(html).not.toMatch(/<img/i)
    expect(html).not.toMatch(/<b>/)
    expect(html).toContain('&lt;script&gt;')
    expect(html).toContain('&lt;img src=x onerror=alert(1)&gt;')
  })

  it('keeps http(s) and mailto links, opening in a new tab', () => {
    const html = renderMarkdown('[site](https://example.com/a?b=1&c=2 "T") [mail](mailto:a@b.c)')
    expect(html).toContain('<a href="https://example.com/a?b=1&amp;c=2" title="T" target="_blank" rel="noopener noreferrer nofollow">site</a>')
    expect(html).toContain('href="mailto:a@b.c"')
  })

  it.each([
    '[x](javascript:alert(1))',
    '[x](JaVaScRiPt:alert(1))',
    '[x](java\tscript:alert(1))',
    '[x](data:text/html,<script>alert(1)</script>)',
    '[x](vbscript:msgbox)',
    '<javascript:alert(1)>',
    '[x](plan.md)',
    '[x](/reviews/r_1)',
    '[x](#section)',
  ])('does not make %s clickable', (src) => {
    const html = renderMarkdown(src)
    expect(html).not.toMatch(/<a\s/i)
    expect(html).not.toMatch(/href=/i)
  })

  it('turns images into links or text, never <img>', () => {
    const remote = renderMarkdown('![diagram](https://example.com/d.png)')
    expect(remote).not.toMatch(/<img/i)
    expect(remote).toContain('href="https://example.com/d.png"')
    expect(remote).toContain('image: diagram')

    const local = renderMarkdown('![local](img/a.png)')
    expect(local).not.toMatch(/<img|href=/i)
    expect(local).toContain('image: local')

    const evil = renderMarkdown('![x" onerror="alert(1)](javascript:alert(1))')
    expect(evil).not.toMatch(/<img|href=|onerror="/i)
  })

  it('escapes attribute breakouts in link titles', () => {
    const html = renderMarkdown('[a](https://e.com "x\\" onmouseover=\\"alert(1)")')
    expect(html).not.toMatch(/" onmouseover="/)
  })
})

describe('safeHref', () => {
  it('accepts only http, https and mailto', () => {
    expect(safeHref('https://a.b')).toBe('https://a.b')
    expect(safeHref('HTTP://a.b')).toBe('HTTP://a.b')
    expect(safeHref('mailto:x@y.z')).toBe('mailto:x@y.z')
    expect(safeHref('//evil.com')).toBeNull()
    expect(safeHref('ftp://a.b')).toBeNull()
    expect(safeHref(' javascript:alert(1)')).toBeNull()
    expect(safeHref('')).toBeNull()
    expect(safeHref(null)).toBeNull()
  })
})

describe('isMarkdownPath', () => {
  it('matches markdown extensions case-insensitively', () => {
    expect(isMarkdownPath('specs/007/spec.md')).toBe(true)
    expect(isMarkdownPath('README.MD')).toBe(true)
    expect(isMarkdownPath('notes.markdown')).toBe(true)
    expect(isMarkdownPath('a.mdx')).toBe(false)
    expect(isMarkdownPath('md')).toBe(false)
  })
})
