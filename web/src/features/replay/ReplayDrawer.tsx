import type { Dispatch, SetStateAction } from 'react'
import { useEffect, useMemo, useRef, useState } from 'react'
import { useMutation, useQuery } from '@tanstack/react-query'
import { Button, Card, Dropdown, Switch } from '@heroui/react'
import { Clapperboard, Pause, Play, X } from 'lucide-react'
import dayjs from 'dayjs'
import toast from 'react-hot-toast'

import styles from '@/features/replay/ReplayDrawer.module.css'
import { hermesApi } from '@/shared/api/hermesApi'
import { ApiError } from '@/shared/api/http'
import type { SandboxSnapshotDto, VehiclePositionEventDto } from '@/shared/api/types'

type ReplayOverlayState = {
  enabled: boolean
  vehicleId: number | null
  positions: VehiclePositionEventDto[] | null
  cursorMs: number | null
  follow: boolean
}

function clamp(value: number, min: number, max: number) {
  return Math.min(max, Math.max(min, value))
}

function nearestIndexByTs(positions: VehiclePositionEventDto[], tsMs: number) {
  if (positions.length === 0) return 0
  let lo = 0
  let hi = positions.length - 1
  while (lo < hi) {
    const mid = Math.floor((lo + hi) / 2)
    if (positions[mid].tsMs < tsMs) lo = mid + 1
    else hi = mid
  }
  const i = lo
  if (i === 0) return 0
  const prev = positions[i - 1]
  const cur = positions[i]
  return Math.abs(prev.tsMs - tsMs) <= Math.abs(cur.tsMs - tsMs) ? i - 1 : i
}

