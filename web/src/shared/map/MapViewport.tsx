/** MapViewport：封装 MapLibre 地图舞台（2D/3D、车辆/路线/事件层与交互）。 */
import {useCallback, useEffect, useMemo, useRef, useState} from 'react'
import maplibregl, {
    type LngLatLike,
    type Map as MapLibreMap,
    type MapGeoJSONFeature,
    type MapLayerMouseEvent,
    type MapMouseEvent,
} from 'maplibre-gl'

import type {
    Bbox,
    LngLat,
    NodeDto,
    SandboxLatestEventDto,
    SandboxSnapshotDto,
    SandboxVehicleSnapshotDto,
    VehiclePositionEventDto,
} from '@/shared/api/types'
import {PLAN_TYPES, VEHICLE_STATUSES} from '@/shared/domain/constants'
import {nodeKindLabel, planTypeLabel, vehicleStatusLabel, yesNoLabel} from '@/shared/i18n/labels'
import {
    bboxOfLngLatPoints,
    bboxToPolygon,
    buildMapHoverTooltip,
    disable3d,
    enable3d,
    getDefaultStyleUrl,
    lerp,
    safeBoolean,
    safeNumber,
    safeString,
    toVehicleMap,
} from '@/shared/map/mapViewportUtils'
import {useTheme} from '@/shared/theme/useTheme'

type FeatureCollection = {
    type: 'FeatureCollection'
    features: Array<{
        type: 'Feature'
        id?: number | string
        geometry: { type: string; coordinates: unknown }
        properties?: Record<string, unknown>
    }>
}

type VehicleFeature = {
    type: 'Feature'
    id: number
    geometry: { type: 'Point'; coordinates: [number, number] }
    properties: {
        id: number
        status: string
        currentItemId: number | null
    }
}

type VehicleFeatureCollection = {
    type: 'FeatureCollection'
    features: VehicleFeature[]
}

export type MapMode = '2d' | '3d'

type ReplayOverlay = {
    positions: VehiclePositionEventDto[] | null
    cursorMs: number | null
    follow: boolean
}

type AdHocRouteOverlay = {
    start: LngLat | null
    end: LngLat | null
    polyline: LngLat[] | null
}

