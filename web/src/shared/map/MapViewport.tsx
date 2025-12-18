import { useEffect, useMemo, useRef } from 'react'
import maplibregl, { type Map as MapLibreMap } from 'maplibre-gl'

import type { Bbox, SandboxSnapshotDto } from '@/shared/api/types'

type FeatureCollection = {
  type: 'FeatureCollection'
  features: Array<{
    type: 'Feature'
    geometry: { type: string; coordinates: unknown }
    properties?: Record<string, unknown>
  }>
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

export function MapViewport({
  bbox,
  snapshot,
  selectedItemId,
  selectedVehicleId,
}: {
  bbox: Bbox | null
  snapshot: SandboxSnapshotDto | null
  selectedItemId: number | null
  selectedVehicleId: number | null
}) {
  const mapContainerRef = useRef<HTMLDivElement | null>(null)
  const mapRef = useRef<MapLibreMap | null>(null)

  const styleUrl = useMemo(() => {
    const override = import.meta.env.VITE_MAP_STYLE_URL as string | undefined
    if (override) return override
    return 'https://basemaps.cartocdn.com/gl/voyager-gl-style/style.json'
  }, [])

  useEffect(() => {
    if (!mapContainerRef.current) return
    if (mapRef.current) return

    const map = new maplibregl.Map({
      container: mapContainerRef.current,
      style: styleUrl,
      center: [104.07, 30.67],
      zoom: 11,
      attributionControl: false,
    })

    map.addControl(new maplibregl.NavigationControl({ visualizePitch: true }), 'top-right')
    map.addControl(new maplibregl.AttributionControl({ compact: true }), 'bottom-right')

    map.on('load', () => {
      map.addSource('vehicles', { type: 'geojson', data: emptyFc() as never })
      map.addSource('routes', { type: 'geojson', data: emptyFc() as never })
      map.addSource('eventAreas', { type: 'geojson', data: emptyFc() as never })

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
    })

    mapRef.current = map
    return () => {
      mapRef.current?.remove()
      mapRef.current = null
    }
  }, [styleUrl])

  useEffect(() => {
    const map = mapRef.current
    if (!map) return
    if (!bbox) return
    if (!map.isStyleLoaded()) return

    const [south, west, north, east] = bbox
    map.fitBounds(
      [
        [west, south],
        [east, north],
      ],
      { padding: 64, duration: 600 },
    )
  }, [bbox])

  useEffect(() => {
    const map = mapRef.current
    if (!map) return
    if (!map.isStyleLoaded()) return

    const vehicles: FeatureCollection = snapshot
      ? {
          type: 'FeatureCollection',
          features: snapshot.vehicles.map((v) => ({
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
      : emptyFc()

    const routes: FeatureCollection = snapshot
      ? {
          type: 'FeatureCollection',
          features: snapshot.activeRoutes.map((r) => ({
            type: 'Feature',
            geometry: { type: 'LineString', coordinates: r.polyline },
            properties: {
              itemId: r.itemId,
              planType: r.planType,
              selected: r.itemId === selectedItemId,
            },
          })),
        }
      : emptyFc()

    const eventAreas: FeatureCollection = snapshot
      ? {
          type: 'FeatureCollection',
          features: snapshot.eventAreas.map((e) => ({
            type: 'Feature',
            geometry: bboxToPolygon(e.bbox),
            properties: {
              id: e.id,
              name: e.name,
              active: e.active,
            },
          })),
        }
      : emptyFc()

    const vehiclesSource = map.getSource('vehicles') as maplibregl.GeoJSONSource | undefined
    const routesSource = map.getSource('routes') as maplibregl.GeoJSONSource | undefined
    const eventAreasSource = map.getSource('eventAreas') as maplibregl.GeoJSONSource | undefined

    vehiclesSource?.setData(vehicles as never)
    routesSource?.setData(routes as never)
    eventAreasSource?.setData(eventAreas as never)
  }, [selectedItemId, selectedVehicleId, snapshot])

  return <div ref={mapContainerRef} style={{ position: 'absolute', inset: 0 }} />
}

