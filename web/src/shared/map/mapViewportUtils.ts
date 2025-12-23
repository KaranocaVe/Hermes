/** MapViewport 工具函数：用于 bbox/相机/实体选择等计算。 */
import type {Bbox, SandboxVehicleSnapshotDto} from '@/shared/api/types'
import type {Map as MapLibreMap} from 'maplibre-gl'

export function bboxToPolygon(bbox: Bbox) {
    const [south, west, north, east] = bbox
    return {
        type: 'Polygon',
        coordinates: [
            [
                [west, south],
                [east, south],
                [east, north],
                [west, north],
                [west, south],
            ],
        ],
    }
}

export function safeNumber(value: unknown) {
    if (typeof value === 'number' && Number.isFinite(value)) return value
    if (typeof value === 'string' && value.trim()) {
        const n = Number(value)
        if (Number.isFinite(n)) return n
    }
    return null
}

export function safeString(value: unknown) {
    if (typeof value === 'string') return value
    if (typeof value === 'number' && Number.isFinite(value)) return String(value)
    return null
}

export function safeBoolean(value: unknown) {
    if (typeof value === 'boolean') return value
    if (value === 1 || value === '1') return true
    if (value === 0 || value === '0') return false
    return null
}

export function buildMapHoverTooltip({
                                         title,
                                         subtitle,
                                         rows,
                                         hint,
                                     }: {
    title: string
    subtitle?: string
    rows?: Array<[key: string, value: string]>
    hint?: string
}) {
    const root = document.createElement('div')
    root.setAttribute('data-testid', 'map-hover-tooltip')
    root.className = 'hermes-map-tooltip__content'

    const titleEl = document.createElement('div')
    titleEl.className = 'hermes-map-tooltip__title'
    titleEl.textContent = title
    root.appendChild(titleEl)

    if (subtitle) {
        const subtitleEl = document.createElement('div')
        subtitleEl.className = 'hermes-map-tooltip__subtitle'
        subtitleEl.textContent = subtitle
        root.appendChild(subtitleEl)
    }

    if (rows && rows.length > 0) {
        const kv = document.createElement('div')
        kv.className = 'hermes-map-tooltip__kv'
        for (const [key, value] of rows) {
            const row = document.createElement('div')
            row.className = 'hermes-map-tooltip__kv-row'

            const k = document.createElement('span')
            k.className = 'hermes-map-tooltip__kv-key'
            k.textContent = key

            const v = document.createElement('span')
            v.className = 'hermes-map-tooltip__kv-value'
            v.textContent = value

            row.appendChild(k)
            row.appendChild(v)
            kv.appendChild(row)
        }
        root.appendChild(kv)
    }

    if (hint) {
        const hintEl = document.createElement('div')
        hintEl.className = 'hermes-map-tooltip__hint'
        hintEl.textContent = hint
        root.appendChild(hintEl)
    }

    return root
}

export function getDefaultStyleUrl(theme: 'dark' | 'light' = 'dark') {
    const override = import.meta.env.VITE_MAP_STYLE_URL as string | undefined
    if (override) return override

    const lightOverride = import.meta.env.VITE_MAP_STYLE_URL_LIGHT as string | undefined
    const darkOverride = import.meta.env.VITE_MAP_STYLE_URL_DARK as string | undefined
    if (theme === 'light') {
        return lightOverride || 'https://basemaps.cartocdn.com/gl/positron-gl-style/style.json'
    }
    return darkOverride || 'https://basemaps.cartocdn.com/gl/dark-matter-gl-style/style.json'
}

function ensureTerrain(map: MapLibreMap) {
    const terrainTileJsonUrl = (import.meta.env.VITE_TERRAIN_TILEJSON_URL as string | undefined) ?? undefined
    if (terrainTileJsonUrl === 'off') return

    try {
        if (!map.getSource('hermes-dem')) {
            map.addSource('hermes-dem', {
                type: 'raster-dem',
                url: terrainTileJsonUrl || 'https://demotiles.maplibre.org/terrain-tiles/tiles.json',
                tileSize: 256,
            })
        }

        try {
            map.setTerrain({source: 'hermes-dem', exaggeration: 1.15})
        } catch {
            // ignore if terrain unsupported
        }
    } catch {
        // ignore if raster-dem unsupported
    }
}

