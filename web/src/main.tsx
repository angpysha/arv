import { StrictMode } from 'react'
import { createRoot } from 'react-dom/client'
import './index.css'
import { DraftsProvider } from './state/drafts'
import { EventsProvider } from './state/events'
import { RouterProvider } from './state/router'
import { App } from './ui/App'

createRoot(document.getElementById('root')!).render(
  <StrictMode>
    <RouterProvider>
      <EventsProvider>
        <DraftsProvider>
          <App />
        </DraftsProvider>
      </EventsProvider>
    </RouterProvider>
  </StrictMode>,
)
