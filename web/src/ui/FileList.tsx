import { useMemo, type MouseEvent } from 'react'
import type { DiffFile, FileStatus, Thread } from '../api/types'
import { changeBlocks, fileAnchorId, modeChange, splitPath } from '../lib/diffRows'
import { IconChat } from './icons'
import { focusRing } from './kit'

export interface FileListProps {
  files: DiffFile[]
  /** All threads of the review (counts of open threads per file use `thread.file === file.path`). */
  threads: Thread[]
  loading: boolean
}

export const fileStatusMeta: Record<FileStatus, { letter: string; label: string; className: string }> = {
  added: {
    letter: 'A',
    label: 'Added',
    className: 'bg-emerald-50 text-emerald-700 ring-emerald-600/25 dark:bg-emerald-400/10 dark:text-emerald-300 dark:ring-emerald-400/30',
  },
  modified: {
    letter: 'M',
    label: 'Modified',
    className: 'bg-amber-50 text-amber-700 ring-amber-600/25 dark:bg-amber-400/10 dark:text-amber-300 dark:ring-amber-400/30',
  },
  deleted: {
    letter: 'D',
    label: 'Deleted',
    className: 'bg-rose-50 text-rose-700 ring-rose-600/25 dark:bg-rose-400/10 dark:text-rose-300 dark:ring-rose-400/30',
  },
  renamed: {
    letter: 'R',
    label: 'Renamed',
    className: 'bg-sky-50 text-sky-700 ring-sky-600/25 dark:bg-sky-400/10 dark:text-sky-300 dark:ring-sky-400/30',
  },
}

/** Square status letter with the full status as accessible text (never colour alone). */
export function FileStatusIcon({ status }: { status: FileStatus }) {
  const m = fileStatusMeta[status]
  return (
    <span
      title={m.label}
      className={`grid size-[18px] shrink-0 place-items-center rounded font-mono text-[10px] font-bold ring-1 ring-inset ${m.className}`}
    >
      <span aria-hidden="true">{m.letter}</span>
      <span className="sr-only">{m.label}</span>
    </span>
  )
}

/** `+N −M` with a five-block bar, like GitHub. */
export function ChangeCounters({ added, deleted, bar = false }: { added: number; deleted: number; bar?: boolean }) {
  const b = changeBlocks(added, deleted)
  return (
    <span className="inline-flex shrink-0 items-center gap-1.5 font-mono text-[11px] tabular-nums">
      {added > 0 && <span className="text-emerald-600 dark:text-emerald-400">+{added}</span>}
      {deleted > 0 && <span className="text-rose-600 dark:text-rose-400">−{deleted}</span>}
      {bar && (
        <span className="flex gap-px" aria-hidden="true">
          {Array.from({ length: b.added }, (_, i) => <span key={`a${i}`} className="size-[7px] rounded-[1px] bg-emerald-500" />)}
          {Array.from({ length: b.deleted }, (_, i) => <span key={`d${i}`} className="size-[7px] rounded-[1px] bg-rose-500" />)}
          {Array.from({ length: b.neutral }, (_, i) => <span key={`n${i}`} className="size-[7px] rounded-[1px] bg-zinc-200 dark:bg-zinc-700" />)}
        </span>
      )}
    </span>
  )
}

/** Small grey tag (`binary`, `too large`, mode change). */
export function FileTag({ children, title }: { children: string; title?: string }) {
  return (
    <span title={title} className="shrink-0 rounded bg-zinc-100 px-1 py-px font-mono text-[10px] text-zinc-500 dark:bg-zinc-800 dark:text-zinc-400">
      {children}
    </span>
  )
}

/** Scrolls to a file section. Avoids `#hash` navigation (it fires popstate in the router). */
export function jumpToFile(path: string) {
  const el = document.getElementById(fileAnchorId(path))
  if (!el) return
  el.scrollIntoView({ block: 'start' })
  // Sections above may render with their real height (content-visibility), shifting the target:
  // correct once after layout settles.
  window.setTimeout(() => el.scrollIntoView({ block: 'start' }), 80)
  const focusTarget = el.querySelector<HTMLElement>('[data-file-toggle]')
  focusTarget?.focus({ preventScroll: true })
}

