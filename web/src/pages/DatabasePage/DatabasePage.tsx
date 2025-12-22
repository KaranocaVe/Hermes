import {useEffect, useRef, useState} from 'react'
import {Button, Card, Tooltip} from '@heroui/react'
import {ArrowLeft, Terminal} from 'lucide-react'
import {useNavigate} from 'react-router-dom'

import styles from '@/pages/DatabasePage/DatabasePage.module.css'
import {DbDetailsPanel} from '@/features/dbadmin/DbDetailsPanel'
import {DbTablesPanel} from '@/features/dbadmin/DbTablesPanel'
import {SqlDrawer} from '@/features/sql/SqlDrawer'
import {MapViewport} from '@/shared/map/MapViewport'
import {HudCard} from '@/shared/ui/HudCard'

export function DatabasePage() {
    const navigate = useNavigate()
    const [selectedTable, setSelectedTable] = useState<string | null>(null)
    const [sqlOpen, setSqlOpen] = useState(false)
    const sqlOpenRef = useRef(sqlOpen)

    useEffect(() => {
        sqlOpenRef.current = sqlOpen
    }, [sqlOpen])

    useEffect(() => {
        const onKeyDown = (e: KeyboardEvent) => {
            const meta = e.metaKey || e.ctrlKey
            if (meta && e.key.toLowerCase() === 'l') {
                e.preventDefault()
                if (!sqlOpenRef.current) {
                    sqlOpenRef.current = true
                    setSqlOpen(true)
                }
            }
        }
        window.addEventListener('keydown', onKeyDown)
        return () => window.removeEventListener('keydown', onKeyDown)
    }, [])

    return (
        <div className={styles.root} data-testid="database-page">
            <MapViewport
                scenarioId={null}
                bbox={null}
                snapshot={null}
                nodes={null}
                mapMode="2d"
                showRoads={false}
                replay={null}
                selectedItemId={null}
                selectedVehicleId={null}
                selectedNodeId={null}
                followSelectedVehicle={false}
            />

            <div className={styles.hudLayer}>
                <div className={styles.hudTop}>
                    <HudCard>
                        <Card.Content className={styles.topBar}>
                            <div className={styles.topBarLeft}>
                                <Button size="sm" variant="secondary" onPress={() => navigate('/sandbox')} aria-label="返回沙盘">
                                    <ArrowLeft size={16}/> 沙盘
                                </Button>
                                <div className={styles.title}>数据库管理</div>
                                {selectedTable ? (
                                    <div style={{color: 'var(--foreground-muted)', fontSize: 12, minWidth: 0, overflow: 'hidden', textOverflow: 'ellipsis'}}>
                                        当前表：{selectedTable}
                                    </div>
                                ) : null}
                            </div>
                            <div className={styles.topBarRight}>
                                <Tooltip>
                                    <Tooltip.Trigger asChild>
                                        <Button
                                            size="sm"
                                            variant="secondary"
                                            isIconOnly
                                            onPress={() => setSqlOpen(true)}
                                            aria-label="打开 SQL 控制台"
                                            data-testid="open-sql"
                                        >
                                            <Terminal size={16}/>
                                        </Button>
                                    </Tooltip.Trigger>
                                    <Tooltip.Content>SQL（⌘/Ctrl+L）</Tooltip.Content>
                                </Tooltip>
                            </div>
                        </Card.Content>
                    </HudCard>
                </div>

                <div className={styles.panelLeft}>
                    <DbTablesPanel selectedTable={selectedTable} onSelectTable={setSelectedTable}/>
                </div>

                <div className={styles.panelRight}>
                    <DbDetailsPanel selectedTable={selectedTable}/>
                </div>
            </div>

            <SqlDrawer open={sqlOpen} onOpenChange={setSqlOpen}/>
        </div>
    )
}

