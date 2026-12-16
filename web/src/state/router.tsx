import { createContext, useCallback, useContext, useEffect, useMemo, useState, type AnchorHTMLAttributes, type MouseEvent, type ReactNode } from 'react'
import { formatRoute, parseRoute, type Route } from '../lib/route'

// History API router (research R-ROUTE-1, contracts/ui-routes.md). The daemon serves index.html for
// every path outside /api, so every screen has a real URL.

interface RouterValue {
  route: Route
  navigate(route: Route, options?: { replace?: boolean }): void
}

const RouterContext = createContext<RouterValue | null>(null)

function readLocation(): Route {
  const parsed = parseRoute(window.location.pathname, window.location.search)
  if (parsed.rewrite) {
    window.history.replaceState(null, '', formatRoute(parsed.route))
  }
  return parsed.route
}

export function RouterProvider({ children }: { children: ReactNode }) {
  const [route, setRoute] = useState<Route>(readLocation)

  useEffect(() => {
    const onPop = () => setRoute(readLocation())
    window.addEventListener('popstate', onPop)
    return () => window.removeEventListener('popstate', onPop)
  }, [])

  const navigate = useCallback((next: Route, options?: { replace?: boolean }) => {
    const url = formatRoute(next)
    if (options?.replace) window.history.replaceState(null, '', url)
    else if (url !== window.location.pathname + window.location.search) window.history.pushState(null, '', url)
    setRoute(next)
    if (!options?.replace) window.scrollTo({ top: 0 })
  }, [])

  const value = useMemo(() => ({ route, navigate }), [route, navigate])
  return <RouterContext.Provider value={value}>{children}</RouterContext.Provider>
}

export function useRouter(): RouterValue {
  const ctx = useContext(RouterContext)
  if (!ctx) throw new Error('useRouter outside RouterProvider')
  return ctx
}

type LinkProps = Omit<AnchorHTMLAttributes<HTMLAnchorElement>, 'href'> & {
  to: Route
  /** Fragment of the target screen (e.g. a lesson id on `/lessons`); the screen scrolls to it. */
  hash?: string
}

/** A real `<a href>` (open in new tab works) that navigates in-app on a plain left click. */
export function Link({ to, hash, onClick, ...rest }: LinkProps) {
  const { navigate } = useRouter()
  const href = formatRoute(to) + (hash ? `#${encodeURIComponent(hash)}` : '')
  const handle = (e: MouseEvent<HTMLAnchorElement>) => {
    onClick?.(e)
    if (e.defaultPrevented || e.button !== 0 || e.metaKey || e.ctrlKey || e.shiftKey || e.altKey) return
    e.preventDefault()
    navigate(to)
    if (hash) window.history.replaceState(null, '', href)
  }
  return <a href={href} onClick={handle} {...rest} />
}
