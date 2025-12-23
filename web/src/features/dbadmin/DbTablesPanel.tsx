/** 表列表面板：列出表、查看 schema，并打开行编辑 Drawer。 */
import {useMemo, useState} from 'react'
import {useMutation, useQuery} from '@tanstack/react-query'
import {Button, Card, Input} from '@heroui/react'
import {RefreshCw} from 'lucide-react'
import toast from 'react-hot-toast'

import {hermesApi} from '@/shared/api/hermesApi'
import {ApiError} from '@/shared/api/http'
import {HudCard} from '@/shared/ui/HudCard'
import styles from '@/features/dbadmin/DbTablesPanel.module.css'

function includesInsensitive(value: string, search: string) {
    if (!search) return true
    return value.toLowerCase().includes(search.toLowerCase())
}

export function DbTablesPanel({
                                  selectedTable,
                                  onSelectTable,
                              }: {
    selectedTable: string | null
    onSelectTable: (tableName: string) => void
}) {
    const [search, setSearch] = useState('')

    const tablesQuery = useQuery({
        queryKey: ['db-tables'],
        queryFn: hermesApi.listDbTables,
        staleTime: 0,
        refetchOnWindowFocus: true,
        refetchOnMount: 'always',
        retry: false,
    })

    const error = tablesQuery.error instanceof ApiError ? tablesQuery.error.message : tablesQuery.error ? String(tablesQuery.error) : null
    const ensureSchemaMutation = useMutation({
        mutationFn: hermesApi.ensureDbSchema,
        onSuccess: () => {
            toast.success('已初始化表结构')
            tablesQuery.refetch()
        },
        onError: (e) => toast.error(e instanceof ApiError ? e.message : String(e)),
    })

    const filtered = useMemo(() => {
        const list = tablesQuery.data ?? []
        return list.filter((t) => includesInsensitive(t, search))
    }, [search, tablesQuery.data])

    const allTables = tablesQuery.data ?? []
    const noTables = !tablesQuery.isFetching && !error && allTables.length === 0
    const noMatch = !tablesQuery.isFetching && !error && allTables.length > 0 && filtered.length === 0
    const isLoading = tablesQuery.isFetching && !error && allTables.length === 0

    return (
        <HudCard scrollable>
            <Card.Header>
                <Card.Title>表</Card.Title>
                <Card.Description>对 HermesDB 的表进行浏览与 CRUD。</Card.Description>
            </Card.Header>
            <Card.Content style={{display: 'flex', flexDirection: 'column', gap: 10, minHeight: 0, overflow: 'hidden'}}>
                <div className={styles.metaRow}>
                    <Input
                        value={search}
                        onChange={(e) => setSearch(e.target.value)}
                        placeholder="搜索表…"
                        aria-label="搜索表"
                        isOnSurface
                    />
                    <Button
                        size="sm"
                        variant="secondary"
                        isIconOnly
                        onPress={() => tablesQuery.refetch()}
                        aria-label="刷新表列表"
                        isDisabled={tablesQuery.isFetching}
                    >
                        <RefreshCw size={16}/>
                    </Button>
                </div>

                {error ? <div style={{color: 'var(--danger)', whiteSpace: 'pre-wrap'}}>{error}</div> : null}

                <div className={styles.list} data-testid="db-tables-list">
                    {filtered.map((t) => (
                        <Button
                            key={t}
                            size="sm"
                            variant={selectedTable === t ? 'primary' : 'secondary'}
                            className={styles.tableButton}
                            onPress={() => onSelectTable(t)}
                        >
                            {t}
                        </Button>
                    ))}
                    {isLoading ? <div style={{color: 'var(--foreground-muted)'}}>加载表列表中…</div> : null}
                    {noTables ? (
                        <div style={{display: 'grid', gap: 10}}>
                            <div style={{color: 'var(--foreground-muted)'}}>当前数据库还没有任何表。</div>
                            <div style={{display: 'flex', gap: 8, flexWrap: 'wrap'}}>
                                <Button
                                    size="sm"
                                    variant="primary"
                                    onPress={() => ensureSchemaMutation.mutate()}
                                    isDisabled={ensureSchemaMutation.isPending || tablesQuery.isFetching}
                                    data-testid="db-init-schema"
                                >
                                    {ensureSchemaMutation.isPending ? '初始化中…' : '初始化表结构'}
                                </Button>
                                <Button
                                    size="sm"
                                    variant="secondary"
                                    onPress={() => tablesQuery.refetch()}
                                    isDisabled={tablesQuery.isFetching}
                                >
                                    <RefreshCw size={16}/> 刷新
                                </Button>
                            </div>
                            <div style={{color: 'var(--foreground-muted)', fontSize: 12}}>
                                也可以打开 SQL 抽屉执行 <span style={{fontFamily: 'ui-monospace'}}>CREATE TABLE</span>，或先在沙盘加载场景（会自动建表并写入
                                seed 数据）。
                            </div>
                        </div>
                    ) : noMatch ? (
                        <div style={{color: 'var(--foreground-muted)'}}>搜索无匹配。</div>
                    ) : null}
                </div>
            </Card.Content>
        </HudCard>
    )
}
