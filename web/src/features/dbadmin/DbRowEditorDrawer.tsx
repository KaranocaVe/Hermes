/** 行编辑 Drawer：用于生成/执行 INSERT/UPDATE 等 SQL。 */
import {useEffect, useMemo, useState} from 'react'
import {createPortal} from 'react-dom'
import {Button, Card, Input, Switch} from '@heroui/react'

import type {DbTableSchemaDto} from '@/shared/api/types'
import styles from '@/features/dbadmin/DbRowEditorDrawer.module.css'

type FieldState = {
    isNull: boolean
    raw: string
    boolValue: boolean
}

function toFieldState(type: string, value: unknown, nullable: boolean): FieldState {
    if (value === null || value === undefined) {
        return {isNull: nullable, raw: '', boolValue: false}
    }
    if (type.toUpperCase() === 'BOOL') {
        if (typeof value === 'boolean') return {isNull: false, raw: '', boolValue: value}
        const text = String(value).trim().toLowerCase()
        if (text === 'true' || text === '1') return {isNull: false, raw: '', boolValue: true}
        if (text === 'false' || text === '0') return {isNull: false, raw: '', boolValue: false}
        return {isNull: false, raw: '', boolValue: Boolean(value)}
    }
    return {isNull: false, raw: String(value), boolValue: false}
}

export function DbRowEditorDrawer({
                                      open,
                                      mode,
                                      tableName,
                                      schema,
                                      initialRow,
                                      onOpenChange,
                                      onSubmit,
                                  }: {
    open: boolean
    mode: 'insert' | 'update'
    tableName: string
    schema: DbTableSchemaDto
    initialRow: Record<string, unknown> | null
    onOpenChange: (open: boolean) => void
    onSubmit: (values: Record<string, unknown>) => void
}) {
    const [error, setError] = useState<string | null>(null)

    const initialValueFor = (col: DbTableSchemaDto['columns'][number]) => {
        const v = initialRow ? initialRow[col.name] : null
        return toFieldState(col.type, v, col.nullable)
    }

    const initialState = useMemo(() => {
        const map: Record<string, FieldState> = {}
        for (const col of schema.columns) {
            map[col.name] = initialValueFor(col)
        }
        return map
    }, [initialRow, schema.columns])

    const [fields, setFields] = useState<Record<string, FieldState>>(initialState)

    useEffect(() => {
        if (!open) return
        setFields(initialState)
        setError(null)
    }, [initialState, open])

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

    const submit = () => {
        const values: Record<string, unknown> = {}
        for (const col of schema.columns) {
            const state = fields[col.name] ?? initialValueFor(col)
            if (!col.nullable && state.isNull) {
                setError(`列 ${col.name} 不能为空。`)
                return
            }

            if (state.isNull) {
                values[col.name] = null
                continue
            }

            if (col.type.toUpperCase() === 'BOOL') {
                values[col.name] = state.boolValue
                continue
            }

            values[col.name] = state.raw
        }

        setError(null)
        onSubmit(values)
    }

    const content = (
        <div className={styles.backdrop} role="presentation" onClick={() => onOpenChange(false)}
             data-testid="db-row-editor-backdrop">
            <div className={styles.drawer} role="dialog" aria-modal="true" aria-label="行编辑"
                 onClick={(e) => e.stopPropagation()}>
                <Card>
                    <Card.Header>
                        <Card.Title>{mode === 'insert' ? '插入行' : '编辑行'}</Card.Title>
                        <Card.Description>
                            表：{tableName}（主键：{schema.primaryKey}）
                        </Card.Description>
                    </Card.Header>
                </Card>

                <div style={{height: 12}}/>

                <Card>
                    <Card.Header>
                        <Card.Title>字段</Card.Title>
                        <Card.Description>DATETIME 使用 Unix 毫秒；STRING 需要保存时会自动转义。</Card.Description>
                    </Card.Header>
                    <Card.Content>
                        <div className={styles.grid}>
                            {schema.columns.map((col) => {
                                const state = fields[col.name] ?? initialValueFor(col)
                                const isPk = col.name.toLowerCase() === schema.primaryKey.toLowerCase()
                                const lockPk = mode === 'update' && isPk
                                const label = `${col.name}${isPk ? ' (PK)' : ''}`
                                const type = col.type.toUpperCase()

                                return (
                                    <div key={col.name} className={styles.row}>
                                        <div className={styles.label} title={label}>
                                            {label} · {type}
                                            {col.nullable ? '' : ' · NOT NULL'}
                                        </div>
                                        <div>
                                            <div style={{display: 'flex', gap: 10, alignItems: 'center'}}>
                                                {type === 'BOOL' ? (
                                                    <Switch
                                                        isSelected={state.boolValue}
                                                        onChange={(v) =>
                                                            setFields((prev) => {
                                                                const current = prev[col.name] ?? initialValueFor(col)
                                                                return {
                                                                    ...prev,
                                                                    [col.name]: {
                                                                        ...current,
                                                                        boolValue: v,
                                                                        isNull: false
                                                                    }
                                                                }
                                                            })
                                                        }
                                                        isDisabled={state.isNull || lockPk}
                                                    >
                                                        {state.boolValue ? 'TRUE' : 'FALSE'}
                                                    </Switch>
                                                ) : (
                                                    <Input
                                                        value={state.raw}
                                                        onChange={(e) =>
                                                            setFields((prev) => {
                                                                const current = prev[col.name] ?? initialValueFor(col)
                                                                return {
                                                                    ...prev,
                                                                    [col.name]: {
                                                                        ...current,
                                                                        raw: e.target.value,
                                                                        isNull: false
                                                                    }
                                                                }
                                                            })
                                                        }
                                                        placeholder={type === 'STRING' ? '文本' : type === 'DATETIME' ? 'Unix ms' : '数值'}
                                                        type={type === 'STRING' ? 'text' : 'text'}
                                                        disabled={state.isNull || lockPk}
                                                        aria-label={label}
                                                        isOnSurface
                                                    />
                                                )}

                                                {col.nullable && !lockPk ? (
                                                    <Button
                                                        size="sm"
                                                        variant={state.isNull ? 'primary' : 'secondary'}
                                                        onPress={() =>
                                                            setFields((prev) => {
                                                                const current = prev[col.name] ?? initialValueFor(col)
                                                                return {
                                                                    ...prev,
                                                                    [col.name]: {...current, isNull: !current.isNull}
                                                                }
                                                            })
                                                        }
                                                    >
                                                        NULL
                                                    </Button>
                                                ) : null}
                                            </div>
                                        </div>
                                    </div>
                                )
                            })}
                        </div>
                    </Card.Content>
                    <Card.Footer style={{display: 'flex', gap: 8, justifyContent: 'flex-end'}}>
                        <Button variant="secondary" onPress={() => onOpenChange(false)}>
                            取消
                        </Button>
                        <Button variant="primary" onPress={submit} data-testid="db-row-editor-submit">
                            {mode === 'insert' ? '插入' : '保存'}
                        </Button>
                    </Card.Footer>
                </Card>

                {error ? (
                    <>
                        <div style={{height: 12}}/>
                        <Card>
                            <Card.Header>
                                <Card.Title>错误</Card.Title>
                                <Card.Description>请修正后重试。</Card.Description>
                            </Card.Header>
                            <Card.Content>
                                <div style={{color: 'var(--danger)', whiteSpace: 'pre-wrap'}}
                                     data-testid="db-row-editor-error">
                                    {error}
                                </div>
                            </Card.Content>
                        </Card>
                    </>
                ) : null}
            </div>
        </div>
    )

    return body ? createPortal(content, body) : content
}
