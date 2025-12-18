import { useEffect, useState } from 'react'
import { useMutation } from '@tanstack/react-query'
import { Button, Card } from '@heroui/react'

import { ApiError } from '@/shared/api/http'
import { hermesApi } from '@/shared/api/hermesApi'
import type { SqlResponse } from '@/shared/api/types'
import styles from '@/features/sql/SqlDrawer.module.css'

function SqlResultView({ response }: { response: SqlResponse }) {
  if (!response.success) {
    return <div>SQL failed.</div>
  }

  if (!response.resultSet) {
    return <div>Affected rows: {response.affectedRows}</div>
  }

  return (
    <div style={{ overflow: 'auto' }}>
      <table style={{ width: '100%', borderCollapse: 'collapse' }}>
        <thead>
          <tr>
            {response.resultSet.columns.map((c) => (
              <th key={c} style={{ textAlign: 'left', borderBottom: '1px solid var(--separator)', padding: '8px 6px' }}>
                {c}
              </th>
            ))}
          </tr>
        </thead>
        <tbody>
          {response.resultSet.rows.map((row, rowIndex) => (
            <tr key={rowIndex}>
              {row.map((cell, colIndex) => (
                <td key={colIndex} style={{ borderBottom: '1px solid var(--separator)', padding: '8px 6px' }}>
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

export function SqlDrawer({ open, onOpenChange }: { open: boolean; onOpenChange: (open: boolean) => void }) {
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

  return (
    <div className={styles.backdrop} role="presentation" onClick={() => onOpenChange(false)}>
      <div
        className={styles.drawer}
        role="dialog"
        aria-modal="true"
        aria-label="SQL Console"
        onClick={(e) => e.stopPropagation()}
      >
        <Card>
          <Card.Header>
            <Card.Title>SQL Console</Card.Title>
            <Card.Description>Runs against HermesDB via `/api/sql`.</Card.Description>
          </Card.Header>
        </Card>

        <div style={{ height: 12 }} />

        <Card>
          <Card.Header>
            <Card.Title>Query</Card.Title>
            <Card.Description>Directly execute HermesDB SQL (DDL/DML/SELECT).</Card.Description>
          </Card.Header>
          <Card.Content>
            <textarea
              value={sql}
              onChange={(e) => setSql(e.target.value)}
              spellCheck={false}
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
          <Card.Footer style={{ display: 'flex', gap: 8, justifyContent: 'flex-end' }}>
            <Button variant="secondary" onPress={() => onOpenChange(false)}>
              Close
            </Button>
            <Button variant="primary" onPress={() => runMutation.mutate()} isDisabled={runMutation.isPending}>
              {runMutation.isPending ? 'Running…' : 'Run'}
            </Button>
          </Card.Footer>
        </Card>

        <div style={{ height: 12 }} />

        <Card>
          <Card.Header>
            <Card.Title>Result</Card.Title>
            <Card.Description>{lastError ? 'Error' : lastResponse ? 'Success' : 'Run a query to see output.'}</Card.Description>
          </Card.Header>
          <Card.Content>
            {lastError ? <div style={{ color: 'var(--danger)', whiteSpace: 'pre-wrap' }}>{lastError}</div> : null}
            {lastResponse ? <SqlResultView response={lastResponse} /> : null}
          </Card.Content>
        </Card>
      </div>
    </div>
  )
}
