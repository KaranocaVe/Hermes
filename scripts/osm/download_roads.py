#!/usr/bin/env python3
"""
Download OSM road geometries via Overpass and export as GeoJSON.

- Input bbox is WGS84: (south, west, north, east).
- Output is a FeatureCollection of LineString ways with a curated tag set.
- Note: GCJ-02 conversion helpers are kept for reference only; Hermes mainline uses WGS84.
"""

from __future__ import annotations

import argparse
import json
import math
import time
import urllib.error
import urllib.parse
import urllib.request
from pathlib import Path
from typing import Any, Callable


DEFAULT_ENDPOINTS: list[str] = [
    "https://overpass.kumi.systems/api/interpreter",
    "https://lz4.overpass-api.de/api/interpreter",
    "https://overpass-api.de/api/interpreter",
    "https://overpass.openstreetmap.ru/api/interpreter",
]

DRIVABLE_HIGHWAYS: set[str] = {
    "motorway",
    "trunk",
    "primary",
    "secondary",
    "tertiary",
    "unclassified",
    "residential",
    "living_street",
    "service",
    "motorway_link",
    "trunk_link",
    "primary_link",
    "secondary_link",
    "tertiary_link",
}

KEEP_TAGS_DEFAULT: set[str] = {
    "highway",
    "name",
    "oneway",
    "lanes",
    "maxspeed",
    "bridge",
    "tunnel",
    "layer",
}


def out_of_china(lon: float, lat: float) -> bool:
    return not (73.66 < lon < 135.05 and 3.86 < lat < 53.55)


def _transform_lat(x: float, y: float) -> float:
    ret = (
        -100.0 + 2.0 * x + 3.0 * y + 0.2 * y * y + 0.1 * x * y + 0.2 * math.sqrt(abs(x))
    )
    ret += (
        (20.0 * math.sin(6.0 * x * math.pi) + 20.0 * math.sin(2.0 * x * math.pi))
        * 2.0
        / 3.0
    )
    ret += (
        (20.0 * math.sin(y * math.pi) + 40.0 * math.sin(y / 3.0 * math.pi)) * 2.0 / 3.0
    )
    ret += (
        (160.0 * math.sin(y / 12.0 * math.pi) + 320.0 * math.sin(y * math.pi / 30.0))
        * 2.0
        / 3.0
    )
    return ret


def _transform_lon(x: float, y: float) -> float:
    ret = 300.0 + x + 2.0 * y + 0.1 * x * x + 0.1 * x * y + 0.1 * math.sqrt(abs(x))
    ret += (
        (20.0 * math.sin(6.0 * x * math.pi) + 20.0 * math.sin(2.0 * x * math.pi))
        * 2.0
        / 3.0
    )
    ret += (
        (20.0 * math.sin(x * math.pi) + 40.0 * math.sin(x / 3.0 * math.pi)) * 2.0 / 3.0
    )
    ret += (
        (150.0 * math.sin(x / 12.0 * math.pi) + 300.0 * math.sin(x / 30.0 * math.pi))
        * 2.0
        / 3.0
    )
    return ret


def wgs84_to_gcj02(lon: float, lat: float) -> tuple[float, float]:
    if out_of_china(lon, lat):
        return lon, lat
    a = 6378245.0
    ee = 0.00669342162296594323
    d_lat = _transform_lat(lon - 105.0, lat - 35.0)
    d_lon = _transform_lon(lon - 105.0, lat - 35.0)
    rad_lat = lat / 180.0 * math.pi
    magic = math.sin(rad_lat)
    magic = 1 - ee * magic * magic
    sqrt_magic = math.sqrt(magic)
    d_lat = (d_lat * 180.0) / (((a * (1 - ee)) / (magic * sqrt_magic)) * math.pi)
    d_lon = (d_lon * 180.0) / ((a / sqrt_magic * math.cos(rad_lat)) * math.pi)
    return lon + d_lon, lat + d_lat


