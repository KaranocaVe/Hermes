/** 顶层 App：组合 Providers 与路由。 */
import {RouterProvider} from 'react-router-dom'

import {AppProviders} from '@/app/providers'
import {router} from '@/app/router'

export function App() {
    return (
        <AppProviders>
            <RouterProvider router={router}/>
        </AppProviders>
    )
}
