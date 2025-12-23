/** 数据库详情面板：状态/行浏览/日志/WAL 等（DbAdmin）。 */
import {useEffect, useMemo, useState} from 'react'
import {useMutation, useQuery, useQueryClient} from '@tanstack/react-query'
import {Button, Card, Chip, Input, Tabs, Tooltip} from '@heroui/react'
import {Activity, FileText, List, Plus, RefreshCw, ScrollText, Trash2, Wrench} from 'lucide-react'
import toast from 'react-hot-toast'

import type {DbStatusDto, DbTableSchemaDto, LogFileDto, SqlResponse, WalFrameInfoDto} from '@/shared/api/types'
import {ApiError} from '@/shared/api/http'
import {hermesApi} from '@/shared/api/hermesApi'
import {DbRowEditorDrawer} from '@/features/dbadmin/DbRowEditorDrawer'
import {formatBytes, toSqlLiteral} from '@/features/dbadmin/dbAdminUtils'
import {HudCard} from '@/shared/ui/HudCard'
import styles from '@/features/dbadmin/DbDetailsPanel.module.css'

function safeInt(value: string, fallback: number) {
    const n = Number.parseInt(value, 10)
    if (!Number.isFinite(n)) return fallback
    return n
}

function sqlValueOfCell(cell: { kind: string; value: unknown } | null | undefined) {
    if (!cell) return null
    if (cell.kind?.toLowerCase() === 'null') return null
    return cell.value ?? null
}