def gcj02_to_wgs84(lon: float, lat: float) -> tuple[float, float]:
    if out_of_china(lon, lat):
        return lon, lat
    glon, glat = wgs84_to_gcj02(lon, lat)
    return lon * 2 - glon, lat * 2 - glat


def build_overpass_query(
    bbox: tuple[float, float, float, float], drivable_only: bool
) -> str:
    south, west, north, east = bbox
    if drivable_only:
        highway_re = "^(" + "|".join(sorted(DRIVABLE_HIGHWAYS)) + ")$"
        selector = f'way["highway"~"{highway_re}"]'
    else:
        selector = 'way["highway"]'
    return f"""[out:json][timeout:180];
({selector}({south},{west},{north},{east}););
out tags geom;"""


def fetch_overpass_json(
    query: str,
    endpoints: list[str],
    timeout_s: int,
    max_attempts_per_endpoint: int,
) -> dict[str, Any]:
    data = urllib.parse.urlencode({"data": query}).encode("utf-8")
    last_error: Exception | None = None

    for endpoint in endpoints:
        for attempt in range(1, max_attempts_per_endpoint + 1):
            try:
                req = urllib.request.Request(
                    endpoint,
                    data=data,
                    headers={
                        "Accept": "application/json",
                        "Content-Type": "application/x-www-form-urlencoded",
                        "User-Agent": "ReactPlayground/road-network-test (contact: local-script)",
                    },
                )
                with urllib.request.urlopen(req, timeout=timeout_s) as resp:
                    body = resp.read()
                return json.loads(body)
            except urllib.error.HTTPError as e:
                last_error = e
                if e.code in {429, 502, 503, 504}:
                    time.sleep(min(2**attempt, 10))
                    continue
                raise
            except Exception as e:  # noqa: BLE001
                last_error = e
                time.sleep(min(2**attempt, 10))
                continue

    raise RuntimeError(f"All Overpass endpoints failed. Last error: {last_error!r}")


def dedupe_consecutive(coords: list[list[float]]) -> list[list[float]]:
    if not coords:
        return coords
    out = [coords[0]]
    for c in coords[1:]:
        if c[0] != out[-1][0] or c[1] != out[-1][1]:
            out.append(c)
    return out


def osm_ways_to_geojson(
    overpass_json: dict[str, Any],
    keep_tags: set[str] | None,
    coord_transform: Callable[[float, float], tuple[float, float]] | None,
) -> dict[str, Any]:
    elements = overpass_json.get("elements", [])
    features: list[dict[str, Any]] = []

    for el in elements:
        if el.get("type") != "way":
            continue
        geometry = el.get("geometry")
        if not geometry or len(geometry) < 2:
            continue

        coords: list[list[float]] = []
        for p in geometry:
            lon = float(p["lon"])
            lat = float(p["lat"])
            if coord_transform is not None:
                lon, lat = coord_transform(lon, lat)
            coords.append([lon, lat])

        coords = dedupe_consecutive(coords)
        if len(coords) < 2:
            continue

        tags = el.get("tags", {}) or {}
        props: dict[str, Any] = {"osm_id": el.get("id")}
        if keep_tags is None:
            props.update(tags)
        else:
            for k in keep_tags:
                if k in tags:
                    props[k] = tags[k]

        features.append(
            {
                "type": "Feature",
                "geometry": {"type": "LineString", "coordinates": coords},
                "properties": props,
            }
        )

    features.sort(key=lambda f: (f.get("properties", {}).get("osm_id") or 0))
    return {"type": "FeatureCollection", "features": features}


def parse_bbox(value: str) -> tuple[float, float, float, float]:
    parts = [p.strip() for p in value.split(",")]
    if len(parts) != 4:
        raise argparse.ArgumentTypeError('bbox 必须是 "south,west,north,east"')
    south, west, north, east = (float(x) for x in parts)
    if south >= north or west >= east:
        raise argparse.ArgumentTypeError("bbox 范围不合法：south<north 且 west<east")
    return south, west, north, east


