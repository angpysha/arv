import type { ReactNode } from 'react'
import { Link } from '../state/router'
import { useConnectionState } from '../state/events'
import { IconLogo, IconStar, IconWifiOff } from './icons'
import { focusRing } from './kit'

export interface Crumb {
  label: string
  to?: Parameters<typeof Link>[0]['to']
}

/** Top bar (logo, breadcrumbs, live indicator), connection banner and page content. */
export function Layout({ crumbs = [], children }: { crumbs?: Crumb[]; children: ReactNode }) {
  return (
    <div className="min-h-screen font-sans">
      <header className="sticky top-0 z-30 border-b border-zinc-200 bg-white/80 backdrop-blur dark:border-zinc-800 dark:bg-zinc-950/80">
        <div className="mx-auto flex h-12 max-w-[1600px] items-center gap-3 px-4">
          <Link to={{ kind: 'list' }} className={`flex items-center gap-1.5 rounded font-semibold tracking-tight ${focusRing}`}>
            <span className="grid size-6 place-items-center rounded-md bg-indigo-600 text-white">
              <IconLogo size={14} />
            </span>
            arv
          </Link>
          <nav aria-label="Breadcrumb" className="flex min-w-0 items-center gap-1.5 text-sm text-zinc-500 dark:text-zinc-400">
            {crumbs.map((c, i) => (
              <span key={i} className="flex min-w-0 items-center gap-1.5">
                <span className="text-zinc-300 dark:text-zinc-700">/</span>
                {c.to ? (
                  <Link to={c.to} className={`truncate rounded hover:text-zinc-900 dark:hover:text-zinc-100 ${focusRing}`}>
                    {c.label}
                  </Link>
                ) : (
                  <span className="truncate text-zinc-900 dark:text-zinc-100">{c.label}</span>
                )}
              </span>
            ))}
          </nav>
          <div className="ml-auto flex items-center gap-4">
            <Link
              to={{ kind: 'lessons' }}
              className={`flex items-center gap-1 rounded text-sm text-zinc-600 hover:text-zinc-900 dark:text-zinc-400 dark:hover:text-zinc-100 ${focusRing}`}
            >
              <IconStar size={14} className="text-amber-500" />
              Lessons
            </Link>
            <LiveIndicator />
          </div>
        </div>
      </header>
      <ConnectionBanner />
      <main className="mx-auto max-w-[1600px] px-4 py-6">{children}</main>
    </div>
  )
}

function LiveIndicator() {
  const state = useConnectionState()
  const meta =
    state === 'live'
      ? { dot: 'bg-emerald-500', text: 'Live', title: 'Receiving live updates from the daemon' }
      : state === 'connecting'
        ? { dot: 'bg-amber-400 animate-pulse', text: 'Connecting', title: 'Connecting to the daemon' }
        : { dot: 'bg-rose-500', text: 'Offline', title: 'Live updates paused' }
  return (
    <span className="flex items-center gap-1.5 text-xs text-zinc-500 dark:text-zinc-400" title={meta.title}>
      <span className={`size-2 rounded-full ${meta.dot}`} />
      {meta.text}
    </span>
  )
}

/** FR-032: visible while the event stream is down; disappears after reconnect + re-read. */
export function ConnectionBanner() {
  const state = useConnectionState()
  if (state !== 'offline') return null
  return (
    <div role="status" className="border-b border-amber-200 bg-amber-50 text-amber-900 dark:border-amber-500/30 dark:bg-amber-500/10 dark:text-amber-200">
      <div className="mx-auto flex max-w-[1600px] items-center gap-2 px-4 py-2 text-sm">
        <IconWifiOff />
        <span>
          Live updates paused: the arv daemon is not reachable. Reconnecting… Is <code className="font-mono">arv serve</code> still running?
        </span>
      </div>
    </div>
  )
}