/** Sidebar list of changed files (FR-008). */
export function FileList({ files, threads, loading }: FileListProps) {
  const openByPath = useMemo(() => {
    const m = new Map<string, number>()
    for (const t of threads) if (t.status === 'open') m.set(t.file, (m.get(t.file) ?? 0) + 1)
    return m
  }, [threads])

  const totals = useMemo(() => {
    let added = 0
    let deleted = 0
    for (const f of files) {
      added += f.added
      deleted += f.deleted
    }
    return { added, deleted }
  }, [files])

  return (
    <nav aria-label="Changed files" className="rounded-xl border border-zinc-200 bg-white shadow-sm dark:border-zinc-800 dark:bg-zinc-900">
      <div className="flex items-center gap-2 border-b border-zinc-100 px-3 py-2.5 dark:border-zinc-800">
        <h2 className="text-xs font-semibold uppercase tracking-wide text-zinc-500 dark:text-zinc-400">Files</h2>
        {!loading && (
          <span className="rounded-full bg-zinc-100 px-1.5 text-xs tabular-nums text-zinc-600 dark:bg-zinc-800 dark:text-zinc-300">{files.length}</span>
        )}
        {!loading && files.length > 0 && (
          <span className="ml-auto">
            <ChangeCounters added={totals.added} deleted={totals.deleted} />
          </span>
        )}
      </div>

      {loading ? (
        <ul className="space-y-2.5 p-3" aria-busy="true" aria-label="Loading files">
          {[72, 55, 85, 48, 64, 70].map((w, i) => (
            <li key={i} className="flex items-center gap-2">
              <span className="size-[18px] animate-pulse rounded bg-zinc-200 dark:bg-zinc-800" />
              <span className="h-3 animate-pulse rounded bg-zinc-200 dark:bg-zinc-800" style={{ width: `${w}%` }} />
            </li>
          ))}
        </ul>
      ) : files.length === 0 ? (
        <p className="px-3 py-4 text-sm text-zinc-500 dark:text-zinc-400">No changed files.</p>
      ) : (
        <ul className="py-1">
          {files.map((f) => (
            <FileListItem key={f.path} file={f} openThreads={openByPath.get(f.path) ?? 0} />
          ))}
        </ul>
      )}
    </nav>
  )
}

function FileListItem({ file, openThreads }: { file: DiffFile; openThreads: number }) {
  const { dir, base } = splitPath(file.path)
  const mode = modeChange(file)
  const full = file.old_path !== null ? `${file.old_path} → ${file.path}` : file.path
  const onClick = (e: MouseEvent<HTMLAnchorElement>) => {
    if (e.button !== 0 || e.metaKey || e.ctrlKey || e.shiftKey || e.altKey) return
    e.preventDefault()
    jumpToFile(file.path)
  }
  return (
    <li>
      <a
        href={`#${fileAnchorId(file.path)}`}
        onClick={onClick}
        title={full}
        className={`group mx-1 flex items-start gap-2 rounded-md px-2 py-1.5 text-sm hover:bg-zinc-100 dark:hover:bg-zinc-800/70 ${focusRing}`}
      >
        <span className="mt-px">
          <FileStatusIcon status={file.status} />
        </span>
        <span className="min-w-0 flex-1">
          <span className="flex min-w-0 items-baseline gap-1">
            <span className="truncate font-medium text-zinc-800 group-hover:text-zinc-950 dark:text-zinc-200 dark:group-hover:text-white">{base}</span>
          </span>
          {(dir || file.old_path !== null) && (
            <span className="block truncate font-mono text-[11px] text-zinc-500 dark:text-zinc-500">
              {file.old_path !== null ? `from ${file.old_path}` : dir}
            </span>
          )}
          {(file.is_binary || file.is_too_large || mode) && (
            <span className="mt-1 flex flex-wrap gap-1">
              {file.is_binary && <FileTag>binary</FileTag>}
              {file.is_too_large && <FileTag>too large</FileTag>}
              {mode && <FileTag title="File mode changed">{mode}</FileTag>}
            </span>
          )}
        </span>
        <span className="flex shrink-0 flex-col items-end gap-1 pt-0.5">
          <ChangeCounters added={file.added} deleted={file.deleted} />
          {openThreads > 0 && (
            <span
              title={`${openThreads} open thread${openThreads === 1 ? '' : 's'}`}
              className="inline-flex items-center gap-0.5 rounded-full bg-indigo-50 px-1.5 text-[11px] font-medium tabular-nums text-indigo-700 dark:bg-indigo-400/10 dark:text-indigo-300"
            >
              <IconChat size={11} />
              {openThreads}
              <span className="sr-only"> open threads</span>
            </span>
          )}
        </span>
      </a>
    </li>
  )
}