function firstLabelLayerId(map: MapLibreMap) {
    const layers = map.getStyle().layers ?? []
    for (const layer of layers) {
        if (layer.type !== 'symbol') continue
        const layout = layer.layout as Record<string, unknown> | undefined
        if (layout && 'text-field' in layout) return layer.id
    }
    return null
}

function tryAdd3dBuildings(map: MapLibreMap) {
    if (map.getLayer('hermes-3d-buildings')) return

    const layers = map.getStyle().layers ?? []
    const candidate = layers.find((layer) => {
        if (layer.type !== 'fill') return false
        if (!layer.id.toLowerCase().includes('building')) return false
        const anyLayer = layer as unknown as { source?: string; ['source-layer']?: string }
        return !!anyLayer.source && !!anyLayer['source-layer']
    }) as unknown as { id: string; source: string; ['source-layer']: string; filter?: unknown } | undefined

    if (!candidate) return

    const labelId = firstLabelLayerId(map)

    try {
        const filter = (candidate.filter ?? ['==', ['geometry-type'], 'Polygon']) as never
        map.addLayer(
            {
                id: 'hermes-3d-buildings',
                type: 'fill-extrusion',
                source: candidate.source,
                'source-layer': candidate['source-layer'],
                minzoom: 14,
                filter,
                paint: {
                    'fill-extrusion-color': '#a9b1c8',
                    'fill-extrusion-opacity': 0.55,
                    'fill-extrusion-height': ['coalesce', ['get', 'render_height'], ['get', 'height'], 10],
                    'fill-extrusion-base': ['coalesce', ['get', 'render_min_height'], ['get', 'min_height'], 0],
                },
            },
            labelId ?? undefined,
        )
    } catch {
        // ignore if style missing required source-layer
    }
}

export function enable3d(map: MapLibreMap, opts?: { animate?: boolean }) {
    map.setMaxPitch(85)
    const animate = opts?.animate ?? true
    if (animate) {
        map.easeTo({pitch: 60, bearing: -20, duration: 650})
    }
    ensureTerrain(map)
    tryAdd3dBuildings(map)
}

export function disable3d(map: MapLibreMap) {
    try {
        map.setTerrain(null)
    } catch {
        // ignore
    }
    if (map.getLayer('hermes-3d-buildings')) {
        try {
            map.removeLayer('hermes-3d-buildings')
        } catch {
            // ignore
        }
    }
    map.easeTo({pitch: 0, bearing: 0, duration: 450})
}

export function bboxOfLngLatPoints(points: Array<{ lng: number; lat: number }>): Bbox | null {
    if (points.length <= 0) return null
    let minLng = Number.POSITIVE_INFINITY
    let minLat = Number.POSITIVE_INFINITY
    let maxLng = Number.NEGATIVE_INFINITY
    let maxLat = Number.NEGATIVE_INFINITY

    for (const p of points) {
        minLng = Math.min(minLng, p.lng)
        minLat = Math.min(minLat, p.lat)
        maxLng = Math.max(maxLng, p.lng)
        maxLat = Math.max(maxLat, p.lat)
    }

    if (!Number.isFinite(minLng) || !Number.isFinite(minLat) || !Number.isFinite(maxLng) || !Number.isFinite(maxLat)) return null
    return [minLat, minLng, maxLat, maxLng]
}

export function lerp(a: number, b: number, t: number) {
    return a + (b - a) * t
}

export function toVehicleMap(vehicles: SandboxVehicleSnapshotDto[]) {
    const map = new Map<number, SandboxVehicleSnapshotDto>()
    for (const v of vehicles) {
        map.set(v.id, v)
    }
    return map
}
