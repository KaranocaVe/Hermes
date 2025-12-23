/** 表列表面板测试：查询与选择行为（React Query）。 */
import {QueryClient, QueryClientProvider} from '@tanstack/react-query'
import {render, screen} from '@testing-library/react'
import {afterEach, expect, test, vi} from 'vitest'

import {DbTablesPanel} from '@/features/dbadmin/DbTablesPanel'
import {hermesApi} from '@/shared/api/hermesApi'

afterEach(() => {
    vi.restoreAllMocks()
})

function createTestQueryClient() {
    return new QueryClient({
        defaultOptions: {
            queries: {
                retry: false,
            },
        },
    })
}

test('DbTablesPanel shows loading placeholder then renders tables', async () => {
    let resolveTables: (tables: string[]) => void
    const tablesPromise = new Promise<string[]>((resolve) => {
        resolveTables = resolve
    })

    vi.spyOn(hermesApi, 'listDbTables').mockImplementation(() => tablesPromise)

    const queryClient = createTestQueryClient()
    render(
        <QueryClientProvider client={queryClient}>
            <DbTablesPanel selectedTable={null} onSelectTable={() => void 0}/>
        </QueryClientProvider>,
    )

    expect(await screen.findByText('加载表列表中…')).toBeInTheDocument()

    resolveTables!(["items", "vehicles"])

    expect(await screen.findByRole('button', {name: 'items'})).toBeInTheDocument()
    expect(await screen.findByRole('button', {name: 'vehicles'})).toBeInTheDocument()
})
