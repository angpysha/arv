import { useRouter } from '../state/router'
import { ErrorView } from './ErrorView'
import { Layout } from './Layout'
import { LessonsPage } from './LessonsPage'
import { ReviewListPage } from './ReviewListPage'
import { ReviewPage } from './ReviewPage'

/** Picks the screen for the current URL (contracts/ui-routes.md). */
export function App() {
  const { route } = useRouter()
  switch (route.kind) {
    case 'list':
      return <ReviewListPage />
    case 'review':
      // key: a different review is a different screen (fresh state, drafts stay in DraftsProvider).
      return <ReviewPage key={route.id} id={route.id} view={route.view} />
    case 'lessons':
      return <LessonsPage />
    default:
      return (
        <Layout>
          <ErrorView title="Page not found" />
        </Layout>
      )
  }
}
