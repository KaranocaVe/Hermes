#!/usr/bin/env bash
# CI/local verification helper: dotnet tests + web unit/build + playwright e2e.
set -euo pipefail

ROOT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"

echo "[verify] workdir=${ROOT_DIR}"

echo "[verify] dotnet test"
dotnet restore "${ROOT_DIR}/Hermes.sln"
dotnet test "${ROOT_DIR}/Hermes.sln" -c Release --no-restore

echo "[verify] web deps (npm ci)"
npm -C "${ROOT_DIR}/web" ci

echo "[verify] web unit tests (vitest)"
npm -C "${ROOT_DIR}/web" run test:run

echo "[verify] web build"
npm -C "${ROOT_DIR}/web" run build

echo "[verify] playwright browsers (chromium)"
npm -C "${ROOT_DIR}/web" run e2e:install

echo "[verify] web e2e:full"
npm -C "${ROOT_DIR}/web" run e2e:full

echo "[verify] OK"