function emptyFc(): FeatureCollection {
    return {type: 'FeatureCollection', features: []}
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

type VehicleAnimState = {
    from: Map<number, SandboxVehicleSnapshotDto>
    to: Map<number, SandboxVehicleSnapshotDto>
    startRealMs: number
    durationMs: number
}

type VehicleRenderEntry = {
    feature: VehicleFeature
    updateGeometry: { id: number; newGeometry: VehicleFeature['geometry'] }
}

type AttentionEffect =
    | {
    kind: 'pulse'
    id: string
    lng: number
    lat: number
    color: string
    startRealMs: number
    durationMs: number
}
    | {
    kind: 'route'
    id: string
    polyline: LngLat[]
    color: string
    startRealMs: number
    durationMs: number
}

function clamp(value: number, min: number, max: number) {
    return Math.min(max, Math.max(min, value))
}

function wrapBearing(deg: number) {
    const v = deg % 360
    return v < 0 ? v + 360 : v
}

function lerpAngleDegrees(from: number, to: number, t: number) {
    const a = wrapBearing(from)
    const b = wrapBearing(to)
    let delta = b - a
    if (delta > 180) delta -= 360
    if (delta < -180) delta += 360
    return wrapBearing(a + delta * t)
}

function bearingDegrees(lng1: number, lat1: number, lng2: number, lat2: number) {
    const toRad = (d: number) => (d * Math.PI) / 180
    const toDeg = (r: number) => (r * 180) / Math.PI
    const φ1 = toRad(lat1)
    const φ2 = toRad(lat2)
    const Δλ = toRad(lng2 - lng1)
    const y = Math.sin(Δλ) * Math.cos(φ2)
    const x = Math.cos(φ1) * Math.sin(φ2) - Math.sin(φ1) * Math.cos(φ2) * Math.cos(Δλ)
    const θ = Math.atan2(y, x)
    return wrapBearing(toDeg(θ))
}

function destinationLngLat(lng: number, lat: number, bearingDeg: number, distanceMeters: number) {
    const R = 6_371_008.8
    const toRad = (d: number) => (d * Math.PI) / 180
    const toDeg = (r: number) => (r * 180) / Math.PI
    const δ = distanceMeters / R
    const θ = toRad(bearingDeg)
    const φ1 = toRad(lat)
    const λ1 = toRad(lng)

    const sinφ1 = Math.sin(φ1)
    const cosφ1 = Math.cos(φ1)
    const sinδ = Math.sin(δ)
    const cosδ = Math.cos(δ)

    const sinφ2 = sinφ1 * cosδ + cosφ1 * sinδ * Math.cos(θ)
    const φ2 = Math.asin(Math.max(-1, Math.min(1, sinφ2)))
    const y = Math.sin(θ) * sinδ * cosφ1
    const x = cosδ - sinφ1 * sinφ2
    const λ2 = λ1 + Math.atan2(y, x)

    return {lng: toDeg(λ2), lat: toDeg(φ2)}
}

export function MapViewport({
                                scenarioId,
                                bbox,
                                snapshot,
                                nodes,
                                mapMode,
                                showRoads,
                                replay,
                                selectedItemId,
                                selectedVehicleId,
                                selectedNodeId,
                                followSelectedVehicle,
                                driverViewEnabled,
                                onSelectItemId,
                                onSelectVehicleId,
                                onSelectNodeId,
                                boxSelectEnabled,
                                onBoxSelectBbox,
                                routePickEnabled,
                                onRoutePickLngLat,
                                adHocRoute,
                            }: {
    scenarioId: number | null
    bbox: Bbox | null
    snapshot: SandboxSnapshotDto | null
    nodes: NodeDto[] | null
    mapMode: MapMode
    showRoads: boolean
    replay: ReplayOverlay | null
    selectedItemId: number | null
    selectedVehicleId: number | null
    selectedNodeId: number | null
    followSelectedVehicle: boolean
    driverViewEnabled?: boolean
    onSelectItemId?: (itemId: number | null) => void
    onSelectVehicleId?: (vehicleId: number | null) => void
    onSelectNodeId?: (nodeId: number | null) => void
    boxSelectEnabled?: boolean
    onBoxSelectBbox?: (bbox: Bbox) => void
    routePickEnabled?: boolean
    onRoutePickLngLat?: (lngLat: LngLat) => void
    adHocRoute?: AdHocRouteOverlay | null
}) {
    const {theme} = useTheme()
    const mapContainerRef = useRef<HTMLDivElement | null>(null)
    const mapRef = useRef<MapLibreMap | null>(null)
    const lastViewRef = useRef<{ center: [number, number]; zoom: number; pitch: number; bearing: number } | null>(null)
    const [ready, setReady] = useState(false)
    const [boxRect, setBoxRect] = useState<{
        left: number
        top: number
        width: number
        height: number
    } | null>(null)
    const mapModeRef = useRef<MapMode>(mapMode)
    const showRoadsRef = useRef<boolean>(showRoads)
    const selectedVehicleIdRef = useRef<number | null>(selectedVehicleId)
    const followSelectedVehicleRef = useRef<boolean>(followSelectedVehicle)
    const driverViewEnabledRef = useRef<boolean>(driverViewEnabled ?? false)
    const onSelectItemIdRef = useRef(onSelectItemId)
    const onSelectVehicleIdRef = useRef(onSelectVehicleId)
    const onSelectNodeIdRef = useRef(onSelectNodeId)
    const boxSelectEnabledRef = useRef<boolean>(boxSelectEnabled ?? false)
    const onBoxSelectBboxRef = useRef(onBoxSelectBbox)
    const routePickEnabledRef = useRef<boolean>(routePickEnabled ?? false)
    const onRoutePickLngLatRef = useRef(onRoutePickLngLat)
    const boxSelectingRef = useRef(false)
    const boxStartRef = useRef<{ x: number; y: number } | null>(null)
    const boxEndRef = useRef<{ x: number; y: number } | null>(null)
    const vehicleAnimRef = useRef<VehicleAnimState | null>(null)
    const vehicleRafRef = useRef<number | null>(null)
    const vehiclesInitializedRef = useRef(false)
    const vehicleRenderRef = useRef<{
        fc: VehicleFeatureCollection
        byId: Map<number, VehicleRenderEntry>
        order: VehicleRenderEntry[]
    } | null>(null)
    const vehicleMovingUpdatesRef = useRef<VehicleRenderEntry['updateGeometry'][]>([])
    const lastVehiclesRef = useRef<SandboxVehicleSnapshotDto[] | null>(null)
    const lastVehiclesRealMsRef = useRef<number | null>(null)
    const lastRoutesHashRef = useRef<string>('')
    const lastEventAreasHashRef = useRef<string>('')
    const lastAdHocRouteHashRef = useRef<string>('')
    const lastSelectedItemViewRef = useRef<string>('')
    const lastSelectedVehicleViewRef = useRef<number | null>(null)
    const lastSelectedVehicleStateRef = useRef<number | null>(null)
    const attentionEffectsRef = useRef<AttentionEffect[]>([])
    const attentionRafRef = useRef<number | null>(null)
    const attentionSeenRef = useRef<{ set: Set<string>; order: string[] }>({set: new Set(), order: []})
    const vehicleHeadingByIdRef = useRef<Map<number, number>>(new Map())
    const driverViewPrevRef = useRef<{
        center: [number, number];
        zoom: number;
        pitch: number;
        bearing: number
    } | null>(null)
    const driverBearingRef = useRef<number | null>(null)
    const driverVehicleIdRef = useRef<number | null>(null)

    boxSelectEnabledRef.current = boxSelectEnabled ?? false
    onBoxSelectBboxRef.current = onBoxSelectBbox
    routePickEnabledRef.current = routePickEnabled ?? false
    onRoutePickLngLatRef.current = onRoutePickLngLat
    driverViewEnabledRef.current = driverViewEnabled ?? false

    const styleUrl = useMemo(() => getDefaultStyleUrl(theme), [theme])
    const hoverStrokeColor = theme === 'dark' ? '#ffffff' : '#0f172a'
    const labelTextColor = theme === 'dark' ? '#e7ecff' : '#0f172a'
    const labelHaloColor = theme === 'dark' ? 'rgba(11, 16, 32, 0.75)' : 'rgba(255, 255, 255, 0.92)'

    useEffect(() => {
        mapModeRef.current = mapMode
    }, [mapMode])

    useEffect(() => {
        showRoadsRef.current = showRoads
    }, [showRoads])

    useEffect(() => {
        selectedVehicleIdRef.current = selectedVehicleId
    }, [selectedVehicleId])

    useEffect(() => {
        followSelectedVehicleRef.current = followSelectedVehicle
    }, [followSelectedVehicle])

    useEffect(() => {
        const map = mapRef.current
        if (!map) return
        if (!ready) return

        const enabled = driverViewEnabled ?? false

        if (!enabled) {
            driverBearingRef.current = null
            driverVehicleIdRef.current = null

            const prev = driverViewPrevRef.current
            driverViewPrevRef.current = null
            if (prev) {
                try {
                    map.easeTo({
                        center: prev.center,
                        zoom: prev.zoom,
                        pitch: prev.pitch,
                        bearing: prev.bearing,
                        duration: 450
                    })
                } catch {
                    // ignore
                }
            }

            try {
                if (!(boxSelectEnabled ?? false)) map.dragPan.enable()
            } catch {
                // ignore
            }
            try {
                map.dragRotate.enable()
            } catch {
                // ignore
            }
            try {
                map.scrollZoom.enable()
            } catch {
                // ignore
            }
            try {
                map.doubleClickZoom.enable()
            } catch {
                // ignore
            }
            try {
                map.keyboard.enable()
            } catch {
                // ignore
            }
            try {
                map.touchZoomRotate.enable()
            } catch {
                // ignore
            }
            return
        }

        if (!driverViewPrevRef.current) {
            try {
                const center = map.getCenter()
                driverViewPrevRef.current = {
                    center: [center.lng, center.lat],
                    zoom: map.getZoom(),
                    pitch: map.getPitch(),
                    bearing: map.getBearing(),
                }
            } catch {
                // ignore
            }
        }

        try {
            map.dragPan.disable()
        } catch {
            // ignore
        }
        try {
            map.dragRotate.disable()
        } catch {
            // ignore
        }
        try {
            map.scrollZoom.disable()
        } catch {
            // ignore
        }
        try {
            map.doubleClickZoom.disable()
        } catch {
            // ignore
        }
        try {
            map.keyboard.disable()
        } catch {
            // ignore
        }
        try {
            map.touchZoomRotate.disable()
        } catch {
            // ignore
        }
    }, [boxSelectEnabled, driverViewEnabled, ready])

    useEffect(() => {
        onSelectItemIdRef.current = onSelectItemId
    }, [onSelectItemId])

    useEffect(() => {
        onSelectVehicleIdRef.current = onSelectVehicleId
    }, [onSelectVehicleId])

    useEffect(() => {
        onSelectNodeIdRef.current = onSelectNodeId
    }, [onSelectNodeId])

    useEffect(() => {
        if (!mapContainerRef.current) return
        if (mapRef.current) return

        const view = lastViewRef.current
        const initialPitch = view?.pitch ?? (mapModeRef.current === '3d' ? 55 : 0)
        const initialBearing = view?.bearing ?? (mapModeRef.current === '3d' ? -20 : 0)

        const map = new maplibregl.Map({
            container: mapContainerRef.current,
            style: styleUrl,
            center: view?.center ?? [104.07, 30.67],
            zoom: view?.zoom ?? 11,
            pitch: initialPitch,
            bearing: initialBearing,
            attributionControl: false,
        })

        if (typeof window !== 'undefined' && (import.meta.env.DEV || import.meta.env.MODE === 'test')) {
            ;(window as any).__hermes_map = map
        }

        map.addControl(new maplibregl.NavigationControl({visualizePitch: true}), 'top-right')
        map.addControl(new maplibregl.AttributionControl({compact: true}), 'bottom-right')

        const cleanups: Array<() => void> = []

        map.on('load', () => {
            if (mapModeRef.current === '3d') {
                try {
                    enable3d(map, {animate: false})
                } catch {
                    // ignore 3D init failures (terrain/sky/buildings should not block core overlays)
                }
            }

            map.addSource('roads', {type: 'geojson', data: emptyFc() as never})
            map.addSource('replayPath', {type: 'geojson', data: emptyFc() as never})
            map.addSource('replayMarker', {type: 'geojson', data: emptyFc() as never})
            map.addSource('vehicles', {type: 'geojson', data: emptyFc() as never})
            map.addSource('routes', {type: 'geojson', data: emptyFc() as never})
            map.addSource('eventAreas', {type: 'geojson', data: emptyFc() as never})
            map.addSource('nodes', {type: 'geojson', data: emptyFc() as never})
            map.addSource('attention', {type: 'geojson', data: emptyFc() as never})
            map.addSource('adHocRoute', {type: 'geojson', data: emptyFc() as never})
            map.addSource('adHocRoutePoints', {type: 'geojson', data: emptyFc() as never})

            map.addLayer({
                id: 'roads-line',
                type: 'line',
                source: 'roads',
                layout: {
                    'line-join': 'round',
                    'line-cap': 'round',
                    visibility: showRoadsRef.current ? 'visible' : 'none',
                },
                paint: {
                    'line-color': [
                        'match',
                        ['get', 'highway'],
                        'motorway',
                        '#6aa8ff',
                        'motorway_link',
                        '#6aa8ff',
                        'trunk',
                        '#7cdbff',
                        'trunk_link',
                        '#7cdbff',
                        'primary',
                        '#9b7cff',
                        'primary_link',
                        '#9b7cff',
                        'secondary',
                        '#9ff5d0',
                        'secondary_link',
                        '#9ff5d0',
                        'tertiary',
                        '#d7d9ff',
                        'tertiary_link',
                        '#d7d9ff',
                        'residential',
                        '#4a5b86',
                        'service',
                        '#3a486d',
                        '#36405e',
                    ],
                    'line-width': [
                        'interpolate',
                        ['linear'],
                        ['zoom'],
                        10,
                        0.5,
                        13,
                        1.0,
                        15,
                        1.7,
                        17,
                        3.0,
                    ],
                    'line-opacity': 0.28,
                },
            })

            map.addLayer({
                id: 'eventAreas-fill',
                type: 'fill',
                source: 'eventAreas',
                paint: {
                    'fill-color': '#ff3366',
                    'fill-opacity': ['case', ['boolean', ['get', 'active'], false], 0.18, 0.06],
                },
            })

            map.addLayer({
                id: 'eventAreas-outline',
                type: 'line',
                source: 'eventAreas',
                paint: {
                    'line-color': '#ff3366',
                    'line-width': ['case', ['boolean', ['get', 'active'], false], 2.5, 1.5],
                    'line-opacity': ['case', ['boolean', ['get', 'active'], false], 0.75, 0.35],
                },
            })

            map.addLayer({
                id: 'eventAreas-hover',
                type: 'line',
                source: 'eventAreas',
                filter: ['==', ['get', 'id'], -1],
                paint: {
                    'line-color': hoverStrokeColor,
                    'line-width': 3.5,
                    'line-opacity': 0.75,
                },
            })

            map.addLayer({
                id: 'routes-glow',
                type: 'line',
                source: 'routes',
                layout: {
                    'line-join': 'round',
                    'line-cap': 'round',
                },
                paint: {
                    'line-color': [
                        'match',
                        ['get', 'planType'],
                        PLAN_TYPES.FASTEST,
                        '#ff3366',
                        PLAN_TYPES.CHEAPEST,
                        '#33dd88',
                        PLAN_TYPES.BEST,
                        '#33bbff',
                        PLAN_TYPES.AIR_ONLY,
                        '#ffaa33',
                        '#888888',
                    ],
                    'line-width': [
                        'interpolate',
                        ['linear'],
                        ['zoom'],
                        10,
                        ['case', ['boolean', ['get', 'selected'], false], 6, 3.5],
                        15,
                        ['case', ['boolean', ['get', 'selected'], false], 12, 7],
                        17,
                        ['case', ['boolean', ['get', 'selected'], false], 16, 10],
                    ],
                    'line-opacity': [
                        'interpolate',
                        ['linear'],
                        ['zoom'],
                        10,
                        ['case', ['boolean', ['get', 'selected'], false], 0.22, 0.11],
                        15,
                        ['case', ['boolean', ['get', 'selected'], false], 0.36, 0.18],
                        17,
                        ['case', ['boolean', ['get', 'selected'], false], 0.42, 0.22],
                    ],
                    'line-blur': ['interpolate', ['linear'], ['zoom'], 10, 1.3, 16, 2.2],
                },
            })

            map.addLayer({
                id: 'routes-line',
                type: 'line',
                source: 'routes',
                layout: {
                    'line-join': 'round',
                    'line-cap': 'round',
                },
                paint: {
                    'line-color': [
                        'match',
                        ['get', 'planType'],
                        PLAN_TYPES.FASTEST,
                        '#ff3366',
                        PLAN_TYPES.CHEAPEST,
                        '#33dd88',
                        PLAN_TYPES.BEST,
                        '#33bbff',
                        PLAN_TYPES.AIR_ONLY,
                        '#ffaa33',
                        '#888888',
                    ],
                    'line-width': [
                        'interpolate',
                        ['linear'],
                        ['zoom'],
                        10,
                        ['case', ['boolean', ['get', 'selected'], false], 3.5, 2.2],
                        15,
                        ['case', ['boolean', ['get', 'selected'], false], 5.2, 3.6],
                        17,
                        ['case', ['boolean', ['get', 'selected'], false], 6, 4.3],
                    ],
                    'line-opacity': ['case', ['boolean', ['get', 'selected'], false], 0.92, 0.58],
                },
            })

            map.addLayer({
                id: 'routes-hover',
                type: 'line',
                source: 'routes',
                filter: ['==', ['get', 'itemId'], -1],
                layout: {
                    'line-join': 'round',
                    'line-cap': 'round',
                },
                paint: {
                    'line-color': hoverStrokeColor,
                    'line-width': ['interpolate', ['linear'], ['zoom'], 10, 5.5, 15, 8, 17, 10],
                    'line-opacity': 0.7,
                },
            })

            map.addLayer({
                id: 'adHocRoute-glow',
                type: 'line',
                source: 'adHocRoute',
                layout: {
                    'line-join': 'round',
                    'line-cap': 'round',
                },
                paint: {
                    'line-color': '#6aa8ff',
                    'line-width': ['interpolate', ['linear'], ['zoom'], 10, 6, 15, 10, 17, 14],
                    'line-opacity': 0.45,
                    'line-blur': ['interpolate', ['linear'], ['zoom'], 10, 1.6, 16, 2.6],
                },
            })

            map.addLayer({
                id: 'adHocRoute-line',
                type: 'line',
                source: 'adHocRoute',
                layout: {
                    'line-join': 'round',
                    'line-cap': 'round',
                },
                paint: {
                    'line-color': '#c9d1ff',
                    'line-width': ['interpolate', ['linear'], ['zoom'], 10, 3.2, 15, 5.2, 17, 6.6],
                    'line-opacity': 0.9,
                    'line-dasharray': [1.2, 1.2],
                },
            })

            map.addLayer({
                id: 'adHocRoutePoints-circle',
                type: 'circle',
                source: 'adHocRoutePoints',
                paint: {
                    'circle-color': ['match', ['get', 'kind'], 'start', '#33dd88', 'end', '#ff3366', '#c9d1ff'],
                    'circle-radius': ['interpolate', ['linear'], ['zoom'], 10, 5, 15, 7, 17, 8],
                    'circle-opacity': 0.95,
                    'circle-stroke-color': '#0b1020',
                    'circle-stroke-width': 2,
                },
            })

            map.addLayer({
                id: 'replayPath-line',
                type: 'line',
                source: 'replayPath',
                layout: {
                    'line-join': 'round',
                    'line-cap': 'round',
                },
                paint: {
                    'line-color': '#ffaa33',
                    'line-width': ['interpolate', ['linear'], ['zoom'], 11, 3, 15, 6],
                    'line-opacity': 0.75,
                },
            })

            map.addLayer({
                id: 'vehicles-glow',
                type: 'circle',
                source: 'vehicles',
                paint: {
                    'circle-color': [
                        'case',
                        ['boolean', ['feature-state', 'selected'], false],
                        '#ffffff',
                        [
                            'match',
                            ['get', 'status'],
                            VEHICLE_STATUSES.IDLE,
                            '#00d4ff',
                            VEHICLE_STATUSES.TO_PICKUP,
                            '#33dd88',
                            VEHICLE_STATUSES.DELIVERING,
                            '#ff3366',
                            VEHICLE_STATUSES.STUCK,
                            '#ffaa33',
                            VEHICLE_STATUSES.FAULTED,
                            '#a9b1c8',
                            '#00d4ff',
                        ],
                    ],
                    'circle-radius': [
                        'interpolate',
                        ['linear'],
                        ['zoom'],
                        10,
                        ['case', ['boolean', ['feature-state', 'selected'], false], 10, 7],
                        15,
                        ['case', ['boolean', ['feature-state', 'selected'], false], 14, 11],
                        17,
                        ['case', ['boolean', ['feature-state', 'selected'], false], 18, 14],
                    ],
                    'circle-opacity': [
                        'interpolate',
                        ['linear'],
                        ['zoom'],
                        10,
                        ['case', ['boolean', ['feature-state', 'selected'], false], 0.2, 0.14],
                        15,
                        ['case', ['boolean', ['feature-state', 'selected'], false], 0.34, 0.26],
                    ],
                    'circle-blur': 0.9,
                },
            })

            map.addLayer({
                id: 'vehicles-circle',
                type: 'circle',
                source: 'vehicles',
                paint: {
                    'circle-color': [
                        'case',
                        ['boolean', ['feature-state', 'selected'], false],
                        '#ffffff',
                        [
                            'match',
                            ['get', 'status'],
                            VEHICLE_STATUSES.IDLE,
                            '#00d4ff',
                            VEHICLE_STATUSES.TO_PICKUP,
                            '#33dd88',
                            VEHICLE_STATUSES.DELIVERING,
                            '#ff3366',
                            VEHICLE_STATUSES.STUCK,
                            '#ffaa33',
                            VEHICLE_STATUSES.FAULTED,
                            '#a9b1c8',
                            '#00d4ff',
                        ],
                    ],
                    'circle-radius': [
                        'interpolate',
                        ['linear'],
                        ['zoom'],
                        10,
                        ['case', ['boolean', ['feature-state', 'selected'], false], 6.5, 4.5],
                        15,
                        ['case', ['boolean', ['feature-state', 'selected'], false], 8, 6],
                        17,
                        ['case', ['boolean', ['feature-state', 'selected'], false], 9, 7],
                    ],
                    'circle-opacity': 0.95,
                    'circle-stroke-color': '#0b1020',
                    'circle-stroke-width': 2,
                },
            })

            map.addLayer({
                id: 'vehicles-hover',
                type: 'circle',
                source: 'vehicles',
                filter: ['==', ['get', 'id'], -1],
                paint: {
                    'circle-color': 'rgba(0,0,0,0)',
                    'circle-radius': ['interpolate', ['linear'], ['zoom'], 10, 10, 15, 14, 17, 18],
                    'circle-opacity': 1,
                    'circle-stroke-color': hoverStrokeColor,
                    'circle-stroke-width': 2.5,
                },
            })

            map.addLayer({
                id: 'replayMarker-circle',
                type: 'circle',
                source: 'replayMarker',
                paint: {
                    'circle-color': '#ffaa33',
                    'circle-radius': ['interpolate', ['linear'], ['zoom'], 10, 7, 15, 9, 17, 11],
                    'circle-opacity': 0.95,
                    'circle-stroke-color': '#0b1020',
                    'circle-stroke-width': 2,
                },
            })

            map.addLayer({
                id: 'nodes-glow',
                type: 'circle',
                source: 'nodes',
                paint: {
                    'circle-color': [
                        'match',
                        ['get', 'kind'],
                        'warehouse',
                        '#33bbff',
                        'hospital',
                        '#ff4d6d',
                        'venue',
                        '#9b5cff',
                        'relief',
                        '#33dd88',
                        'drone_pad',
                        '#ffaa33',
                        '#c9d1ff',
                    ],
                    'circle-radius': [
                        'interpolate',
                        ['linear'],
                        ['zoom'],
                        10,
                        ['case', ['boolean', ['get', 'selected'], false], 10, 7],
                        15,
                        ['case', ['boolean', ['get', 'selected'], false], 14, 11],
                        17,
                        ['case', ['boolean', ['get', 'selected'], false], 18, 14],
                    ],
                    'circle-opacity': [
                        'case',
                        ['boolean', ['get', 'enabled'], true],
                        ['case', ['boolean', ['get', 'selected'], false], 0.28, 0.22],
                        ['case', ['boolean', ['get', 'selected'], false], 0.12, 0.08],
                    ],
                    'circle-blur': 0.9,
                },
            })

            map.addLayer({
                id: 'nodes-circle',
                type: 'circle',
                source: 'nodes',
                paint: {
                    'circle-color': [
                        'match',
                        ['get', 'kind'],
                        'warehouse',
                        '#33bbff',
                        'hospital',
                        '#ff4d6d',
                        'venue',
                        '#9b5cff',
                        'relief',
                        '#33dd88',
                        'drone_pad',
                        '#ffaa33',
                        '#c9d1ff',
                    ],
                    'circle-radius': [
                        'interpolate',
                        ['linear'],
                        ['zoom'],
                        10,
                        ['case', ['boolean', ['get', 'selected'], false], 6.5, 4.5],
                        15,
                        ['case', ['boolean', ['get', 'selected'], false], 8, 6],
                        17,
                        ['case', ['boolean', ['get', 'selected'], false], 9, 7],
                    ],
                    'circle-opacity': ['case', ['boolean', ['get', 'enabled'], true], 0.95, 0.4],
                    'circle-stroke-color': '#0b1020',
                    'circle-stroke-width': 2,
                },
            })

            map.addLayer({
                id: 'nodes-hover',
                type: 'circle',
                source: 'nodes',
                filter: ['==', ['get', 'id'], -1],
                paint: {
                    'circle-color': 'rgba(0,0,0,0)',
                    'circle-radius': ['interpolate', ['linear'], ['zoom'], 10, 10, 15, 14, 17, 18],
                    'circle-opacity': 1,
                    'circle-stroke-color': hoverStrokeColor,
                    'circle-stroke-width': 2.5,
                },
            })

            map.addLayer({
                id: 'nodes-label',
                type: 'symbol',
                source: 'nodes',
                minzoom: 12,
                layout: {
                    'text-field': ['get', 'name'],
                    'text-size': 12,
                    'text-offset': [0, 1.25],
                    'text-anchor': 'top',
                    'text-allow-overlap': false,
                },
                paint: {
                    'text-color': labelTextColor,
                    'text-halo-color': labelHaloColor,
                    'text-halo-width': 1.25,
                },
            })

            map.addLayer({
                id: 'attention-route-glow',
                type: 'line',
                source: 'attention',
                filter: ['==', ['get', 'kind'], 'route'],
                layout: {
                    'line-join': 'round',
                    'line-cap': 'round',
                },
                paint: {
                    'line-color': ['coalesce', ['get', 'color'], '#ffaa33'],
                    'line-width': ['interpolate', ['linear'], ['zoom'], 10, 6, 15, 10, 17, 14],
                    'line-opacity': ['interpolate', ['linear'], ['get', 't'], 0, 0.75, 1, 0],
                    'line-blur': ['interpolate', ['linear'], ['zoom'], 10, 1.6, 16, 2.6],
                },
            })

            map.addLayer({
                id: 'attention-route-line',
                type: 'line',
                source: 'attention',
                filter: ['==', ['get', 'kind'], 'route'],
                layout: {
                    'line-join': 'round',
                    'line-cap': 'round',
                },
                paint: {
                    'line-color': ['coalesce', ['get', 'color'], '#ffaa33'],
                    'line-width': ['interpolate', ['linear'], ['zoom'], 10, 3.2, 15, 5.2, 17, 6.6],
                    'line-opacity': ['interpolate', ['linear'], ['get', 't'], 0, 0.9, 1, 0],
                },
            })

            map.addLayer({
                id: 'attention-pulse-glow',
                type: 'circle',
                source: 'attention',
                filter: ['==', ['get', 'kind'], 'pulse'],
                paint: {
                    'circle-color': ['coalesce', ['get', 'color'], '#ffffff'],
                    'circle-radius': [
                        'interpolate',
                        ['linear'],
                        ['zoom'],
                        10,
                        ['+', 7, ['*', ['get', 't'], 22]],
                        15,
                        ['+', 11, ['*', ['get', 't'], 22]],
                        17,
                        ['+', 14, ['*', ['get', 't'], 22]],
                    ],
                    'circle-opacity': ['interpolate', ['linear'], ['get', 't'], 0, 0.55, 1, 0],
                    'circle-blur': 0.9,
                },
            })

            map.addLayer({
                id: 'attention-pulse-ring',
                type: 'circle',
                source: 'attention',
                filter: ['==', ['get', 'kind'], 'pulse'],
                paint: {
                    'circle-color': 'rgba(0,0,0,0)',
                    'circle-radius': [
                        'interpolate',
                        ['linear'],
                        ['zoom'],
                        10,
                        ['+', 7, ['*', ['get', 't'], 22]],
                        15,
                        ['+', 11, ['*', ['get', 't'], 22]],
                        17,
                        ['+', 14, ['*', ['get', 't'], 22]],
                    ],
                    'circle-opacity': 1,
                    'circle-stroke-color': ['coalesce', ['get', 'color'], '#ffffff'],
                    'circle-stroke-width': ['interpolate', ['linear'], ['get', 't'], 0, 3, 1, 1],
                    'circle-stroke-opacity': ['interpolate', ['linear'], ['get', 't'], 0, 0.95, 1, 0],
                },
            })

            const hoverPopup = new maplibregl.Popup({
                closeButton: false,
                closeOnClick: false,
                maxWidth: '320px',
                className: 'hermes-map-tooltip',
            })

            cleanups.push(() => {
                try {
                    hoverPopup.remove()
                } catch {
                    // ignore
                }
            })

            let hoverKey: string | null = null
            let hoverOpen = false

            const resetHoverFilters = () => {
                try {
                    map.setFilter('vehicles-hover', ['==', ['get', 'id'], -1])
                    map.setFilter('nodes-hover', ['==', ['get', 'id'], -1])
                    map.setFilter('routes-hover', ['==', ['get', 'itemId'], -1])
                    map.setFilter('eventAreas-hover', ['==', ['get', 'id'], -1])
                } catch {
                    // ignore
                }
            }

            const hideHover = () => {
                hoverKey = null
                if (hoverOpen) {
                    try {
                        hoverPopup.remove()
                    } catch {
                        // ignore
                    }
                    hoverOpen = false
                }
                resetHoverFilters()
            }

            const showHover = (nextKey: string, content: HTMLElement, lngLat: LngLatLike) => {
                if (hoverKey !== nextKey) {
                    hoverKey = nextKey
                    hoverPopup.setDOMContent(content)
                }
                hoverPopup.setLngLat(lngLat)
                if (!hoverOpen) {
                    hoverPopup.addTo(map)
                    hoverOpen = true
                }
            }

            resetHoverFilters()

            const hoverPriority = ['vehicles-circle', 'nodes-circle', 'routes-line', 'eventAreas-fill'] as const
            let hoverRaf: number | null = null
            let pendingHover: { point: MapMouseEvent['point']; lngLat: LngLatLike } | null = null

            cleanups.push(() => {
                if (hoverRaf !== null) cancelAnimationFrame(hoverRaf)
                hoverRaf = null
                pendingHover = null
            })

            const processHover = () => {
                hoverRaf = null
                const pending = pendingHover
                pendingHover = null
                if (!pending) return

                if (boxSelectEnabledRef.current || routePickEnabledRef.current) {
                    map.getCanvas().style.cursor = 'crosshair'
                    hideHover()
                    return
                }

                const mapAny = map as any
                if (typeof mapAny.isDragging === 'function' && mapAny.isDragging()) {
                    map.getCanvas().style.cursor = ''
                    hideHover()
                    return
                }

                let hits: MapGeoJSONFeature[] = []
                try {
                    hits = map.queryRenderedFeatures(pending.point, {layers: [...hoverPriority]})
                } catch {
                    hits = []
                }
                if (!hits || hits.length === 0) {
                    map.getCanvas().style.cursor = ''
                    hideHover()
                    return
                }

                let best: MapGeoJSONFeature | null = null
                let bestRank = Number.POSITIVE_INFINITY
                for (const f of hits) {
                    const id = (f.layer?.id ?? '') as (typeof hoverPriority)[number] | string
                    const rank = (hoverPriority as readonly string[]).indexOf(id)
                    if (rank >= 0 && rank < bestRank) {
                        best = f
                        bestRank = rank
                    }
                }

                if (!best) {
                    map.getCanvas().style.cursor = ''
                    hideHover()
                    return
                }

                map.getCanvas().style.cursor = 'pointer'

                const props = best.properties as Record<string, unknown> | null | undefined
                const layerId = best.layer?.id

                if (layerId === 'vehicles-circle') {
                    const vehicleId = safeNumber(props?.id)
                    const status = safeString(props?.status) ?? '-'
                    const currentItemId = safeNumber(props?.currentItemId)
                    if (vehicleId === null) return

                    const subtitle = `${vehicleStatusLabel(status)}${currentItemId ? ` · 运单 #${currentItemId}` : ''}`
                    const content = buildMapHoverTooltip({
                        title: `车辆 #${vehicleId}`,
                        subtitle,
                        rows: [['状态', vehicleStatusLabel(status)]],
                        hint: '单击：选中车辆（左侧可操作）',
                    })

                    try {
                        map.setFilter('vehicles-hover', ['==', ['get', 'id'], vehicleId])
                        map.setFilter('nodes-hover', ['==', ['get', 'id'], -1])
                        map.setFilter('routes-hover', ['==', ['get', 'itemId'], -1])
                        map.setFilter('eventAreas-hover', ['==', ['get', 'id'], -1])
                    } catch {
                        // ignore
                    }

                    showHover(`vehicle:${vehicleId}`, content, pending.lngLat)
                    return
                }

                if (layerId === 'nodes-circle') {
                    const nodeId = safeNumber(props?.id)
                    const name = safeString(props?.name) ?? ''
                    const kind = safeString(props?.kind) ?? '-'
                    const enabled = safeBoolean(props?.enabled)
                    if (nodeId === null) return

                    const content = buildMapHoverTooltip({
                        title: `节点 #${nodeId}`,
                        subtitle: `${name} · ${nodeKindLabel(kind)}`,
                        rows: enabled === null ? undefined : [['启用', yesNoLabel(enabled)]],
                        hint: '单击：选中节点',
                    })

                    try {
                        map.setFilter('vehicles-hover', ['==', ['get', 'id'], -1])
                        map.setFilter('nodes-hover', ['==', ['get', 'id'], nodeId])
                        map.setFilter('routes-hover', ['==', ['get', 'itemId'], -1])
                        map.setFilter('eventAreas-hover', ['==', ['get', 'id'], -1])
                    } catch {
                        // ignore
                    }

                    showHover(`node:${nodeId}`, content, pending.lngLat)
                    return
                }

                if (layerId === 'routes-line') {
                    const itemId = safeNumber(props?.itemId)
                    const planType = safeString(props?.planType) ?? '-'
                    if (itemId === null) return

                    const content = buildMapHoverTooltip({
                        title: `运单 #${itemId}`,
                        subtitle: `方案：${planTypeLabel(planType)}`,
                        hint: '单击：选中运单（左侧可操作）',
                    })

                    try {
                        map.setFilter('vehicles-hover', ['==', ['get', 'id'], -1])
                        map.setFilter('nodes-hover', ['==', ['get', 'id'], -1])
                        map.setFilter('routes-hover', ['==', ['get', 'itemId'], itemId])
                        map.setFilter('eventAreas-hover', ['==', ['get', 'id'], -1])
                    } catch {
                        // ignore
                    }

                    showHover(`item:${itemId}`, content, pending.lngLat)
                    return
                }

                if (layerId === 'eventAreas-fill') {
                    const areaId = safeNumber(props?.id)
                    const name = safeString(props?.name) ?? ''
                    const active = safeBoolean(props?.active)
                    if (areaId === null) return

                    const content = buildMapHoverTooltip({
                        title: '事件区域',
                        subtitle: `${name}${active === null ? '' : active ? ' · 生效' : ' · 未生效'}`,
                        hint: '提示：事件卡可触发/结束',
                    })

                    try {
                        map.setFilter('vehicles-hover', ['==', ['get', 'id'], -1])
                        map.setFilter('nodes-hover', ['==', ['get', 'id'], -1])
                        map.setFilter('routes-hover', ['==', ['get', 'itemId'], -1])
                        map.setFilter('eventAreas-hover', ['==', ['get', 'id'], areaId])
                    } catch {
                        // ignore
                    }

                    showHover(`area:${areaId}`, content, pending.lngLat)
                    return
                }

                map.getCanvas().style.cursor = ''
                hideHover()
            }

            const onHoverMove = (e: MapMouseEvent) => {
                if (boxSelectEnabledRef.current) return
                pendingHover = {point: e.point, lngLat: e.lngLat}
                if (hoverRaf !== null) return
                hoverRaf = requestAnimationFrame(processHover)
            }

            map.on('mousemove', onHoverMove)
            cleanups.push(() => {
                try {
                    map.off('mousemove', onHoverMove)
                } catch {
                    // ignore
                }
            })

            const container = map.getCanvasContainer()
            const onMouseLeave = () => {
                map.getCanvas().style.cursor = ''
                hideHover()
            }
            container.addEventListener('mouseleave', onMouseLeave)
            cleanups.push(() => container.removeEventListener('mouseleave', onMouseLeave))

            map.on('dragstart', hideHover)
            map.on('zoomstart', hideHover)
            cleanups.push(() => {
                try {
                    map.off('dragstart', hideHover)
                    map.off('zoomstart', hideHover)
                } catch {
                    // ignore
                }
            })

            const onClickVehicle = (e: MapLayerMouseEvent) => {
                if (boxSelectEnabledRef.current || boxSelectingRef.current || routePickEnabledRef.current) return
                const feature = e.features?.[0]
                const id = feature?.properties?.id
                if (typeof id === 'number') onSelectVehicleIdRef.current?.(id)
                else if (typeof id === 'string' && id) onSelectVehicleIdRef.current?.(Number(id))
            }
            map.on('click', 'vehicles-circle', onClickVehicle)
            cleanups.push(() => {
                try {
                    map.off('click', 'vehicles-circle', onClickVehicle)
                } catch {
                    // ignore
                }
            })

            const onClickRoute = (e: MapLayerMouseEvent) => {
                if (boxSelectEnabledRef.current || boxSelectingRef.current || routePickEnabledRef.current) return
                try {
                    const blockers = map.queryRenderedFeatures(e.point, {layers: ['vehicles-circle']})
                    if (blockers.length > 0) return
                } catch {
                    // ignore
                }
                const feature = e.features?.[0]
                const id = feature?.properties?.itemId
                if (typeof id === 'number') onSelectItemIdRef.current?.(id)
                else if (typeof id === 'string' && id) onSelectItemIdRef.current?.(Number(id))
            }
            map.on('click', 'routes-line', onClickRoute)
            cleanups.push(() => {
                try {
                    map.off('click', 'routes-line', onClickRoute)
                } catch {
                    // ignore
                }
            })

            const onClickNode = (e: MapLayerMouseEvent) => {
                if (boxSelectEnabledRef.current || boxSelectingRef.current || routePickEnabledRef.current) return
                try {
                    const blockers = map.queryRenderedFeatures(e.point, {layers: ['vehicles-circle', 'routes-line']})
                    if (blockers.length > 0) return
                } catch {
                    // ignore
                }
                const feature = e.features?.[0]
                const id = feature?.properties?.id
                if (typeof id === 'number') onSelectNodeIdRef.current?.(id)
                else if (typeof id === 'string' && id) onSelectNodeIdRef.current?.(Number(id))
            }
            map.on('click', 'nodes-circle', onClickNode)
            cleanups.push(() => {
                try {
                    map.off('click', 'nodes-circle', onClickNode)
                } catch {
                    // ignore
                }
            })

            const onMapClick = (e: MapMouseEvent) => {
                if (boxSelectEnabledRef.current || boxSelectingRef.current) return
                if (routePickEnabledRef.current) {
                    onRoutePickLngLatRef.current?.([e.lngLat.lng, e.lngLat.lat])
                    return
                }
                const hit = map.queryRenderedFeatures(e.point, {
                    layers: ['vehicles-circle', 'routes-line', 'nodes-circle'],
                })
                if (hit.length > 0) return
                onSelectItemIdRef.current?.(null)
                onSelectVehicleIdRef.current?.(null)
                onSelectNodeIdRef.current?.(null)
            }
            map.on('click', onMapClick)
            cleanups.push(() => {
                try {
                    map.off('click', onMapClick)
                } catch {
                    // ignore
                }
            })

            const boxSelectReset = () => {
                boxSelectingRef.current = false
                boxStartRef.current = null
                boxEndRef.current = null
                setBoxRect(null)
            }

            const clamp = (value: number, min: number, max: number) => Math.max(min, Math.min(max, value))
            const canvasContainer = map.getCanvasContainer()
            const containerEl = map.getContainer()

            const toCanvasPoint = (e: MouseEvent) => {
                const rect = containerEl.getBoundingClientRect()
                const x = clamp(e.clientX - rect.left, 0, rect.width)
                const y = clamp(e.clientY - rect.top, 0, rect.height)
                return {x, y}
            }

            const updateBoxRect = (start: { x: number; y: number }, end: { x: number; y: number }) => {
                const left = Math.min(start.x, end.x)
                const top = Math.min(start.y, end.y)
                const width = Math.abs(start.x - end.x)
                const height = Math.abs(start.y - end.y)
                setBoxRect({left, top, width, height})
            }

            const onBoxDown = (e: MouseEvent) => {
                if (e.button !== 0) return
                if (!boxSelectEnabledRef.current) return
                if (boxSelectingRef.current) return

                const start = toCanvasPoint(e)
                boxSelectingRef.current = true
                boxStartRef.current = start
                boxEndRef.current = start
                updateBoxRect(start, start)

                e.preventDefault()
                e.stopPropagation()
            }

            const onBoxMove = (e: MouseEvent) => {
                if (!boxSelectingRef.current) return
                const start = boxStartRef.current
                if (!start) return

                const end = toCanvasPoint(e)
                boxEndRef.current = end
                updateBoxRect(start, end)

                e.preventDefault()
                e.stopPropagation()
            }

            const finishBoxSelect = () => {
                const start = boxStartRef.current
                const end = boxEndRef.current
                boxSelectReset()

                if (!start || !end) return

                const width = Math.abs(start.x - end.x)
                const height = Math.abs(start.y - end.y)
                if (width < 8 || height < 8) return

                let a: maplibregl.LngLat
                let b: maplibregl.LngLat
                try {
                    a = map.unproject([start.x, start.y])
                    b = map.unproject([end.x, end.y])
                } catch {
                    return
                }

                const out: Bbox = [Math.min(a.lat, b.lat), Math.min(a.lng, b.lng), Math.max(a.lat, b.lat), Math.max(a.lng, b.lng)]
                onBoxSelectBboxRef.current?.(out)
            }

            const onBoxUp = (e: MouseEvent) => {
                if (!boxSelectingRef.current) return
                e.preventDefault()
                e.stopPropagation()
                finishBoxSelect()
            }

            const onBoxPointerDown = (e: PointerEvent) => onBoxDown(e)
            const onBoxMouseDown = (e: MouseEvent) => onBoxDown(e)
            const onBoxPointerMove = (e: PointerEvent) => onBoxMove(e)
            const onBoxMouseMove = (e: MouseEvent) => onBoxMove(e)
            const onBoxPointerUp = (e: PointerEvent) => onBoxUp(e)
            const onBoxMouseUp = (e: MouseEvent) => onBoxUp(e)

            const onBoxKeyDown = (e: KeyboardEvent) => {
                if (e.key !== 'Escape') return
                if (!boxSelectEnabledRef.current && !boxSelectingRef.current) return
                boxSelectReset()
            }

            canvasContainer.addEventListener('pointerdown', onBoxPointerDown, true)
            canvasContainer.addEventListener('mousedown', onBoxMouseDown, true)
            window.addEventListener('pointermove', onBoxPointerMove, true)
            window.addEventListener('mousemove', onBoxMouseMove, true)
            window.addEventListener('pointerup', onBoxPointerUp, true)
            window.addEventListener('mouseup', onBoxMouseUp, true)
            window.addEventListener('keydown', onBoxKeyDown, true)
            cleanups.push(() => {
                canvasContainer.removeEventListener('pointerdown', onBoxPointerDown, true)
                canvasContainer.removeEventListener('mousedown', onBoxMouseDown, true)
                window.removeEventListener('pointermove', onBoxPointerMove, true)
                window.removeEventListener('mousemove', onBoxMouseMove, true)
                window.removeEventListener('pointerup', onBoxPointerUp, true)
                window.removeEventListener('mouseup', onBoxMouseUp, true)
                window.removeEventListener('keydown', onBoxKeyDown, true)
                boxSelectReset()
            })

            setReady(true)
        })

        mapRef.current = map
        return () => {
            try {
                const center = map.getCenter()
                lastViewRef.current = {
                    center: [center.lng, center.lat],
                    zoom: map.getZoom(),
                    pitch: map.getPitch(),
                    bearing: map.getBearing(),
                }
            } catch {
                // ignore
            }

            for (const fn of cleanups.reverse()) {
                try {
                    fn()
                } catch {
                    // ignore
                }
            }

            mapRef.current?.remove()
            mapRef.current = null
            setReady(false)

            if (typeof window !== 'undefined' && (import.meta.env.DEV || import.meta.env.MODE === 'test')) {
                if ((window as any).__hermes_map === map) delete (window as any).__hermes_map
            }
        }
    }, [styleUrl])

    useEffect(() => {
        const map = mapRef.current
        if (!map) return
        if (!ready) return

        try {
            map.setPaintProperty('routes-hover', 'line-color', hoverStrokeColor)
            map.setPaintProperty('eventAreas-hover', 'line-color', hoverStrokeColor)
            map.setPaintProperty('vehicles-hover', 'circle-stroke-color', hoverStrokeColor)
            map.setPaintProperty('nodes-hover', 'circle-stroke-color', hoverStrokeColor)
            map.setPaintProperty('nodes-label', 'text-color', labelTextColor)
            map.setPaintProperty('nodes-label', 'text-halo-color', labelHaloColor)
        } catch {
            // ignore if style/layers not ready yet
        }
    }, [hoverStrokeColor, labelHaloColor, labelTextColor, ready])

    useEffect(() => {
        const map = mapRef.current
        if (!map) return
        if (!ready) return

        const enabled = boxSelectEnabled ?? false
        const canvas = map.getCanvas()

        if (!enabled) {
            boxSelectingRef.current = false
            boxStartRef.current = null
            boxEndRef.current = null
            setBoxRect(null)
            try {
                map.dragPan.enable()
            } catch {
                // ignore
            }
            canvas.style.cursor = ''
            return
        }

        try {
            map.dragPan.disable()
        } catch {
            // ignore
        }
        canvas.style.cursor = 'crosshair'
    }, [boxSelectEnabled, ready])

    useEffect(() => {
        const map = mapRef.current
        if (!map) return
        if (!ready) return
        if (boxSelectEnabled) return

        const enabled = routePickEnabled ?? false
        const canvas = map.getCanvas()
        if (!enabled) {
            if (canvas.style.cursor === 'crosshair') canvas.style.cursor = ''
            return
        }

        canvas.style.cursor = 'crosshair'
    }, [boxSelectEnabled, ready, routePickEnabled])

    useEffect(() => {
        const map = mapRef.current
        if (!map) return
        if (!ready) return
        if (!map.getLayer('roads-line')) return

        try {
            map.setLayoutProperty('roads-line', 'visibility', showRoads ? 'visible' : 'none')
        } catch {
            // ignore
        }
    }, [ready, showRoads])

    useEffect(() => {
        const map = mapRef.current
        if (!map) return
        if (!ready) return
        const roadsSource = map.getSource('roads') as maplibregl.GeoJSONSource | undefined
        if (!roadsSource) return

        if (!scenarioId || !showRoads) {
            roadsSource.setData(emptyFc() as never)
            return
        }

        roadsSource.setData(`/api/roads?v=${scenarioId}`)
    }, [ready, scenarioId, showRoads])

    const renderVehiclesFrame = useCallback(
        (now: number) => {
            vehicleRafRef.current = null
            const map = mapRef.current
            if (!map) return
            if (!ready) return

            const vehiclesSource = map.getSource('vehicles') as maplibregl.GeoJSONSource | undefined
            if (!vehiclesSource) return

            const render = vehicleRenderRef.current
            if (!render) {
                vehiclesSource.setData(emptyFc() as never)
                return
            }

            const anim = vehicleAnimRef.current
            const from = anim?.from
            const to = anim?.to

            if (!to || to.size === 0) {
                vehiclesSource.setData(emptyFc() as never)
                return
            }

            const t = !anim || anim.durationMs <= 0 ? 1 : clamp((now - anim.startRealMs) / anim.durationMs, 0, 1)
            const selectedVehicleId = selectedVehicleIdRef.current

            let selectedPos: { lng: number; lat: number } | null = null
            let selectedBearing: number | null = null

            const movingUpdates = vehicleMovingUpdatesRef.current
            movingUpdates.length = 0

            for (const toV of to.values()) {
                const entry = render.byId.get(toV.id)
                if (!entry) {
                    continue
                }

                const fromV = from?.get(toV.id) ?? toV
                const lng = lerp(fromV.lng, toV.lng, t)
                const lat = lerp(fromV.lat, toV.lat, t)

                entry.feature.geometry.coordinates[0] = lng
                entry.feature.geometry.coordinates[1] = lat

                if (fromV.lng !== toV.lng || fromV.lat !== toV.lat) {
                    movingUpdates.push(entry.updateGeometry)
                }

                const moved =
                    Math.abs(toV.lng - fromV.lng) + Math.abs(toV.lat - fromV.lat) > 1e-7
                if (moved) {
                    const b = bearingDegrees(fromV.lng, fromV.lat, toV.lng, toV.lat)
                    vehicleHeadingByIdRef.current.set(toV.id, b)
                    if (selectedVehicleId !== null && toV.id === selectedVehicleId) {
                        selectedBearing = b
                    }
                } else if (selectedVehicleId !== null && toV.id === selectedVehicleId) {
                    selectedBearing = vehicleHeadingByIdRef.current.get(toV.id) ?? null
                }

                if (selectedVehicleId !== null && toV.id === selectedVehicleId) {
                    selectedPos = {lng, lat}
                }
            }

            const updateData = (vehiclesSource as any)?.updateData as undefined | ((diff: any) => unknown)
            if (typeof updateData === 'function') {
                try {
                    updateData.call(vehiclesSource, {update: movingUpdates})
                } catch {
                    vehiclesSource.setData(render.fc as never)
                }
            } else {
                vehiclesSource.setData(render.fc as never)
            }

            if (driverViewEnabledRef.current && selectedPos && selectedVehicleId !== null) {
                const nextVehicleId = selectedVehicleId
                if (driverVehicleIdRef.current !== nextVehicleId) {
                    driverVehicleIdRef.current = nextVehicleId
                    driverBearingRef.current = null
                }

                let targetBearing: number
                if (typeof selectedBearing === 'number' && Number.isFinite(selectedBearing)) {
                    targetBearing = selectedBearing
                } else {
                    try {
                        targetBearing = map.getBearing()
                    } catch {
                        targetBearing = 0
                    }
                }

                const prevBearing = driverBearingRef.current
                const bearing = prevBearing === null ? wrapBearing(targetBearing) : lerpAngleDegrees(prevBearing, targetBearing, 0.22)
                driverBearingRef.current = bearing

                const lookAt = destinationLngLat(selectedPos.lng, selectedPos.lat, bearing, 42)

                try {
                    map.jumpTo({center: [lookAt.lng, lookAt.lat], zoom: 17.2, pitch: 78, bearing})
                } catch {
                    // ignore
                }
            } else if (followSelectedVehicleRef.current && selectedPos) {
                try {
                    map.jumpTo({center: [selectedPos.lng, selectedPos.lat]})
                } catch {
                    // ignore
                }
            }

            if (anim && t < 1) {
                vehicleRafRef.current = requestAnimationFrame(renderVehiclesFrame)
            }
        },
        [ready],
    )

    useEffect(() => {
        return () => {
            if (vehicleRafRef.current) cancelAnimationFrame(vehicleRafRef.current)
            vehicleRafRef.current = null
        }
    }, [])

    useEffect(() => {
        return () => {
            if (attentionRafRef.current) cancelAnimationFrame(attentionRafRef.current)
            attentionRafRef.current = null
        }
    }, [])

    const renderAttentionFrame = useCallback(
        (now: number) => {
            attentionRafRef.current = null
            const map = mapRef.current
            if (!map) return
            if (!ready) return

            const attentionSource = map.getSource('attention') as maplibregl.GeoJSONSource | undefined
            if (!attentionSource) return

            const next: AttentionEffect[] = []
            const features: FeatureCollection['features'] = []

            for (const effect of attentionEffectsRef.current) {
                const t = effect.durationMs <= 0 ? 1 : clamp((now - effect.startRealMs) / effect.durationMs, 0, 1)
                if (t >= 1) continue
                next.push(effect)

                if (effect.kind === 'pulse') {
                    features.push({
                        type: 'Feature',
                        geometry: {type: 'Point', coordinates: [effect.lng, effect.lat]},
                        properties: {kind: 'pulse', color: effect.color, t},
                    })
                } else {
                    features.push({
                        type: 'Feature',
                        geometry: {type: 'LineString', coordinates: effect.polyline},
                        properties: {kind: 'route', color: effect.color, t},
                    })
                }
            }

            attentionEffectsRef.current = next

            try {
                attentionSource.setData({type: 'FeatureCollection', features} as never)
            } catch {
                // ignore
            }

            if (next.length > 0) {
                attentionRafRef.current = requestAnimationFrame(renderAttentionFrame)
            }
        },
        [ready],
    )

    useEffect(() => {
        const map = mapRef.current
        if (!map) return
        if (!ready) return

        const attentionSource = map.getSource('attention') as maplibregl.GeoJSONSource | undefined
        if (!attentionSource) return

        if (!scenarioId || !snapshot || replay) {
            attentionEffectsRef.current = []
            attentionSeenRef.current = {set: new Set(), order: []}
            try {
                attentionSource.setData(emptyFc() as never)
            } catch {
                // ignore
            }
            return
        }

        const colorForEvent = (e: SandboxLatestEventDto) => {
            const msg = e.message ?? ''
            if (msg.includes('已取货')) return '#33dd88'
            if (msg.includes('已送达')) return '#33bbff'
            if (msg.includes('重算路线')) return '#ffaa33'
            if (msg.includes('故障')) return '#ff3366'
            if (msg.includes('已恢复')) return '#33dd88'
            return labelTextColor
        }

        const seen = attentionSeenRef.current
        const markSeen = (key: string) => {
            if (seen.set.has(key)) return false
            seen.set.add(key)
            seen.order.push(key)
            if (seen.order.length > 220) {
                const toDrop = seen.order.splice(0, seen.order.length - 180)
                for (const k of toDrop) seen.set.delete(k)
            }
            return true
        }

        const vehiclesById = toVehicleMap(snapshot.vehicles)
        const now = performance.now()
        let spawned = false

        for (const e of snapshot.latestEvents ?? []) {
            const key = `${e.tsMs}:${e.kind}:${e.message}:${e.itemId ?? ''}:${e.vehicleId ?? ''}`
            if (!markSeen(key)) continue

            const color = colorForEvent(e)
            const vehicleId = typeof e.vehicleId === 'number' ? e.vehicleId : null
            const itemId = typeof e.itemId === 'number' ? e.itemId : null

            if (vehicleId !== null) {
                const v = vehiclesById.get(vehicleId)
                if (v) {
                    attentionEffectsRef.current.push({
                        kind: 'pulse',
                        id: `pulse:${key}`,
                        lng: v.lng,
                        lat: v.lat,
                        color,
                        startRealMs: now,
                        durationMs: 1_800,
                    })
                    spawned = true
                }
            }

            if (itemId !== null && e.message.includes('重算路线')) {
                const route = snapshot.activeRoutes.find((r) => r.itemId === itemId)
                if (route && route.polyline && route.polyline.length > 1) {
                    attentionEffectsRef.current.push({
                        kind: 'route',
                        id: `route:${key}`,
                        polyline: route.polyline,
                        color,
                        startRealMs: now,
                        durationMs: 2_400,
                    })
                    spawned = true
                }
            }
        }

        if (spawned && !attentionRafRef.current) {
            attentionRafRef.current = requestAnimationFrame(renderAttentionFrame)
        }
    }, [labelTextColor, ready, replay, renderAttentionFrame, scenarioId, snapshot])

    useEffect(() => {
        const map = mapRef.current
        if (!map) return
        if (!ready) return

        const vehiclesSource = map.getSource('vehicles') as maplibregl.GeoJSONSource | undefined
        if (!vehiclesSource) return

        if (!snapshot || !scenarioId) {
            vehiclesInitializedRef.current = false
            vehicleRenderRef.current = null
            lastSelectedVehicleStateRef.current = null
            lastVehiclesRef.current = null
            lastVehiclesRealMsRef.current = null
            vehicleAnimRef.current = null
            vehiclesSource.setData(emptyFc() as never)
            return
        }

        const now = performance.now()
        const prevVehicles = lastVehiclesRef.current ?? snapshot.vehicles
        const prevNow = lastVehiclesRealMsRef.current
        const durationMs = prevNow ? clamp(now - prevNow, 80, 650) : 0

        vehicleAnimRef.current = {
            from: toVehicleMap(prevVehicles),
            to: toVehicleMap(snapshot.vehicles),
            startRealMs: now,
            durationMs,
        }
        lastVehiclesRef.current = snapshot.vehicles
        lastVehiclesRealMsRef.current = now

        const updateData = (vehiclesSource as any)?.updateData as undefined | ((diff: any) => unknown)
        const selectedVehicleId = selectedVehicleIdRef.current

        if (!vehicleRenderRef.current) {
            const byId = new Map<number, VehicleRenderEntry>()
            const order: VehicleRenderEntry[] = []
            const fc: VehicleFeatureCollection = {
                type: 'FeatureCollection',
                features: [],
            }

            for (const v of snapshot.vehicles) {
                const feature: VehicleFeature = {
                    type: 'Feature',
                    id: v.id,
                    geometry: {type: 'Point', coordinates: [v.lng, v.lat]},
                    properties: {
                        id: v.id,
                        status: v.status,
                        currentItemId: v.currentItemId ?? null,
                    },
                }
                const entry: VehicleRenderEntry = {
                    feature,
                    updateGeometry: {id: v.id, newGeometry: feature.geometry},
                }
                byId.set(v.id, entry)
                order.push(entry)
                fc.features.push(feature)
            }

            vehicleRenderRef.current = {fc, byId, order}
            vehiclesSource.setData(fc as never)
            vehiclesInitializedRef.current = true
        } else {
            const render = vehicleRenderRef.current
            const nextIds = new Set<number>()
            const add: VehicleFeature[] = []
            const update: any[] = []

            for (const v of snapshot.vehicles) {
                nextIds.add(v.id)
                const existing = render.byId.get(v.id)
                if (!existing) {
                    const feature: VehicleFeature = {
                        type: 'Feature',
                        id: v.id,
                        geometry: {type: 'Point', coordinates: [v.lng, v.lat]},
                        properties: {
                            id: v.id,
                            status: v.status,
                            currentItemId: v.currentItemId ?? null,
                        },
                    }
                    const entry: VehicleRenderEntry = {
                        feature,
                        updateGeometry: {id: v.id, newGeometry: feature.geometry},
                    }
                    render.byId.set(v.id, entry)
                    render.order.push(entry)
                    render.fc.features.push(feature)
                    add.push(feature)
                    continue
                }

                const props: Array<{ key: string; value: unknown }> = []
                if (existing.feature.properties.status !== v.status) {
                    existing.feature.properties.status = v.status
                    props.push({key: 'status', value: v.status})
                }
                const nextItemId = v.currentItemId ?? null
                if (existing.feature.properties.currentItemId !== nextItemId) {
                    existing.feature.properties.currentItemId = nextItemId
                    props.push({key: 'currentItemId', value: nextItemId})
                }

                if (props.length > 0) {
                    update.push({id: v.id, addOrUpdateProperties: props})
                }
            }

            const remove: Array<number | string> = []
            if (render.byId.size !== nextIds.size) {
                for (const id of render.byId.keys()) {
                    if (nextIds.has(id)) continue
                    remove.push(id)
                }

                if (remove.length > 0) {
                    for (const id of remove) {
                        render.byId.delete(Number(id))
                    }
                    render.order = render.order.filter((e) => !remove.includes(e.feature.id))
                    render.fc.features = render.order.map((e) => e.feature)
                    vehicleRenderRef.current = render
                }
            }

            if (typeof updateData === 'function') {
                if (add.length > 0 || update.length > 0 || remove.length > 0) {
                    try {
                        updateData.call(vehiclesSource, {add, update, remove})
                    } catch {
                        vehiclesSource.setData(render.fc as never)
                    }
                }
            } else if (add.length > 0 || update.length > 0 || remove.length > 0) {
                vehiclesSource.setData(render.fc as never)
            }
        }

        if (selectedVehicleId !== null && selectedVehicleId !== lastSelectedVehicleStateRef.current) {
            try {
                if (lastSelectedVehicleStateRef.current !== null) {
                    map.setFeatureState({
                        source: 'vehicles',
                        id: lastSelectedVehicleStateRef.current
                    }, {selected: false})
                }
                map.setFeatureState({source: 'vehicles', id: selectedVehicleId}, {selected: true})
                lastSelectedVehicleStateRef.current = selectedVehicleId
            } catch {
                // ignore
            }
        } else if (selectedVehicleId === null && lastSelectedVehicleStateRef.current !== null) {
            try {
                map.setFeatureState({source: 'vehicles', id: lastSelectedVehicleStateRef.current}, {selected: false})
            } catch {
                // ignore
            }
            lastSelectedVehicleStateRef.current = null
        }

        if (!vehicleRafRef.current) {
            vehicleRafRef.current = requestAnimationFrame(renderVehiclesFrame)
        }
    }, [ready, renderVehiclesFrame, scenarioId, snapshot])

    useEffect(() => {
        const map = mapRef.current
        if (!map) return
        if (!ready) return

        const vehiclesSource = map.getSource('vehicles') as maplibregl.GeoJSONSource | undefined
        if (!vehiclesSource) return

        const next = selectedVehicleId ?? null
        const prev = lastSelectedVehicleStateRef.current
        if (prev === next) return

        try {
            if (prev !== null) {
                map.setFeatureState({source: 'vehicles', id: prev}, {selected: false})
            }
            if (next !== null) {
                map.setFeatureState({source: 'vehicles', id: next}, {selected: true})
            }
            lastSelectedVehicleStateRef.current = next
        } catch {
            // ignore
        }
    }, [ready, selectedVehicleId])

    useEffect(() => {
        if (!ready) return
        if (!vehicleAnimRef.current) return
        if (vehicleRafRef.current) return
        vehicleRafRef.current = requestAnimationFrame(renderVehiclesFrame)
    }, [followSelectedVehicle, ready, renderVehiclesFrame, selectedVehicleId])

    useEffect(() => {
        if (!ready) return
        if (!driverViewEnabled) return
        if (!vehicleAnimRef.current) return
        if (vehicleRafRef.current) return
        vehicleRafRef.current = requestAnimationFrame(renderVehiclesFrame)
    }, [driverViewEnabled, ready, renderVehiclesFrame])

    const replayPositions = replay?.positions ?? null
    const replayCursorMs = typeof replay?.cursorMs === 'number' ? replay.cursorMs : null
    const replayFollow = replay?.follow ?? false
    const replayActive = !!replayPositions && replayPositions.length > 0 && typeof replayCursorMs === 'number'

    useEffect(() => {
        const map = mapRef.current
        if (!map) return
        if (!ready) return

        try {
            if (map.getLayer('vehicles-circle')) {
                map.setPaintProperty('vehicles-circle', 'circle-opacity', replayActive ? 0.25 : 0.95)
            }
            if (map.getLayer('routes-line')) {
                map.setPaintProperty(
                    'routes-line',
                    'line-opacity',
                    replayActive ? 0.15 : (['case', ['boolean', ['get', 'selected'], false], 0.9, 0.55] as never),
                )
            }
        } catch {
            // ignore
        }
    }, [ready, replayActive])

    useEffect(() => {
        const map = mapRef.current
        if (!map) return
        if (!ready) return

        const replayPathSource = map.getSource('replayPath') as maplibregl.GeoJSONSource | undefined
        if (!replayPathSource) return

        if (!replayPositions || replayPositions.length < 2) {
            replayPathSource.setData(emptyFc() as never)
            return
        }

        const coords = replayPositions.map((p) => [p.lng, p.lat])
        const path: FeatureCollection = {
            type: 'FeatureCollection',
            features: [
                {
                    type: 'Feature',
                    geometry: {type: 'LineString', coordinates: coords},
                    properties: {kind: 'replayPath'},
                },
            ],
        }

        replayPathSource.setData(path as never)
    }, [ready, replayPositions])

    useEffect(() => {
        const map = mapRef.current
        if (!map) return
        if (!ready) return

        const replayMarkerSource = map.getSource('replayMarker') as maplibregl.GeoJSONSource | undefined
        if (!replayMarkerSource) return

        if (!replayActive || !replayPositions || replayPositions.length === 0 || replayCursorMs === null) {
            replayMarkerSource.setData(emptyFc() as never)
            return
        }

        const idx = nearestIndexByTs(replayPositions, replayCursorMs)
        const cur = replayPositions[clamp(idx, 0, replayPositions.length - 1)]
        const marker: FeatureCollection = {
            type: 'FeatureCollection',
            features: [
                {
                    type: 'Feature',
                    geometry: {type: 'Point', coordinates: [cur.lng, cur.lat]},
                    properties: {kind: 'replayMarker', tsMs: cur.tsMs},
                },
            ],
        }

        replayMarkerSource.setData(marker as never)

        if (replayFollow) {
            try {
                map.jumpTo({center: [cur.lng, cur.lat]})
            } catch {
                // ignore
            }
        }
    }, [ready, replayActive, replayCursorMs, replayFollow, replayPositions])

    useEffect(() => {
        const map = mapRef.current
        if (!map) return
        if (!ready) return

        if (mapMode === '3d') enable3d(map)
        else disable3d(map)
    }, [mapMode, ready])

    useEffect(() => {
        const map = mapRef.current
        if (!map) return
        if (!bbox) return
        if (!ready) return

        const [south, west, north, east] = bbox
        map.fitBounds(
            [
                [west, south],
                [east, north],
            ],
            {padding: 64, duration: 600},
        )
    }, [bbox, ready])

    useEffect(() => {
        const map = mapRef.current
        if (!map) return
        if (!ready) return

        const nodesSource = map.getSource('nodes') as maplibregl.GeoJSONSource | undefined
        if (!nodesSource) return

        const nodesFc: FeatureCollection = {
            type: 'FeatureCollection',
            features: (nodes ?? []).map((n) => ({
                type: 'Feature',
                geometry: {type: 'Point', coordinates: [n.lng, n.lat]},
                properties: {
                    id: n.id,
                    name: n.name,
                    kind: n.kind,
                    enabled: n.enabled,
                    selected: n.id === selectedNodeId,
                },
            })),
        }

        nodesSource.setData(nodesFc as never)
    }, [nodes, ready, selectedNodeId])

    useEffect(() => {
        const map = mapRef.current
        if (!map) return
        if (!ready) return

        const routesSource = map.getSource('routes') as maplibregl.GeoJSONSource | undefined
        if (!routesSource) return

        const routes = snapshot?.activeRoutes ?? []
        const routeSig = routes
            .map((r) => {
                const head = r.polyline?.[0]
                const tail = r.polyline?.[r.polyline.length - 1]
                const headKey = head ? `${head[0]},${head[1]}` : ''
                const tailKey = tail ? `${tail[0]},${tail[1]}` : ''
                return `${r.itemId}:${r.planType}:${r.polyline.length}:${headKey}:${tailKey}`
            })
            .join('|')

        const hash = `${routeSig}|sel:${selectedItemId ?? ''}`
        if (hash === lastRoutesHashRef.current) return
        lastRoutesHashRef.current = hash

        const fc: FeatureCollection = {
            type: 'FeatureCollection',
            features: routes.map((r) => ({
                type: 'Feature',
                geometry: {type: 'LineString', coordinates: r.polyline},
                properties: {
                    itemId: r.itemId,
                    planType: r.planType,
                    selected: r.itemId === selectedItemId,
                },
            })),
        }

        routesSource.setData(fc as never)
    }, [ready, selectedItemId, snapshot])

    useEffect(() => {
        const map = mapRef.current
        if (!map) return
        if (!ready) return

        const adHocRouteSource = map.getSource('adHocRoute') as maplibregl.GeoJSONSource | undefined
        const adHocPointsSource = map.getSource('adHocRoutePoints') as maplibregl.GeoJSONSource | undefined
        if (!adHocRouteSource || !adHocPointsSource) return

        const start = adHocRoute?.start ?? null
        const end = adHocRoute?.end ?? null
        const polyline = adHocRoute?.polyline ?? null
        const head = polyline?.[0]
        const tail = polyline && polyline.length > 0 ? polyline[polyline.length - 1] : null
        const headKey = head ? `${head[0]},${head[1]}` : ''
        const tailKey = tail ? `${tail[0]},${tail[1]}` : ''
        const hash = `${start?.join(',') ?? ''}|${end?.join(',') ?? ''}|${polyline?.length ?? 0}:${headKey}:${tailKey}`
        if (hash === lastAdHocRouteHashRef.current) return
        lastAdHocRouteHashRef.current = hash

        const pointsFc: FeatureCollection = {
            type: 'FeatureCollection',
            features: [
                ...(start
                    ? [
                        {
                            type: 'Feature' as const,
                            geometry: {type: 'Point' as const, coordinates: start},
                            properties: {kind: 'start'},
                        },
                    ]
                    : []),
                ...(end
                    ? [
                        {
                            type: 'Feature' as const,
                            geometry: {type: 'Point' as const, coordinates: end},
                            properties: {kind: 'end'},
                        },
                    ]
                    : []),
            ],
        }
        adHocPointsSource.setData(pointsFc as never)

        if (!polyline || polyline.length < 2) {
            adHocRouteSource.setData(emptyFc() as never)
            return
        }

        const lineFc: FeatureCollection = {
            type: 'FeatureCollection',
            features: [
                {
                    type: 'Feature',
                    geometry: {type: 'LineString', coordinates: polyline},
                    properties: {kind: 'adHocRoute'},
                },
            ],
        }
        adHocRouteSource.setData(lineFc as never)
    }, [adHocRoute, ready])

    useEffect(() => {
        const map = mapRef.current
        if (!map) return
        if (!ready) return

        const eventAreasSource = map.getSource('eventAreas') as maplibregl.GeoJSONSource | undefined
        if (!eventAreasSource) return

        const areas = snapshot?.eventAreas ?? []
        const sig = areas.map((e) => `${e.id}:${e.active ? 1 : 0}`).join('|')
        if (sig === lastEventAreasHashRef.current) return
        lastEventAreasHashRef.current = sig

        const fc: FeatureCollection = {
            type: 'FeatureCollection',
            features: areas.map((e) => ({
                type: 'Feature',
                geometry: bboxToPolygon(e.bbox),
                properties: {
                    id: e.id,
                    name: e.name,
                    active: e.active,
                },
            })),
        }

        eventAreasSource.setData(fc as never)
    }, [ready, snapshot])

    useEffect(() => {
        const map = mapRef.current
        if (!map) return
        if (!ready) return
        if (followSelectedVehicle) return
        if (!nodes || nodes.length === 0) return
        if (!selectedNodeId) return

        const node = nodes.find((n) => n.id === selectedNodeId)
        if (!node) return

        map.easeTo({center: [node.lng, node.lat], zoom: Math.max(map.getZoom(), 13), duration: 500})
    }, [followSelectedVehicle, nodes, ready, selectedNodeId])

    useEffect(() => {
        const map = mapRef.current
        if (!map) return
        if (!ready) return
        if (followSelectedVehicle) {
            lastSelectedItemViewRef.current = ''
            return
        }
        if (!snapshot) return
        if (!selectedItemId) {
            lastSelectedItemViewRef.current = ''
            return
        }

        const route = snapshot.activeRoutes.find((r) => r.itemId === selectedItemId)
        if (!route) return

        const polyline = route.polyline ?? []
        if (polyline.length === 0) return

        const [firstLng, firstLat] = polyline[0]
        if (typeof firstLng !== 'number' || typeof firstLat !== 'number') return

        const [lastLng, lastLat] = polyline[polyline.length - 1]
        if (typeof lastLng !== 'number' || typeof lastLat !== 'number') return

        const viewKey = `${route.itemId}:${route.planType}:${polyline.length}:${firstLng},${firstLat}:${lastLng},${lastLat}`
        if (viewKey === lastSelectedItemViewRef.current) return
        lastSelectedItemViewRef.current = viewKey

        const routeBbox = bboxOfLngLatPoints(polyline.map(([lng, lat]) => ({lng, lat})))
        if (!routeBbox) return

        const [south, west, north, east] = routeBbox
        map.fitBounds(
            [
                [west, south],
                [east, north],
            ],
            {padding: 96, duration: 600},
        )
    }, [followSelectedVehicle, ready, selectedItemId, snapshot])

    useEffect(() => {
        const map = mapRef.current
        if (!map) return
        if (!ready) return
        if (followSelectedVehicle) {
            lastSelectedVehicleViewRef.current = null
            return
        }
        if (!snapshot) return
        if (!selectedVehicleId) {
            lastSelectedVehicleViewRef.current = null
            return
        }
        if (lastSelectedVehicleViewRef.current === selectedVehicleId) return
        lastSelectedVehicleViewRef.current = selectedVehicleId

        const vehicle = snapshot.vehicles.find((v) => v.id === selectedVehicleId)
        if (!vehicle) return

        map.easeTo({center: [vehicle.lng, vehicle.lat], zoom: Math.max(map.getZoom(), 13), duration: 500})
    }, [followSelectedVehicle, ready, selectedVehicleId, snapshot])

    return (
        <div data-testid="map-root" style={{position: 'absolute', inset: 0, zIndex: 0}}>
            <div ref={mapContainerRef} style={{position: 'absolute', inset: 0, zIndex: 0}}/>
            {boxRect ? (
                <div
                    data-testid="map-box-select-rect"
                    style={{
                        position: 'absolute',
                        left: boxRect.left,
                        top: boxRect.top,
                        width: boxRect.width,
                        height: boxRect.height,
                        borderRadius: 10,
                        border: '1px dashed rgba(255, 51, 102, 0.9)',
                        background: 'rgba(255, 51, 102, 0.14)',
                        boxShadow: '0 0 0 1px rgba(0, 0, 0, 0.25) inset',
                        pointerEvents: 'none',
                    }}
                />
            ) : null}
        </div>
    )
}
