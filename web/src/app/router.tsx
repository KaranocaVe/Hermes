/** 前端路由表：沙盘/数据库/404。 */
import {createBrowserRouter, Navigate} from 'react-router-dom'

import {NotFoundPage} from '@/pages/NotFoundPage/NotFoundPage'
import {DatabasePage} from '@/pages/DatabasePage/DatabasePage'
import {SandboxPage} from '@/pages/SandboxPage/SandboxPage'

export const router = createBrowserRouter([
    {path: '/', element: <Navigate to="/sandbox" replace/>},
    {path: '/sandbox', element: <SandboxPage/>},
    {path: '/db', element: <DatabasePage/>},
    {path: '*', element: <NotFoundPage/>},
])
