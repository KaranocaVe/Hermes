/** SQL Drawer：内嵌在沙盘页的 SQL 控制台（脚本执行 + 结果展示）。 */
import {useEffect, useState} from 'react'
import {createPortal} from 'react-dom'
import {useMutation} from '@tanstack/react-query'
import {Button, Card} from '@heroui/react'

import {ApiError} from '@/shared/api/http'
import {hermesApi} from '@/shared/api/hermesApi'
import type {SqlResponse} from '@/shared/api/types'
import styles from '@/features/sql/SqlDrawer.module.css'

function SqlResultView({response}: { response: SqlResponse }) {
    if (!response.success) {
        return <div data-testid="sql-result-error">SQL 执行失败。</div>
    }

    if (!response.resultSet) {
        return <div data-testid="sql-result-affected">影响行数：{response.affectedRows}</div>
    }

    return (
        <div style={{overflow: 'auto'}} data-testid="sql-result-table">
            <table style={{width: '100%', borderCollapse: 'collapse'}}>
                <thead>
                <tr>
                    {response.resultSet.columns.map((c) => (
                        <th key={c}
                            style={{textAlign: 'left', borderBottom: '1px solid var(--separator)', padding: '8px 6px'}}>
                            {c}
                        </th>
                    ))}
                </tr>
                </thead>
                <tbody>
                {response.resultSet.rows.map((row, rowIndex) => (
                    <tr key={rowIndex}>
                        {row.map((cell, colIndex) => (
                            <td key={colIndex} style={{borderBottom: '1px solid var(--separator)', padding: '8px 6px'}}>
                                {cell?.value === null || cell?.value === undefined ? '' : String(cell.value)}
                            </td>
                        ))}
                    </tr>
                ))}
                </tbody>
            </table>
        </div>
    )
}

export function SqlDrawer({open, onOpenChange}: { open: boolean; onOpenChange: (open: boolean) => void }) {
    const [sql, setSql] = useState('SELECT * FROM items LIMIT 10;')
    const [lastResponse, setLastResponse] = useState<SqlResponse | null>(null)
    const [lastError, setLastError] = useState<string | null>(null)

    const runMutation = useMutation({
        mutationFn: async () => hermesApi.execSql(sql),
        onSuccess: (response) => {
            setLastResponse(response)
            setLastError(null)
        },
        onError: (e) => {
            const message = e instanceof ApiError ? e.message : String(e)
            setLastError(message)
            setLastResponse(null)
        },
    })

    useEffect(() => {
        if (!open) return
        const onKeyDown = (e: KeyboardEvent) => {
            if (e.key === 'Escape') onOpenChange(false)
        }
        window.addEventListener('keydown', onKeyDown)
        return () => window.removeEventListener('keydown', onKeyDown)
    }, [onOpenChange, open])

    if (!open) return null

    const body = typeof document !== 'undefined' ? document.body : null
    const content = (
        <div className={styles.backdrop} role="presentation" onClick={() => onOpenChange(false)}
             data-testid="sql-drawer-backdrop">
            <div
                className={styles.drawer}
                role="dialog"
                aria-modal="true"
                aria-label="SQL 控制台"
                onClick={(e) => e.stopPropagation()}
                data-testid="sql-drawer"
            >
                <Card>
                    <Card.Header>
                        <Card.Title>SQL 控制台</Card.Title>
                        <Card.Description>通过 `/api/sql` 对 HermesDB 执行 SQL。</Card.Description>
                    </Card.Header>
                </Card>

                <div style={{height: 12}}/>

                <Card>
                    <Card.Header>
                        <Card.Title>SQL</Card.Title>
                        <Card.Description>支持 DDL / DML / SELECT（直接对 HermesDB 执行）。</Card.Description>
                    </Card.Header>
                    <Card.Content>
            <textarea
                aria-label="SQL 输入"
                value={sql}
                onChange={(e) => setSql(e.target.value)}
                spellCheck={false}
                data-testid="sql-input"
                style={{
                    width: '100%',
                    minHeight: 160,
                    resize: 'vertical',
                    padding: 10,
                    fontFamily: 'ui-monospace, SFMono-Regular, Menlo, Monaco, Consolas, "Liberation Mono", "Courier New", monospace',
                    border: '1px solid var(--separator)',
                    borderRadius: 8,
                    background: 'var(--surface)',
                    color: 'var(--foreground)',
                }}
            />
                    </Card.Content>
                    <Card.Footer style={{display: 'flex', gap: 8, justifyContent: 'flex-end'}}>
                        <Button variant="secondary" onPress={() => onOpenChange(false)} data-testid="sql-close">
                            关闭
                        </Button>
                        <Button variant="primary" onPress={() => runMutation.mutate()}
                                isDisabled={runMutation.isPending} data-testid="sql-run">
                            {runMutation.isPending ? '执行中…' : '执行'}
                        </Button>
                    </Card.Footer>
                </Card>

                <div style={{height: 12}}/>

                <Card>
                    <Card.Header>
                        <Card.Title>结果</Card.Title>
                        <Card.Description>{lastError ? '错误' : lastResponse ? '成功' : '执行后在此查看输出。'}</Card.Description>
                    </Card.Header>
                    <Card.Content>
                        {lastError ? (
                            <div data-testid="sql-last-error" style={{color: 'var(--danger)', whiteSpace: 'pre-wrap'}}>
                                {lastError}
                            </div>
                        ) : null}
                        {lastResponse ? <SqlResultView response={lastResponse}/> : null}
                    </Card.Content>
                </Card>
            </div>
        </div>
    )

    return body ? createPortal(content, body) : content
}
