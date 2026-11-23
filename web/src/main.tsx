import { StrictMode } from 'react'
import { createRoot } from 'react-dom/client'
import './index.css'

createRoot(document.getElementById('root')!).render(
  <StrictMode>
    <main className="p-8 font-sans">
      <h1 className="text-2xl font-semibold">arv</h1>
    </main>
  </StrictMode>,
)
