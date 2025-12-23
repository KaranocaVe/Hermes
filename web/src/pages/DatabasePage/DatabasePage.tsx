/** 数据库页：提供表浏览/编辑与 DbWorker 状态查看。 */
import {useEffect, useRef, useState} from 'react'
import {Button, Card, Tooltip} from '@heroui/react'
import {ArrowLeft, Moon, Sun, Terminal} from 'lucide-react'
import {useNavigate} from 'react-router-dom'

import styles from '@/pages/DatabasePage/DatabasePage.module.css'
import {DbDetailsPanel} from '@/features/dbadmin/DbDetailsPanel'
import {DbTablesPanel} from '@/features/dbadmin/DbTablesPanel'
import {SqlDrawer} from '@/features/sql/SqlDrawer'
import {MapViewport} from '@/shared/map/MapViewport'
import {HudCard} from '@/shared/ui/HudCard'
import {useTheme} from '@/shared/theme/useTheme'

export function DatabasePage() {
    const navigate = useNavigate()
    const {theme, toggleTheme} = useTheme()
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
                                <Button size="sm" variant="secondary" onPress={() => navigate('/sandbox')}
                                        aria-label="返回沙盘">
                                    <ArrowLeft size={16}/> 沙盘
                                </Button>
                                <div className={styles.title}>数据库管理</div>
                                {selectedTable ? (
                                    <div style={{
                                        color: 'var(--foreground-muted)',
                                        fontSize: 12,
                                        minWidth: 0,
                                        overflow: 'hidden',
                                        textOverflow: 'ellipsis'
                                    }}>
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
                                <Tooltip>
                                    <Tooltip.Trigger asChild>
                                        <Button
                                            size="sm"
                                            variant="secondary"
                                            isIconOnly
                                            onPress={toggleTheme}
                                            aria-label="切换主题"
                                            data-testid="toggle-theme"
                                        >
                                            {theme === 'dark' ? <Moon size={16}/> : <Sun size={16}/>}
                                        </Button>
                                    </Tooltip.Trigger>
                                    <Tooltip.Content>{theme === 'dark' ? '夜间模式（点击切换日间）' : '日间模式（点击切换夜间）'}</Tooltip.Content>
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
