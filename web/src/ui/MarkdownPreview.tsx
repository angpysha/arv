import { useMemo } from 'react'
import { getRoundFile } from '../api/client'
import { renderMarkdown } from '../lib/markdown'
import { useResource } from '../state/useApi'

/** Rendered markdown of `path` as it is in round `round`'s snapshot (read-only; comments stay in the diff). */
export function MarkdownPreview({ review, round, path }: { review: string; round: number; path: string }) {
  const file = useResource(`${review}:${round}:${path}`, (signal) => getRoundFile(review, round, path, signal))
  // renderMarkdown escapes raw HTML and keeps only http(s)/mailto links (lib/markdown.ts), so the
  // result is safe to insert as HTML.
  const html = useMemo(() => (file.data ? renderMarkdown(file.data.text) : ''), [file.data])

  if (file.error) {
    return <p className="border-t border-zinc-100 px-5 py-6 text-sm text-zinc-500 dark:border-zinc-800 dark:text-zinc-400">Cannot show the preview: {file.error.message}</p>
  }
  if (!file.data) {
    return <p className="border-t border-zinc-100 px-5 py-6 text-sm text-zinc-400 dark:border-zinc-800 dark:text-zinc-500">Loading preview…</p>
  }
  return (
    <div className="border-t border-zinc-100 px-6 py-5 dark:border-zinc-800">
      <p className="mb-3 text-[11px] text-zinc-400 dark:text-zinc-500">Round {round} · switch to Diff to comment</p>
      <article className="arv-markdown" dangerouslySetInnerHTML={{ __html: html }} />
    </div>
  )
}
