/** 场景选择器：列出场景并触发加载/重置沙盘。 */
import {useEffect} from 'react'
import {createPortal} from 'react-dom'
import {Button, Card} from '@heroui/react'
import {X} from 'lucide-react'

import styles from '@/features/scenarios/ScenarioPicker.module.css'

export type ScenarioSummary = {
    id: number
    name: string
    description: string
}

export function ScenarioPicker({
                                   open,
                                   onOpenChange,
                                   scenarios,
                                   loading,
                                   error,
                                   onRetry,
                                   onSelect,
                               }: {
    open: boolean
    onOpenChange: (open: boolean) => void
    scenarios: ScenarioSummary[]
    loading: boolean
    error: string | null
    onRetry?: () => void
    onSelect: (scenarioId: number) => void
}) {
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
             data-testid="scenario-picker-backdrop">
            <div
                className={styles.panel}
                role="dialog"
                aria-modal="true"
                aria-label="选择场景"
                onClick={(e) => e.stopPropagation()}
                data-testid="scenario-picker"
            >
                <Card variant="transparent">
                    <Card.Header>
                        <div className={styles.headerRow}>
                            <div style={{display: 'grid', gap: 2}}>
                                <Card.Title>选择场景</Card.Title>
                                <Card.Description>载入剧本数据并重置沙盘状态。</Card.Description>
                            </div>
                            <Button size="sm" variant="secondary" isIconOnly aria-label="关闭"
                                    onPress={() => onOpenChange(false)} data-testid="scenario-picker-close">
                                <X size={16}/>
                            </Button>
                        </div>
                    </Card.Header>
                </Card>

                <div style={{height: 12}}/>

                <Card>
                    <Card.Content className={styles.list}>
                        {loading ? <div style={{opacity: 0.8}}>加载中…</div> : null}
                        {error ? (
                            <div style={{display: 'grid', gap: 8}}>
                                <div style={{color: 'var(--danger)', whiteSpace: 'pre-wrap'}}>{error}</div>
                                {onRetry ? (
                                    <Button size="sm" variant="secondary" onPress={() => onRetry()}>
                                        重试
                                    </Button>
                                ) : null}
                            </div>
                        ) : null}

                        {!loading && !error && scenarios.length === 0 ?
                            <div style={{opacity: 0.75}}>暂无可用场景</div> : null}

                        {!loading && !error
                            ? scenarios.map((s) => (
                                <button
                                    key={s.id}
                                    className={styles.scenarioButton}
                                    type="button"
                                    disabled={loading}
                                    aria-label={`载入场景：${s.name}`}
                                    onClick={() => onSelect(s.id)}
                                    data-testid={`scenario-item-${s.id}`}
                                >
                    <span className={styles.scenarioMeta}>
                      <strong className={styles.scenarioTitle}>{s.name}</strong>
                      <span className={styles.scenarioDesc}>{s.description}</span>
                    </span>
                                </button>
                            ))
                            : null}
                    </Card.Content>
                </Card>
            </div>
        </div>
    )

    return body ? createPortal(content, body) : content
}
