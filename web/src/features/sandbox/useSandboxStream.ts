/** 使用 EventSource 订阅后端 /api/sandbox/stream，并把快照写入 store。 */
import {useEffect} from 'react'

import type {SandboxSnapshotDto} from '@/shared/api/types'
import {useSandboxStore} from '@/features/sandbox/sandboxStore'

export function useSandboxStream(scenarioId: number | null) {
    const setSnapshot = useSandboxStore((s) => s.setSnapshot)
    const setConnection = useSandboxStore((s) => s.setConnection)

    useEffect(() => {
        if (!scenarioId) return

        setConnection('connecting')
        const source = new EventSource('/api/sandbox/stream')

        const onSnapshot = (e: MessageEvent<string>) => {
            try {
                const snapshot = JSON.parse(e.data) as SandboxSnapshotDto
                setSnapshot(snapshot)
            } catch {
                // ignore malformed message
            }
        }

        const onOpen = () => setConnection('connected')
        const onError = () => setConnection('error')

        source.addEventListener('snapshot', onSnapshot as EventListener)
        source.addEventListener('open', onOpen as EventListener)
        source.addEventListener('error', onError as EventListener)

        return () => {
            source.removeEventListener('snapshot', onSnapshot as EventListener)
            source.removeEventListener('open', onOpen as EventListener)
            source.removeEventListener('error', onError as EventListener)
            source.close()
            setConnection('disconnected')
        }
    }, [scenarioId, setConnection, setSnapshot])
}