export function DbDetailsPanel({selectedTable}: { selectedTable: string | null }) {
    const queryClient = useQueryClient()
    const [tabKey, setTabKey] = useState('rows')

    const schemaQuery = useQuery({
        queryKey: ['db-schema', selectedTable],
        queryFn: () => hermesApi.getDbTableSchema(selectedTable as string),
        enabled: !!selectedTable,
        refetchOnWindowFocus: false,
        retry: false,
    })

    const [limitText, setLimitText] = useState('50')
    const [pkFilter, setPkFilter] = useState('')

    const limit = useMemo(() => Math.min(Math.max(safeInt(limitText, 50), 1), 1000), [limitText])

    const pkColumnType = useMemo(() => {
        const schema = schemaQuery.data
        if (!schema) return 'STRING'
        const pk = schema.primaryKey
        return schema.columns.find((c) => c.name.toLowerCase() === pk.toLowerCase())?.type ?? 'STRING'
    }, [schemaQuery.data])

    const rowsQuery = useQuery({
        queryKey: ['db-rows', selectedTable, schemaQuery.data?.primaryKey, pkFilter, limit],
        enabled: tabKey === 'rows' && !!selectedTable && !!schemaQuery.data,
        retry: false,
        refetchOnWindowFocus: false,
        queryFn: async () => {
            const schema = schemaQuery.data as DbTableSchemaDto
            const table = selectedTable as string
            const pk = schema.primaryKey
            const filter = pkFilter.trim()

            let sql = `SELECT * FROM ${table}`
            if (filter) {
                sql += ` WHERE ${pk} = ${toSqlLiteral(pkColumnType, filter)}`
            }
            sql += ` ORDER BY ${pk} ASC LIMIT ${limit};`

            const res = await hermesApi.execSql(sql)
            if (!res.success) {
                throw new Error(res.message ?? 'SQL 执行失败。')
            }
            return res
        },
    })

    const statusQuery = useQuery({
        queryKey: ['db-status'],
        queryFn: hermesApi.getDbStatus,
        enabled: tabKey === 'status',
        refetchInterval: tabKey === 'status' ? 3_000 : false,
        refetchOnWindowFocus: false,
        retry: false,
    })

    const [framesLimitText, setFramesLimitText] = useState('200')
    const framesLimit = useMemo(() => Math.min(Math.max(safeInt(framesLimitText, 200), 1), 2000), [framesLimitText])

    const framesQuery = useQuery({
        queryKey: ['db-frames', framesLimit],
        queryFn: () => hermesApi.dumpDbFrames(framesLimit),
        enabled: tabKey === 'wal',
        refetchInterval: tabKey === 'wal' ? 5_000 : false,
        refetchOnWindowFocus: false,
        retry: false,
    })

    const logFilesQuery = useQuery({
        queryKey: ['admin-log-files'],
        queryFn: hermesApi.listLogFiles,
        enabled: tabKey === 'logs',
        refetchInterval: tabKey === 'logs' ? 10_000 : false,
        refetchOnWindowFocus: false,
        retry: false,
    })

    const [logLinesText, setLogLinesText] = useState('200')
    const logLines = useMemo(() => Math.min(Math.max(safeInt(logLinesText, 200), 1), 2000), [logLinesText])
    const [logSelection, setLogSelection] = useState<{ source: string; name: string } | null>(null)

    useEffect(() => {
        if (logSelection) return
        const first = (logFilesQuery.data ?? [])[0]
        if (!first) return
        setLogSelection({source: first.source, name: first.name})
    }, [logFilesQuery.data, logSelection])

    const tailQuery = useQuery({
        queryKey: ['admin-log-tail', logSelection?.source, logSelection?.name, logLines],
        enabled: tabKey === 'logs' && !!logSelection,
        queryFn: () => hermesApi.tailLog(logSelection!.source, logSelection!.name, logLines),
        refetchInterval: tabKey === 'logs' ? 2_500 : false,
        refetchOnWindowFocus: false,
        retry: false,
    })

    const [editorOpen, setEditorOpen] = useState(false)
    const [editorMode, setEditorMode] = useState<'insert' | 'update'>('insert')
    const [editorRow, setEditorRow] = useState<Record<string, unknown> | null>(null)

    const execMutation = useMutation({
        mutationFn: (sql: string) => hermesApi.execSql(sql),
        onSuccess: (res: SqlResponse) => {
            if (!res.success) {
                toast.error(res.message ?? 'SQL 执行失败。')
                return
            }
            const msg = res.resultSet ? `返回 ${res.resultSet.rows.length} 行` : `影响行数：${res.affectedRows}`
            toast.success(msg)
            queryClient.invalidateQueries({queryKey: ['db-rows']})
            queryClient.invalidateQueries({queryKey: ['db-status']})
            queryClient.invalidateQueries({queryKey: ['db-frames']})
        },
        onError: (e) => toast.error(e instanceof ApiError ? e.message : String(e)),
    })

    const openInsert = () => {
        if (!schemaQuery.data || !selectedTable) return
        setEditorMode('insert')
        setEditorRow(null)
        setEditorOpen(true)
    }

    const openEdit = (rowValues: Record<string, unknown>) => {
        if (!schemaQuery.data || !selectedTable) return
        setEditorMode('update')
        setEditorRow(rowValues)
        setEditorOpen(true)
    }

    const submitEditor = (values: Record<string, unknown>) => {
        const schema = schemaQuery.data
        const table = selectedTable
        if (!schema || !table) return

        try {
            const pk = schema.primaryKey
            const pkType = schema.columns.find((c) => c.name.toLowerCase() === pk.toLowerCase())?.type ?? 'STRING'
            const pkLiteral = toSqlLiteral(pkType, values[pk])

            if (editorMode === 'insert') {
                const cols = schema.columns.map((c) => c.name)
                const vals = schema.columns.map((c) => toSqlLiteral(c.type, values[c.name]))
                const sql = `INSERT INTO ${table} (${cols.join(',')}) VALUES (${vals.join(',')});`
                execMutation.mutate(sql)
                setEditorOpen(false)
                return
            }

            const assigns = schema.columns
                .filter((c) => c.name.toLowerCase() !== pk.toLowerCase())
                .map((c) => `${c.name}=${toSqlLiteral(c.type, values[c.name])}`)
            if (assigns.length === 0) {
                toast('该表只有主键列，无需更新。')
                setEditorOpen(false)
                return
            }

            const sql = `UPDATE ${table} SET ${assigns.join(', ')} WHERE ${pk} = ${pkLiteral};`
            execMutation.mutate(sql)
            setEditorOpen(false)
        } catch (e) {
            toast.error(e instanceof Error ? e.message : String(e))
        }
    }

    const deleteRow = (rowValues: Record<string, unknown>) => {
        const schema = schemaQuery.data
        const table = selectedTable
        if (!schema || !table) return
        const pk = schema.primaryKey
        const pkType = schema.columns.find((c) => c.name.toLowerCase() === pk.toLowerCase())?.type ?? 'STRING'

        let pkLiteral: string
        try {
            pkLiteral = toSqlLiteral(pkType, rowValues[pk])
        } catch (e) {
            toast.error(e instanceof Error ? e.message : String(e))
            return
        }

        if (!window.confirm(`确认删除 ${table} 的行：${pk}=${String(rowValues[pk])} ?`)) return
        execMutation.mutate(`DELETE FROM ${table} WHERE ${pk} = ${pkLiteral};`)
    }

    const schemaError = schemaQuery.error instanceof ApiError ? schemaQuery.error.message : schemaQuery.error ? String(schemaQuery.error) : null
    const rowsError = rowsQuery.error instanceof ApiError ? rowsQuery.error.message : rowsQuery.error ? String(rowsQuery.error) : null
    const statusError = statusQuery.error instanceof ApiError ? statusQuery.error.message : statusQuery.error ? String(statusQuery.error) : null
    const framesError = framesQuery.error instanceof ApiError ? framesQuery.error.message : framesQuery.error ? String(framesQuery.error) : null
    const logFilesError = logFilesQuery.error instanceof ApiError ? logFilesQuery.error.message : logFilesQuery.error ? String(logFilesQuery.error) : null
    const tailError = tailQuery.error instanceof ApiError ? tailQuery.error.message : tailQuery.error ? String(tailQuery.error) : null

    const resultSet = rowsQuery.data?.resultSet ?? null
    const rowColumns = resultSet?.columns ?? []
    const rowRows = resultSet?.rows ?? []

    const rowObjects = useMemo(() => {
        const schema = schemaQuery.data
        if (!schema || !resultSet) return []

        const idxByName = new Map(rowColumns.map((c, i) => [c.toLowerCase(), i]))
        return rowRows.map((r) => {
            const obj: Record<string, unknown> = {}
            for (const col of schema.columns) {
                const idx = idxByName.get(col.name.toLowerCase())
                obj[col.name] = idx === undefined ? null : sqlValueOfCell(r[idx])
            }
            return obj
        })
    }, [resultSet, rowColumns, rowRows, schemaQuery.data])

    const status = statusQuery.data as DbStatusDto | undefined
    const startedText = status?.startedAtUtc ? new Date(status.startedAtUtc).toLocaleString() : '-'

    const logOptions = useMemo(() => {
        const files = (logFilesQuery.data ?? []) as LogFileDto[]
        return files.slice(0, 200)
    }, [logFilesQuery.data])

    return (
        <div className={styles.root}>
            <HudCard scrollable data-testid="db-details-card">
                <Card.Header>
                    <Card.Title>数据库</Card.Title>
                    <Card.Description>{selectedTable ? `当前表：${selectedTable}` : '请选择左侧表（或使用 SQL 抽屉创建表）。'}</Card.Description>
                </Card.Header>

                <Card.Content>
                    <Tabs
                        aria-label="数据库管理"
                        selectedKey={tabKey}
                        onSelectionChange={(key) => {
                            if (typeof key === 'string') setTabKey(key)
                        }}
                    >
                        <Tabs.List>
                            <Tabs.Tab id="rows" aria-label="浏览">
                                <Tooltip>
                                    <Tooltip.Trigger asChild>
                      <span className={styles.rowActions}>
                        <List size={14} aria-hidden/>
                        <Chip size="sm" variant="secondary">
                            Rows
                        </Chip>
                      </span>
                                    </Tooltip.Trigger>
                                    <Tooltip.Content>浏览/CRUD</Tooltip.Content>
                                </Tooltip>
                            </Tabs.Tab>
                            <Tabs.Tab id="schema" aria-label="结构">
                                <Tooltip>
                                    <Tooltip.Trigger asChild>
                      <span className={styles.rowActions}>
                        <Wrench size={14} aria-hidden/>
                        <Chip size="sm" variant="secondary">
                            Schema
                        </Chip>
                      </span>
                                    </Tooltip.Trigger>
                                    <Tooltip.Content>表结构</Tooltip.Content>
                                </Tooltip>
                            </Tabs.Tab>
                            <Tabs.Tab id="status" aria-label="状态">
                                <Tooltip>
                                    <Tooltip.Trigger asChild>
                      <span className={styles.rowActions}>
                        <Activity size={14} aria-hidden/>
                        <Chip size="sm" variant="secondary">
                            Status
                        </Chip>
                      </span>
                                    </Tooltip.Trigger>
                                    <Tooltip.Content>数据库状态</Tooltip.Content>
                                </Tooltip>
                            </Tabs.Tab>
                            <Tabs.Tab id="logs" aria-label="日志">
                                <Tooltip>
                                    <Tooltip.Trigger asChild>
                      <span className={styles.rowActions}>
                        <ScrollText size={14} aria-hidden/>
                        <Chip size="sm" variant="secondary">
                            Logs
                        </Chip>
                      </span>
                                    </Tooltip.Trigger>
                                    <Tooltip.Content>查看日志尾部</Tooltip.Content>
                                </Tooltip>
                            </Tabs.Tab>
                            <Tabs.Tab id="wal" aria-label="WAL">
                                <Tooltip>
                                    <Tooltip.Trigger asChild>
                      <span className={styles.rowActions}>
                        <FileText size={14} aria-hidden/>
                        <Chip size="sm" variant="secondary">
                            WAL
                        </Chip>
                      </span>
                                    </Tooltip.Trigger>
                                    <Tooltip.Content>WAL 帧（调试）</Tooltip.Content>
                                </Tooltip>
                            </Tabs.Tab>
                        </Tabs.List>

                        <Tabs.Panel id="rows">
                            {!selectedTable ? (
                                <div style={{color: 'var(--foreground-muted)'}}>请选择一张表。</div>
                            ) : schemaQuery.isFetching ? (
                                <div style={{color: 'var(--foreground-muted)'}}>加载 schema…</div>
                            ) : schemaError ? (
                                <div style={{color: 'var(--danger)', whiteSpace: 'pre-wrap'}}>{schemaError}</div>
                            ) : (
                                <>
                                    <div className={styles.sectionRow}>
                                        <Input
                                            value={limitText}
                                            onChange={(e) => setLimitText(e.target.value)}
                                            placeholder="LIMIT"
                                            aria-label="LIMIT"
                                            style={{maxWidth: 140}}
                                            isOnSurface
                                        />
                                        <Input
                                            value={pkFilter}
                                            onChange={(e) => setPkFilter(e.target.value)}
                                            placeholder={`按主键过滤（${schemaQuery.data?.primaryKey}）`}
                                            aria-label="按主键过滤"
                                            style={{maxWidth: 320}}
                                            isOnSurface
                                        />
                                        <Button
                                            size="sm"
                                            variant="secondary"
                                            onPress={() => rowsQuery.refetch()}
                                            isDisabled={rowsQuery.isFetching || execMutation.isPending}
                                        >
                                            <RefreshCw size={16}/> 刷新
                                        </Button>
                                        <Button
                                            size="sm"
                                            variant="primary"
                                            onPress={openInsert}
                                            isDisabled={execMutation.isPending}
                                        >
                                            <Plus size={16}/> 插入
                                        </Button>
                                    </div>

                                    {rowsError ? <div style={{
                                        color: 'var(--danger)',
                                        whiteSpace: 'pre-wrap'
                                    }}>{rowsError}</div> : null}

                                    <div className={styles.tableWrap} data-testid="db-rows-table">
                                        <table className={styles.table}>
                                            <thead>
                                            <tr>
                                                {schemaQuery.data?.columns.map((c) => (
                                                    <th key={c.name} className={styles.th}>
                                                        {c.name}
                                                    </th>
                                                ))}
                                                <th className={styles.th}>操作</th>
                                            </tr>
                                            </thead>
                                            <tbody>
                                            {rowObjects.map((row, idx) => (
                                                <tr key={idx}>
                                                    {schemaQuery.data?.columns.map((c) => (
                                                        <td key={c.name} className={styles.td}>
                                                            <span className={styles.mono}>
                                                                {row[c.name] === null || row[c.name] === undefined ? '' : String(row[c.name])}
                                                            </span>
                                                        </td>
                                                    ))}
                                                    <td className={styles.td}>
                                                        <span className={styles.rowActions}>
                                                            <Button
                                                                size="sm"
                                                                variant="secondary"
                                                                onPress={() => openEdit(row)}
                                                                isDisabled={execMutation.isPending}
                                                            >
                                                                编辑
                                                            </Button>
                                                            <Button
                                                                size="sm"
                                                                variant="danger-soft"
                                                                onPress={() => deleteRow(row)}
                                                                isDisabled={execMutation.isPending}
                                                            >
                                                                <Trash2 size={16}/> 删除
                                                            </Button>
                                                        </span>
                                                    </td>
                                                </tr>
                                            ))}
                                            {!rowsQuery.isFetching && rowObjects.length === 0 ? (
                                                <tr>
                                                    <td className={styles.td}
                                                        colSpan={(schemaQuery.data?.columns.length ?? 0) + 1}>
                                                        <span style={{color: 'var(--foreground-muted)'}}>无数据。</span>
                                                    </td>
                                                </tr>
                                            ) : null}
                                            </tbody>
                                        </table>
                                    </div>
                                </>
                            )}
                        </Tabs.Panel>

                        <Tabs.Panel id="schema">
                            {!selectedTable ? (
                                <div style={{color: 'var(--foreground-muted)'}}>请选择一张表。</div>
                            ) : schemaQuery.isFetching ? (
                                <div style={{color: 'var(--foreground-muted)'}}>加载 schema…</div>
                            ) : schemaError ? (
                                <div style={{color: 'var(--danger)', whiteSpace: 'pre-wrap'}}>{schemaError}</div>
                            ) : schemaQuery.data ? (
                                <>
                                    <div className={styles.tableWrap}>
                                        <table className={styles.table}>
                                            <thead>
                                            <tr>
                                                <th className={styles.th}>列</th>
                                                <th className={styles.th}>类型</th>
                                                <th className={styles.th}>NULL</th>
                                            </tr>
                                            </thead>
                                            <tbody>
                                            {schemaQuery.data.columns.map((c) => (
                                                <tr key={c.name}>
                                                    <td className={styles.td}>
                                                        <span className={styles.mono}>{c.name}</span>
                                                        {c.name.toLowerCase() === schemaQuery.data?.primaryKey.toLowerCase() ? (
                                                            <Chip size="sm" variant="secondary" style={{marginLeft: 8}}>
                                                                PK
                                                            </Chip>
                                                        ) : null}
                                                    </td>
                                                    <td className={styles.td}>{c.type}</td>
                                                    <td className={styles.td}>{c.nullable ? 'YES' : 'NO'}</td>
                                                </tr>
                                            ))}
                                            </tbody>
                                        </table>
                                    </div>

                                    <div style={{height: 12}}/>

                                    <div className={styles.tableWrap}>
                                        <table className={styles.table}>
                                            <thead>
                                            <tr>
                                                <th className={styles.th}>索引</th>
                                                <th className={styles.th}>列</th>
                                                <th className={styles.th}>Unique</th>
                                            </tr>
                                            </thead>
                                            <tbody>
                                            {schemaQuery.data.indexes.length === 0 ? (
                                                <tr>
                                                    <td className={styles.td} colSpan={3}>
                                                        <span
                                                            style={{color: 'var(--foreground-muted)'}}>无二级索引。</span>
                                                    </td>
                                                </tr>
                                            ) : (
                                                schemaQuery.data.indexes.map((i) => (
                                                    <tr key={i.name}>
                                                        <td className={styles.td}>
                                                            <span className={styles.mono}>{i.name}</span>
                                                        </td>
                                                        <td className={styles.td}>
                                                            <span className={styles.mono}>{i.column}</span>
                                                        </td>
                                                        <td className={styles.td}>{i.unique ? 'YES' : 'NO'}</td>
                                                    </tr>
                                                ))
                                            )}
                                            </tbody>
                                        </table>
                                    </div>
                                </>
                            ) : null}
                        </Tabs.Panel>

                        <Tabs.Panel id="status">
                            {statusError ? <div
                                style={{color: 'var(--danger)', whiteSpace: 'pre-wrap'}}>{statusError}</div> : null}
                            {status ? (
                                <div style={{display: 'grid', gap: 10}}>
                                    <div className={styles.sectionRow}>
                                        <Chip size="sm" variant="secondary">
                                            pid: {status.processId}
                                        </Chip>
                                        <Chip size="sm" variant="secondary">
                                            tables: {status.tableCount}
                                        </Chip>
                                        <Chip size="sm" variant="secondary">
                                            size: {formatBytes(status.sizeBytes)}
                                        </Chip>
                                        <Chip size="sm" variant="secondary">
                                            lastSnapshotOffset: {status.lastSnapshotOffset}
                                        </Chip>
                                    </div>

                                    <div className={styles.tableWrap}>
                                        <table className={styles.table}>
                                            <tbody>
                                            <tr>
                                                <td className={styles.td} style={{width: 180}}>
                                                    DatabasePath
                                                </td>
                                                <td className={styles.td}>
                                                    <span className={styles.mono}>{status.databasePath}</span>
                                                </td>
                                            </tr>
                                            <tr>
                                                <td className={styles.td}>LockPath</td>
                                                <td className={styles.td}>
                                                    <span className={styles.mono}>{status.lockPath}</span>
                                                </td>
                                            </tr>
                                            <tr>
                                                <td className={styles.td}>StartedAt</td>
                                                <td className={styles.td}>{startedText}</td>
                                            </tr>
                                            </tbody>
                                        </table>
                                    </div>
                                </div>
                            ) : (
                                <div
                                    style={{color: 'var(--foreground-muted)'}}>{statusQuery.isFetching ? '加载中…' : '未获取到状态。'}</div>
                            )}
                        </Tabs.Panel>

                        <Tabs.Panel id="logs">
                            {logFilesError ? <div
                                style={{color: 'var(--danger)', whiteSpace: 'pre-wrap'}}>{logFilesError}</div> : null}

                            <div className={styles.sectionRow}>
                                <Input
                                    value={logLinesText}
                                    onChange={(e) => setLogLinesText(e.target.value)}
                                    placeholder="lines"
                                    aria-label="日志行数"
                                    style={{maxWidth: 140}}
                                    isOnSurface
                                />

                                <select
                                    value={logSelection ? `${logSelection.source}::${logSelection.name}` : ''}
                                    onChange={(e) => {
                                        const [source, name] = e.target.value.split('::')
                                        if (source && name) setLogSelection({source, name})
                                    }}
                                    style={{
                                        height: 36,
                                        padding: '0 10px',
                                        borderRadius: 10,
                                        border: '1px solid var(--separator)',
                                        background: 'var(--surface)',
                                        color: 'var(--foreground)',
                                        minWidth: 320,
                                    }}
                                    aria-label="选择日志文件"
                                >
                                    <option value="" disabled>
                                        选择日志…
                                    </option>
                                    {logOptions.map((f) => (
                                        <option key={`${f.source}::${f.name}`} value={`${f.source}::${f.name}`}>
                                            [{f.source}] {f.name}
                                        </option>
                                    ))}
                                </select>

                                <Button size="sm" variant="secondary" onPress={() => logFilesQuery.refetch()}
                                        isDisabled={logFilesQuery.isFetching}>
                                    <RefreshCw size={16}/> 刷新列表
                                </Button>
                                <Button size="sm" variant="secondary" onPress={() => tailQuery.refetch()}
                                        isDisabled={!logSelection || tailQuery.isFetching}>
                                    <RefreshCw size={16}/> 刷新内容
                                </Button>
                            </div>

                            {tailError ?
                                <div style={{color: 'var(--danger)', whiteSpace: 'pre-wrap'}}>{tailError}</div> : null}

                            <div className={styles.tableWrap} style={{padding: 10}}>
                                <pre className={styles.pre} data-testid="db-log-tail">
                                    {tailQuery.data?.content ?? (tailQuery.isFetching ? '加载中…' : '暂无内容')}
                                </pre>
                            </div>
                        </Tabs.Panel>

                        <Tabs.Panel id="wal">
                            <div className={styles.sectionRow}>
                                <Input
                                    value={framesLimitText}
                                    onChange={(e) => setFramesLimitText(e.target.value)}
                                    placeholder="limit"
                                    aria-label="WAL limit"
                                    style={{maxWidth: 140}}
                                    isOnSurface
                                />
                                <Button size="sm" variant="secondary" onPress={() => framesQuery.refetch()}
                                        isDisabled={framesQuery.isFetching}>
                                    <RefreshCw size={16}/> 刷新
                                </Button>
                            </div>

                            {framesError ? <div
                                style={{color: 'var(--danger)', whiteSpace: 'pre-wrap'}}>{framesError}</div> : null}

                            <div className={styles.tableWrap}>
                                <table className={styles.table} data-testid="db-wal-table">
                                    <thead>
                                    <tr>
                                        <th className={styles.th}>Offset</th>
                                        <th className={styles.th}>Type</th>
                                        <th className={styles.th}>TableId</th>
                                        <th className={styles.th}>Payload</th>
                                    </tr>
                                    </thead>
                                    <tbody>
                                    {(framesQuery.data ?? []).map((f: WalFrameInfoDto) => (
                                        <tr key={`${f.offset}-${f.type}-${f.tableId}`}>
                                            <td className={styles.td}>
                                                <span className={styles.mono}>{f.offset}</span>
                                            </td>
                                            <td className={styles.td}>
                                                <span className={styles.mono}>{f.type}</span>
                                            </td>
                                            <td className={styles.td}>
                                                <span className={styles.mono}>{f.tableId}</span>
                                            </td>
                                            <td className={styles.td}>
                                                <span className={styles.mono}>{f.payloadLength}</span>
                                            </td>
                                        </tr>
                                    ))}
                                    {!framesQuery.isFetching && (framesQuery.data ?? []).length === 0 ? (
                                        <tr>
                                            <td className={styles.td} colSpan={4}>
                                                <span
                                                    style={{color: 'var(--foreground-muted)'}}>无 WAL 帧（或尚未写入）。</span>
                                            </td>
                                        </tr>
                                    ) : null}
                                    </tbody>
                                </table>
                            </div>
                        </Tabs.Panel>
                    </Tabs>
                </Card.Content>
            </HudCard>

            {selectedTable && schemaQuery.data ? (
                <DbRowEditorDrawer
                    open={editorOpen}
                    mode={editorMode}
                    tableName={selectedTable}
                    schema={schemaQuery.data}
                    initialRow={editorRow}
                    onOpenChange={setEditorOpen}
                    onSubmit={submitEditor}
                />
            ) : null}
        </div>
    )
}
