import { StrictMode } from 'react'
import { createRoot } from 'react-dom/client'
import 'maplibre-gl/dist/maplibre-gl.css'
import 'nprogress/nprogress.css'
import './index.css'

import { App } from '@/app/App'

const preferredTheme = localStorage.getItem('theme') ?? 'dark'
if (preferredTheme === 'dark') {
  document.documentElement.classList.add('dark')
}

createRoot(document.getElementById('root')!).render(
  <StrictMode>
    <App />
  </StrictMode>,
)
