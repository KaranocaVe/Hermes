/** React 启动：挂载根节点并渲染 <App/>。 */
import {StrictMode} from 'react'
import {createRoot} from 'react-dom/client'

import {App} from '@/app/App'

createRoot(document.getElementById('root')!).render(
    <StrictMode>
        <App/>
    </StrictMode>,
)
