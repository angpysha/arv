// CONTRACT STUB (replaced by wave B, T015). Keep the exported names and props.
import type { DiffFile, Thread } from '../api/types'

export interface FileListProps {
  files: DiffFile[]
  /** All threads of the review (counts of open threads per file use `thread.file === file.path`). */
  threads: Thread[]
  loading: boolean
}

export function FileList({ files }: FileListProps) {
  return <ul>{files.map((f) => <li key={f.path}>{f.path}</li>)}</ul>
}