def write_json(path: Path, obj: Any, pretty: bool) -> None:
    path.parent.mkdir(parents=True, exist_ok=True)
    if pretty:
        text = json.dumps(obj, ensure_ascii=False, indent=2)
    else:
        text = json.dumps(obj, ensure_ascii=False, separators=(",", ":"))
    path.write_text(text + "\n", encoding="utf-8")


def main() -> int:
    parser = argparse.ArgumentParser(
        description="Download OSM roads via Overpass API and export to GeoJSON (WGS84 / optional GCJ-02)."
    )
    parser.add_argument(
        "--bbox",
        type=parse_bbox,
        default=(30.62, 104.01, 30.71, 104.11),
        help='查询 bbox，格式 "south,west,north,east"；默认与内置剧本（成都-暴雨夜）一致',
    )
    parser.add_argument(
        "--drivable-only",
        action=argparse.BooleanOptionalAction,
        default=True,
        help="只保留可驾车的 highway 类型（默认 true）",
    )
    parser.add_argument(
        "--keep-tags",
        default="default",
        help='保留 tags：default / all / 逗号分隔列表（例如 "highway,name,oneway"）',
    )
    parser.add_argument(
        "--out",
        type=Path,
        default=Path("data/roads/chengdu_roads_wgs84.geojson"),
        help="输出 WGS84 GeoJSON 路径（默认写到 data/roads，已在 .gitignore 里忽略）",
    )
    parser.add_argument(
        "--out-gcj02",
        type=Path,
        default=None,
        help="额外输出 GCJ-02 GeoJSON 路径（可选；默认不输出）",
    )
    parser.add_argument(
        "--endpoints",
        default=",".join(DEFAULT_ENDPOINTS),
        help="Overpass endpoints（逗号分隔），默认内置列表",
    )
    parser.add_argument("--timeout", type=int, default=120, help="单次请求超时（秒）")
    parser.add_argument(
        "--retries", type=int, default=2, help="每个 endpoint 的重试次数"
    )
    parser.add_argument(
        "--pretty", action="store_true", help="输出格式化 JSON（会更大）"
    )

    args = parser.parse_args()

    endpoints = [e.strip() for e in str(args.endpoints).split(",") if e.strip()]
    if not endpoints:
        raise SystemExit("endpoints 不能为空")

    keep_tags: set[str] | None
    keep_tags_raw = str(args.keep_tags).strip()
    if keep_tags_raw == "all":
        keep_tags = None
    elif keep_tags_raw == "default":
        keep_tags = set(KEEP_TAGS_DEFAULT)
    else:
        keep_tags = {t.strip() for t in keep_tags_raw.split(",") if t.strip()}
        keep_tags.add("highway")

    query = build_overpass_query(args.bbox, drivable_only=bool(args.drivable_only))
    overpass_json = fetch_overpass_json(
        query=query,
        endpoints=endpoints,
        timeout_s=int(args.timeout),
        max_attempts_per_endpoint=int(args.retries),
    )

    geo_wgs84 = osm_ways_to_geojson(
        overpass_json, keep_tags=keep_tags, coord_transform=None
    )
    write_json(Path(args.out), geo_wgs84, pretty=bool(args.pretty))

    if args.out_gcj02:
        geo_gcj02 = osm_ways_to_geojson(
            overpass_json, keep_tags=keep_tags, coord_transform=wgs84_to_gcj02
        )
        write_json(Path(args.out_gcj02), geo_gcj02, pretty=bool(args.pretty))

    features_count = len(geo_wgs84.get("features", []))
    print(f"Done. roads={features_count} bbox={args.bbox} out={args.out}")
    if args.out_gcj02:
        print(f"Also wrote GCJ-02 out={args.out_gcj02}")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
