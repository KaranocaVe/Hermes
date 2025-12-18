import { useEffect, useMemo, useRef, useState } from 'react'
import maplibregl, { type Map as MapLibreMap } from 'maplibre-gl'

import type { Bbox, NodeDto, SandboxSnapshotDto, VehiclePositionEventDto } from '@/shared/api/types'

type FeatureCollection = {
  type: 'FeatureCollection'
  features: Array<{
    type: 'Feature'
    geometry: { type: string; coordinates: unknown }
    properties?: Record<string, unknown>
  }>
}

export type MapMode = '2d' | '3d'

type ReplayOverlay = {
  positions: VehiclePositionEventDto[] | null
  cursorMs: number | null
  follow: boolean
}

function bboxToPolygon(bbox: Bbox) {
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

function emptyFc(): FeatureCollection {
  return { type: 'FeatureCollection', features: [] }
}

function getDefaultStyleUrl() {
  const override = import.meta.env.VITE_MAP_STYLE_URL as string | undefined
  if (override) return override
  return 'https://basemaps.cartocdn.com/gl/dark-matter-gl-style/style.json'
}

function tryAddSky(map: MapLibreMap) {
  if (map.getLayer('hermes-sky')) return
  try {
    map.addLayer({
      id: 'hermes-sky',
      type: 'sky',
      paint: {
        'sky-type': 'atmosphere',
        'sky-atmosphere-sun': [0.0, 0.0],
        'sky-atmosphere-sun-intensity': 15,
      },
    } as never)
  } catch {
    // ignore - style may not support sky on some renderers
  }
}

function ensureTerrain(map: MapLibreMap) {
  const terrainTileJsonUrl = (import.meta.env.VITE_TERRAIN_TILEJSON_URL as string | undefined) ?? undefined
  if (terrainTileJsonUrl === 'off') return

  if (!map.getSource('hermes-dem')) {
    map.addSource('hermes-dem', {
      type: 'raster-dem',
      url: terrainTileJsonUrl || 'https://demotiles.maplibre.org/terrain-tiles/tiles.json',
      tileSize: 256,
    })
  }

  try {
    map.setTerrain({ source: 'hermes-dem', exaggeration: 1.15 })
  } catch {
    // ignore if terrain unsupported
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

function enable3d(map: MapLibreMap) {
  map.setMaxPitch(85)
  map.easeTo({ pitch: 60, bearing: -20, duration: 650 })
  ensureTerrain(map)
  tryAddSky(map)
  tryAdd3dBuildings(map)
}

function disable3d(map: MapLibreMap) {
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
  if (map.getLayer('hermes-sky')) {
    try {
      map.removeLayer('hermes-sky')
    } catch {
      // ignore
    }
  }
  map.easeTo({ pitch: 0, bearing: 0, duration: 450 })
}

function bboxOfLngLatPoints(points: Array<{ lng: number; lat: number }>): Bbox | null {
  if (points.length === 0) return null
  let minLng = Number.POSITIVE_INFINITY
  let maxLng = Number.NEGATIVE_INFINITY
  let minLat = Number.POSITIVE_INFINITY
  let maxLat = Number.NEGATIVE_INFINITY
  for (const p of points) {
    minLng = Math.min(minLng, p.lng)
    maxLng = Math.max(maxLng, p.lng)
    minLat = Math.min(minLat, p.lat)
    maxLat = Math.max(maxLat, p.lat)
  }
  return [minLat, minLng, maxLat, maxLng]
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
  onSelectItemId,
  onSelectVehicleId,
  onSelectNodeId,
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
  onSelectItemId?: (itemId: number | null) => void
  onSelectVehicleId?: (vehicleId: number | null) => void
  onSelectNodeId?: (nodeId: number | null) => void
}) {
  const mapContainerRef = useRef<HTMLDivElement | null>(null)
  const mapRef = useRef<MapLibreMap | null>(null)
  const [ready, setReady] = useState(false)
  const mapModeRef = useRef<MapMode>(mapMode)
  const showRoadsRef = useRef<boolean>(showRoads)
  const onSelectItemIdRef = useRef(onSelectItemId)
  const onSelectVehicleIdRef = useRef(onSelectVehicleId)
  const onSelectNodeIdRef = useRef(onSelectNodeId)

  const styleUrl = useMemo(() => getDefaultStyleUrl(), [])

  useEffect(() => {
    mapModeRef.current = mapMode
  }, [mapMode])

  useEffect(() => {
    showRoadsRef.current = showRoads
  }, [showRoads])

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

    const map = new maplibregl.Map({
      container: mapContainerRef.current,
      style: styleUrl,
      center: [104.07, 30.67],
      zoom: 11,
      pitch: mapModeRef.current === '3d' ? 55 : 0,
      bearing: mapModeRef.current === '3d' ? -20 : 0,
      attributionControl: false,
    })

    map.addControl(new maplibregl.NavigationControl({ visualizePitch: true }), 'top-right')
    map.addControl(new maplibregl.AttributionControl({ compact: true }), 'bottom-right')

    map.on('load', () => {
      if (mapModeRef.current === '3d') enable3d(map)

      map.addSource('roads', { type: 'geojson', data: emptyFc() as never })
      map.addSource('replayPath', { type: 'geojson', data: emptyFc() as never })
      map.addSource('replayMarker', { type: 'geojson', data: emptyFc() as never })
      map.addSource('vehicles', { type: 'geojson', data: emptyFc() as never })
      map.addSource('routes', { type: 'geojson', data: emptyFc() as never })
      map.addSource('eventAreas', { type: 'geojson', data: emptyFc() as never })
      map.addSource('nodes', { type: 'geojson', data: emptyFc() as never })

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
          'line-width': 2,
          'line-opacity': 0.6,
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
            'FASTEST',
            '#ff3366',
            'CHEAPEST',
            '#33dd88',
            'BEST',
            '#33bbff',
            'AIR_ONLY',
            '#ffaa33',
            '#888888',
          ],
          'line-width': ['case', ['boolean', ['get', 'selected'], false], 5, 3],
          'line-opacity': ['case', ['boolean', ['get', 'selected'], false], 0.9, 0.55],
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
        id: 'vehicles-circle',
        type: 'circle',
        source: 'vehicles',
        paint: {
          'circle-color': ['case', ['boolean', ['get', 'selected'], false], '#ffffff', '#00d4ff'],
          'circle-radius': ['case', ['boolean', ['get', 'selected'], false], 7, 5],
          'circle-opacity': 0.95,
          'circle-stroke-color': '#0b1020',
          'circle-stroke-width': 2,
        },
      })

      map.addLayer({
        id: 'replayMarker-circle',
        type: 'circle',
        source: 'replayMarker',
        paint: {
          'circle-color': '#ffaa33',
          'circle-radius': 8,
          'circle-opacity': 0.95,
          'circle-stroke-color': '#0b1020',
          'circle-stroke-width': 2,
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
          'circle-radius': ['case', ['boolean', ['get', 'selected'], false], 7, 5],
          'circle-opacity': ['case', ['boolean', ['get', 'enabled'], true], 0.95, 0.4],
          'circle-stroke-color': '#0b1020',
          'circle-stroke-width': 2,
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
          'text-color': '#e7ecff',
          'text-halo-color': 'rgba(11, 16, 32, 0.75)',
          'text-halo-width': 1.25,
        },
      })

      map.on('mouseenter', 'vehicles-circle', () => {
        map.getCanvas().style.cursor = 'pointer'
      })
      map.on('mouseleave', 'vehicles-circle', () => {
        map.getCanvas().style.cursor = ''
      })
      map.on('mouseenter', 'routes-line', () => {
        map.getCanvas().style.cursor = 'pointer'
      })
      map.on('mouseleave', 'routes-line', () => {
        map.getCanvas().style.cursor = ''
      })
      map.on('mouseenter', 'nodes-circle', () => {
        map.getCanvas().style.cursor = 'pointer'
      })
      map.on('mouseleave', 'nodes-circle', () => {
        map.getCanvas().style.cursor = ''
      })

      map.on('click', 'vehicles-circle', (e) => {
        const feature = e.features?.[0]
        const id = feature?.properties?.id
        if (typeof id === 'number') onSelectVehicleIdRef.current?.(id)
        else if (typeof id === 'string' && id) onSelectVehicleIdRef.current?.(Number(id))
      })

      map.on('click', 'routes-line', (e) => {
        const feature = e.features?.[0]
        const id = feature?.properties?.itemId
        if (typeof id === 'number') onSelectItemIdRef.current?.(id)
        else if (typeof id === 'string' && id) onSelectItemIdRef.current?.(Number(id))
      })

      map.on('click', 'nodes-circle', (e) => {
        const feature = e.features?.[0]
        const id = feature?.properties?.id
        if (typeof id === 'number') onSelectNodeIdRef.current?.(id)
        else if (typeof id === 'string' && id) onSelectNodeIdRef.current?.(Number(id))
      })

      map.on('click', (e) => {
        const hit = map.queryRenderedFeatures(e.point, {
          layers: ['vehicles-circle', 'routes-line', 'nodes-circle'],
        })
        if (hit.length > 0) return
        onSelectItemIdRef.current?.(null)
        onSelectVehicleIdRef.current?.(null)
        onSelectNodeIdRef.current?.(null)
      })

      setReady(true)
    })

    mapRef.current = map
    return () => {
      mapRef.current?.remove()
      mapRef.current = null
      setReady(false)
    }
  }, [styleUrl])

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

    if (!scenarioId) {
      roadsSource.setData(emptyFc() as never)
      return
    }

    roadsSource.setData(`/api/roads?v=${scenarioId}`)
  }, [ready, scenarioId])

  useEffect(() => {
    const map = mapRef.current
    if (!map) return
    if (!ready) return

    const replayPathSource = map.getSource('replayPath') as maplibregl.GeoJSONSource | undefined
    const replayMarkerSource = map.getSource('replayMarker') as maplibregl.GeoJSONSource | undefined
    if (!replayPathSource || !replayMarkerSource) return

    const positions = replay?.positions ?? []
    const cursorMs = typeof replay?.cursorMs === 'number' ? replay.cursorMs : null
    const replayActive = positions.length > 0 && typeof cursorMs === 'number'

    try {
      map.setPaintProperty('vehicles-circle', 'circle-opacity', replayActive ? 0.25 : 0.95)
      map.setPaintProperty(
        'routes-line',
        'line-opacity',
        replayActive ? 0.15 : (['case', ['boolean', ['get', 'selected'], false], 0.9, 0.55] as never),
      )
    } catch {
      // ignore
    }

    if (!replayActive || cursorMs === null) {
      replayPathSource.setData(emptyFc() as never)
      replayMarkerSource.setData(emptyFc() as never)
      return
    }

    const coords = positions.map((p) => [p.lng, p.lat])
    const idx = nearestIndexByTs(positions, cursorMs)
    const cur = positions[Math.min(Math.max(idx, 0), positions.length - 1)]

    const path: FeatureCollection =
      coords.length >= 2
        ? {
            type: 'FeatureCollection',
            features: [
              {
                type: 'Feature',
                geometry: { type: 'LineString', coordinates: coords },
                properties: { kind: 'replayPath' },
              },
            ],
          }
        : emptyFc()

    const marker: FeatureCollection = {
      type: 'FeatureCollection',
      features: [
        {
          type: 'Feature',
          geometry: { type: 'Point', coordinates: [cur.lng, cur.lat] },
          properties: { kind: 'replayMarker', tsMs: cur.tsMs },
        },
      ],
    }

    replayPathSource.setData(path as never)
    replayMarkerSource.setData(marker as never)

    if (replay?.follow) {
      map.easeTo({ center: [cur.lng, cur.lat], duration: 220 })
    }
  }, [ready, replay])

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
      { padding: 64, duration: 600 },
    )
  }, [bbox, ready])

  useEffect(() => {
    const map = mapRef.current
    if (!map) return
    if (!ready) return

    const nodesFc: FeatureCollection = {
      type: 'FeatureCollection',
      features: (nodes ?? []).map((n) => ({
        type: 'Feature',
        geometry: { type: 'Point', coordinates: [n.lng, n.lat] },
        properties: {
          id: n.id,
          name: n.name,
          kind: n.kind,
          enabled: n.enabled,
          selected: n.id === selectedNodeId,
        },
      })),
    }

    const vehicles: FeatureCollection = {
      type: 'FeatureCollection',
      features: (snapshot?.vehicles ?? []).map((v) => ({
        type: 'Feature',
        geometry: { type: 'Point', coordinates: [v.lng, v.lat] },
        properties: {
          id: v.id,
          status: v.status,
          currentItemId: v.currentItemId,
          selected: v.id === selectedVehicleId,
        },
      })),
    }

    const routes: FeatureCollection = {
      type: 'FeatureCollection',
      features: (snapshot?.activeRoutes ?? []).map((r) => ({
        type: 'Feature',
        geometry: { type: 'LineString', coordinates: r.polyline },
        properties: {
          itemId: r.itemId,
          planType: r.planType,
          selected: r.itemId === selectedItemId,
        },
      })),
    }

    const eventAreas: FeatureCollection = {
      type: 'FeatureCollection',
      features: (snapshot?.eventAreas ?? []).map((e) => ({
        type: 'Feature',
        geometry: bboxToPolygon(e.bbox),
        properties: {
          id: e.id,
          name: e.name,
          active: e.active,
        },
      })),
    }

    const nodesSource = map.getSource('nodes') as maplibregl.GeoJSONSource | undefined
    const vehiclesSource = map.getSource('vehicles') as maplibregl.GeoJSONSource | undefined
    const routesSource = map.getSource('routes') as maplibregl.GeoJSONSource | undefined
    const eventAreasSource = map.getSource('eventAreas') as maplibregl.GeoJSONSource | undefined

    nodesSource?.setData(nodesFc as never)
    vehiclesSource?.setData(vehicles as never)
    routesSource?.setData(routes as never)
    eventAreasSource?.setData(eventAreas as never)
  }, [nodes, ready, selectedItemId, selectedNodeId, selectedVehicleId, snapshot])

  useEffect(() => {
    const map = mapRef.current
    if (!map) return
    if (!ready) return
    if (followSelectedVehicle) return
    if (!nodes || nodes.length === 0) return
    if (!selectedNodeId) return

    const node = nodes.find((n) => n.id === selectedNodeId)
    if (!node) return

    map.easeTo({ center: [node.lng, node.lat], zoom: Math.max(map.getZoom(), 13), duration: 500 })
  }, [followSelectedVehicle, nodes, ready, selectedNodeId])

  useEffect(() => {
    const map = mapRef.current
    if (!map) return
    if (!ready) return
    if (!snapshot) return
    if (!followSelectedVehicle) return
    if (!selectedVehicleId) return

    const vehicle = snapshot.vehicles.find((v) => v.id === selectedVehicleId)
    if (!vehicle) return

    map.easeTo({ center: [vehicle.lng, vehicle.lat], duration: 300 })
  }, [followSelectedVehicle, ready, selectedVehicleId, snapshot])

  useEffect(() => {
    const map = mapRef.current
    if (!map) return
    if (!ready) return
    if (followSelectedVehicle) return
    if (!snapshot) return
    if (!selectedItemId) return

    const route = snapshot.activeRoutes.find((r) => r.itemId === selectedItemId)
    if (!route) return

    const polyline = route.polyline ?? []
    if (polyline.length === 0) return

    const [firstLng, firstLat] = polyline[0]
    if (typeof firstLng !== 'number' || typeof firstLat !== 'number') return

    const routeBbox = bboxOfLngLatPoints(polyline.map(([lng, lat]) => ({ lng, lat })))
    if (!routeBbox) return

    const [south, west, north, east] = routeBbox
    map.fitBounds(
      [
        [west, south],
        [east, north],
      ],
      { padding: 96, duration: 600 },
    )
  }, [followSelectedVehicle, ready, selectedItemId, snapshot])

  return <div ref={mapContainerRef} style={{ position: 'absolute', inset: 0 }} />
}
