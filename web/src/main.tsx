import { StrictMode } from 'react'
import { createRoot } from 'react-dom/client'
import { BrowserRouter } from 'react-router'
import { App } from './App'
import { startInstall } from './install'
import { startUpdates } from './update'
import './index.css'

// Before rendering, so an early install event is not lost.
startInstall()
// The development server has no service worker.
if (import.meta.env.PROD) startUpdates()

createRoot(document.getElementById('root')!).render(
  <StrictMode>
    <BrowserRouter>
      <App />
    </BrowserRouter>
  </StrictMode>,
)
