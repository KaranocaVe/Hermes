import { Navigate, createBrowserRouter } from 'react-router-dom'

import { NotFoundPage } from '@/pages/NotFoundPage/NotFoundPage'
import { SandboxPage } from '@/pages/SandboxPage/SandboxPage'

export const router = createBrowserRouter([
  { path: '/', element: <Navigate to="/sandbox" replace /> },
  { path: '/sandbox', element: <SandboxPage /> },
  { path: '*', element: <NotFoundPage /> },
])