export function ReplayDrawer({
  open,
  onOpenChange,
  scenarioId,
  simTimeMs,
  onSnapshotUpdate,
  overlay,
  onOverlayChange,
}: {
  open: boolean
  onOpenChange: (open: boolean) => void
  scenarioId: number | null
  simTimeMs: number | null
  onSnapshotUpdate: (snapshot: SandboxSnapshotDto) => void
  overlay: ReplayOverlayState
  onOverlayChange: Dispatch<SetStateAction<ReplayOverlayState>>
}) {
  const [rangeMinutes, setRangeMinutes] = useState(30)
  const [limit, setLimit] = useState(5000)
  const [playing, setPlaying] = useState(false)
  const [playSpeed, setPlaySpeed] = useState(4)
  const rafRef = useRef<number | null>(null)
  const lastRef = useRef<number | null>(null)
  const cursorMsRef = useRef<number | null>(null)

  const vehiclesQuery = useQuery({
    queryKey: ['vehicles', scenarioId],
    queryFn: hermesApi.getVehicles,
    enabled: !!scenarioId,
  })

  const selectedVehicle = useMemo(
    () => (vehiclesQuery.data ?? []).find((v) => v.id === overlay.vehicleId) ?? null,
    [overlay.vehicleId, vehiclesQuery.data],
  )

  const timeBounds = useMemo(() => {
    const positions = overlay.positions
    if (!positions || positions.length === 0) return null
    return { fromMs: positions[0].tsMs, toMs: positions[positions.length - 1].tsMs }
  }, [overlay.positions])

  const cursorIndex = useMemo(() => {
    if (!overlay.positions || overlay.positions.length === 0) return null
    if (!overlay.cursorMs) return 0
    return nearestIndexByTs(overlay.positions, overlay.cursorMs)
  }, [overlay.cursorMs, overlay.positions])

  const currentPosition = useMemo(() => {
    if (!overlay.positions || overlay.positions.length === 0) return null
    const idx = cursorIndex ?? 0
    return overlay.positions[clamp(idx, 0, overlay.positions.length - 1)]
  }, [cursorIndex, overlay.positions])

  const isPlaying = overlay.enabled && playing

  const enterReplayMutation = useMutation({
    mutationFn: async (vehicleId: number) => {
      const snap = await hermesApi.pauseSandbox()
      const toMs = simTimeMs ?? snap.simTimeMs ?? Date.now()
      const fromMs = toMs - rangeMinutes * 60_000
      const positions = await hermesApi.getVehicleReplayPositions(vehicleId, {
        scenarioId: scenarioId ?? undefined,
        fromMs,
        toMs,
        limit,
      })
      return { snap, positions }
    },
    onSuccess: ({ snap, positions }, vehicleId) => {
      onSnapshotUpdate(snap)
      if (positions.length === 0) {
        toast.error('No replay events yet. Start the sandbox to generate position logs.')
        onOverlayChange({ enabled: false, vehicleId, positions: null, cursorMs: null, follow: true })
        return
      }

      onOverlayChange({ enabled: true, vehicleId, positions, cursorMs: positions[0].tsMs, follow: true })
      setPlaying(false)
    },
    onError: (e) => {
      const message = e instanceof ApiError ? e.message : String(e)
      toast.error(message)
    },
  })

  useEffect(() => {
    cursorMsRef.current = overlay.cursorMs
  }, [overlay.cursorMs])

  useEffect(() => {
    if (!isPlaying) return
    if (!overlay.enabled) return
    if (!overlay.positions || overlay.positions.length === 0) return
    if (!timeBounds) return

    const endMs = timeBounds.toMs
    lastRef.current = null

    const tick = (now: number) => {
      const last = lastRef.current
      lastRef.current = now
      const dt = last ? now - last : 0
      if (dt <= 0) {
        rafRef.current = requestAnimationFrame(tick)
        return
      }

      const cur = cursorMsRef.current
      if (!cur) {
        setPlaying(false)
        return
      }

      const nextMs = Math.min(endMs, cur + dt * playSpeed)
      cursorMsRef.current = nextMs
      onOverlayChange((prev) => (prev.enabled ? { ...prev, cursorMs: nextMs } : prev))
      if (nextMs >= endMs) {
        setPlaying(false)
        return
      }

      rafRef.current = requestAnimationFrame(tick)
    }

    rafRef.current = requestAnimationFrame(tick)
    return () => {
      if (rafRef.current) cancelAnimationFrame(rafRef.current)
      rafRef.current = null
      lastRef.current = null
    }
  }, [isPlaying, onOverlayChange, overlay.cursorMs, overlay.enabled, overlay.positions, playSpeed, timeBounds])

  useEffect(() => {
    if (!open) return
    const onKeyDown = (e: KeyboardEvent) => {
      if (e.key === 'Escape') onOpenChange(false)
    }
    window.addEventListener('keydown', onKeyDown)
    return () => window.removeEventListener('keydown', onKeyDown)
  }, [onOpenChange, open])

  if (!open) return null

  const errorText =
    enterReplayMutation.error instanceof ApiError
      ? enterReplayMutation.error.message
      : enterReplayMutation.error
        ? String(enterReplayMutation.error)
        : null

  return (
    <div className={styles.backdrop} role="presentation" onClick={() => onOpenChange(false)} data-testid="replay-backdrop">
      <div
        className={styles.sheet}
        role="dialog"
        aria-modal="true"
        aria-label="Replay"
        onClick={(e) => e.stopPropagation()}
        data-testid="replay-drawer"
      >
        <Card variant="transparent">
          <Card.Header>
            <div className={styles.row}>
              <div style={{ display: 'grid', gap: 2 }}>
                <Card.Title>Replay</Card.Title>
                <Card.Description>Vehicle position events → timeline playback (pauses live simulation).</Card.Description>
              </div>
              <Button
                size="sm"
                variant="secondary"
                isIconOnly
                onPress={() => onOpenChange(false)}
                aria-label="Close replay"
                data-testid="replay-close"
              >
                <X size={16} />
              </Button>
            </div>
          </Card.Header>
        </Card>

        <div style={{ height: 12 }} />

        <Card>
          <Card.Header>
            <Card.Title>Load</Card.Title>
            <Card.Description>Select vehicle + range, then load into replay mode.</Card.Description>
          </Card.Header>
          <Card.Content style={{ display: 'grid', gap: 12 }}>
            {errorText ? <div style={{ color: 'var(--danger)', fontSize: 12 }}>{errorText}</div> : null}

            <div className={styles.controlsRow}>
              <Dropdown>
                <Dropdown.Trigger>
                  <Button size="sm" variant="secondary" isDisabled={!scenarioId || vehiclesQuery.isFetching}>
                    {overlay.vehicleId ? `Vehicle #${overlay.vehicleId}` : vehiclesQuery.isFetching ? 'Loading vehicles…' : 'Select vehicle'}
                  </Button>
                </Dropdown.Trigger>
                <Dropdown.Popover placement="top start">
                  <Dropdown.Menu
                    onAction={(key) => {
                      const id = Number(key)
                      if (!Number.isFinite(id)) return
                      onOverlayChange({ ...overlay, vehicleId: id })
                    }}
                  >
                    {(vehiclesQuery.data ?? []).map((v) => (
                      <Dropdown.Item key={String(v.id)} id={String(v.id)} textValue={v.name}>
                        <div style={{ display: 'flex', flexDirection: 'column', gap: 2 }}>
                          <strong style={{ fontSize: 13 }}>
                            #{v.id} {v.name}
                          </strong>
                          <span style={{ opacity: 0.7, fontSize: 12 }}>
                            {v.vehicleType} · {v.status}
                          </span>
                        </div>
                      </Dropdown.Item>
                    ))}
                  </Dropdown.Menu>
                </Dropdown.Popover>
              </Dropdown>

              <div className={styles.rangeRow}>
                {[5, 15, 30, 60].map((m) => (
                  <Button key={m} size="sm" variant={rangeMinutes === m ? 'primary' : 'secondary'} onPress={() => setRangeMinutes(m)}>
                    {m}m
                  </Button>
                ))}
                <span style={{ opacity: 0.7, fontSize: 12 }}>limit</span>
                <input
                  type="number"
                  min={100}
                  max={20000}
                  step={100}
                  value={limit}
                  onChange={(e) => setLimit(Number(e.target.value))}
                  className={styles.mono}
                  style={{
                    width: 110,
                    padding: '6px 8px',
                    border: '1px solid rgba(231, 236, 255, 0.12)',
                    borderRadius: 10,
                    background: 'rgba(11, 16, 32, 0.4)',
                    color: 'inherit',
                  }}
                />
              </div>

              <Button
                size="sm"
                variant="primary"
                onPress={() => overlay.vehicleId && enterReplayMutation.mutate(overlay.vehicleId)}
                isDisabled={!scenarioId || !overlay.vehicleId || enterReplayMutation.isPending}
              >
                <span style={{ display: 'inline-flex', gap: 6, alignItems: 'center' }}>
                  <Clapperboard size={16} /> {enterReplayMutation.isPending ? 'Loading…' : 'Enter Replay'}
                </span>
              </Button>
            </div>
          </Card.Content>
        </Card>

        <div style={{ height: 12 }} />

        <Card>
          <Card.Header>
            <Card.Title>Timeline</Card.Title>
            <Card.Description>
              {overlay.enabled && timeBounds ? (
                <span className={styles.mono}>
                  {dayjs(timeBounds.fromMs).format('HH:mm:ss')} → {dayjs(timeBounds.toMs).format('HH:mm:ss')} · {overlay.positions?.length ?? 0}{' '}
                  pts
                </span>
              ) : (
                'Load a vehicle first.'
              )}
            </Card.Description>
          </Card.Header>
          <Card.Content style={{ display: 'grid', gap: 10 }}>
            <div className={styles.controlsRow}>
              <div style={{ display: 'flex', gap: 8, alignItems: 'center', flexWrap: 'wrap' }}>
                <Button
                  size="sm"
                  variant={isPlaying ? 'secondary' : 'primary'}
                  onPress={() => setPlaying((v) => !v)}
                  isDisabled={!overlay.enabled || !overlay.positions || overlay.positions.length === 0}
                >
                  <span style={{ display: 'inline-flex', gap: 6, alignItems: 'center' }}>
                    {isPlaying ? <Pause size={16} /> : <Play size={16} />} {isPlaying ? 'Pause' : 'Play'}
                  </span>
                </Button>
                {[1, 2, 4, 8].map((s) => (
                  <Button key={s} size="sm" variant={playSpeed === s ? 'primary' : 'secondary'} onPress={() => setPlaySpeed(s)}>
                    ×{s}
                  </Button>
                ))}
              </div>

              <div style={{ display: 'flex', gap: 10, alignItems: 'center' }}>
                <Switch
                  isSelected={overlay.follow}
                  onChange={(v) => onOverlayChange({ ...overlay, follow: v })}
                  aria-label="Follow replay marker"
                >
                  <span style={{ fontSize: 12, opacity: 0.85 }}>Follow camera</span>
                </Switch>
                <Button
                  size="sm"
                  variant="danger-soft"
                  onPress={() => {
                    setPlaying(false)
                    onOverlayChange({ enabled: false, vehicleId: null, positions: null, cursorMs: null, follow: true })
                  }}
                  isDisabled={!overlay.enabled}
                >
                  Exit
                </Button>
              </div>
            </div>

            <input
              className={styles.slider}
              type="range"
              min={0}
              max={overlay.positions ? Math.max(0, overlay.positions.length - 1) : 0}
              value={cursorIndex ?? 0}
              onChange={(e) => {
                const idx = Number(e.target.value)
                const positions = overlay.positions
                if (!positions || positions.length === 0) return
                const p = positions[clamp(idx, 0, positions.length - 1)]
                setPlaying(false)
                onOverlayChange({ ...overlay, cursorMs: p.tsMs })
              }}
              disabled={!overlay.enabled || !overlay.positions || overlay.positions.length === 0}
            />

            <div style={{ display: 'flex', justifyContent: 'space-between', gap: 10, fontSize: 12, opacity: 0.9 }}>
              <span className={styles.mono}>
                {currentPosition ? dayjs(currentPosition.tsMs).format('HH:mm:ss') : '--:--:--'}
              </span>
              <span className={styles.mono}>
                {currentPosition ? `${currentPosition.lng.toFixed(5)}, ${currentPosition.lat.toFixed(5)}` : ''}
              </span>
              <span className={styles.mono}>
                {selectedVehicle ? `${selectedVehicle.name} · ${currentPosition?.status ?? ''}` : ''}
              </span>
            </div>
          </Card.Content>
        </Card>
      </div>
    </div>
  )
}
