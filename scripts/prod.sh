#!/usr/bin/env bash
# Production helper: publish and run dbworker/server/web with pid files and logs.
set -euo pipefail

ROOT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
RUN_DIR="${ROOT_DIR}/.run"
LOG_DIR="${ROOT_DIR}/logs"
ARTIFACT_DIR="${ROOT_DIR}/artifacts/prod"

PIPE_NAME="${HERMES_PIPE_NAME:-hermesdb}"
DB_PATH="${HERMES_DB_PATH:-${ROOT_DIR}/hermes.db}"
BACKEND_URL="${HERMES_BACKEND_URL:-http://localhost:5289}"
BUILD_CONFIG="${HERMES_BUILD_CONFIG:-Release}"
DBWORKER_LOG_LEVEL="${HERMES_DBWORKER_LOG_LEVEL:-Information}"
WEB_HOST="${HERMES_WEB_HOST:-0.0.0.0}"
WEB_PORT="${HERMES_WEB_PORT:-8080}"

BACKEND_URL="${BACKEND_URL%/}"

die() {
  echo "[prod] error: $*" >&2
  exit 1
}

log() {
  echo "[prod] $*"
}

usage() {
  cat <<'EOF'
Usage:
  ./scripts/prod.sh start   [all|dbworker|server|web] [--db <path>] [--pipe <name>] [--backend-url <url>] [--web-host <host>] [--web-port <port>] [--config <Release|Debug>] [--no-build]
  ./scripts/prod.sh stop    [all|dbworker|server|web]
  ./scripts/prod.sh restart [all|dbworker|server|web]
  ./scripts/prod.sh status

Notes:
  - Runs backend with ASPNETCORE_ENVIRONMENT=Production.
  - Uses dotnet publish (default config: Release).
  - Web runs: npm run build + vite preview (default: http://localhost:8080).

Env overrides:
  HERMES_DB_PATH=./hermes.db
  HERMES_PIPE_NAME=hermesdb
  HERMES_BACKEND_URL=http://localhost:5289
  HERMES_BUILD_CONFIG=Release
  HERMES_DBWORKER_LOG_LEVEL=Information
  HERMES_WEB_HOST=0.0.0.0
  HERMES_WEB_PORT=8080
EOF
}

resolve_path() {
  local path="$1"
  if [[ "${path}" == "~/"* ]]; then
    path="${HOME}/${path#~/}"
  fi
  if [[ "${path}" != /* ]]; then
    path="${ROOT_DIR}/${path}"
  fi
  echo "${path}"
}

read_pid() {
  local pid_file="$1"
  if [[ ! -f "${pid_file}" ]]; then
    return 1
  fi

  local pid
  pid="$(tr -d '[:space:]' <"${pid_file}" || true)"
  if [[ -z "${pid}" ]]; then
    return 1
  fi
  if [[ ! "${pid}" =~ ^[0-9]+$ ]]; then
    return 1
  fi

  echo "${pid}"
}

is_running() {
  local pid="$1"
  kill -0 "${pid}" >/dev/null 2>&1
}

pid_command() {
  local pid="$1"
  ps -o command= -p "${pid}" 2>/dev/null || true
}

pid_looks_like() {
  local pid="$1"
  local needle="$2"
  pid_command "${pid}" | grep -Eq "${needle}" 2>/dev/null
}

wait_exit() {
  local pid="$1"
  local timeout_s="$2"
  local deadline=$((SECONDS + timeout_s))
  while is_running "${pid}"; do
    if ((SECONDS >= deadline)); then
      return 1
    fi
    sleep 0.2
  done
  return 0
}

kill_gracefully() {
  local pid="$1"
  local name="$2"

  if ! is_running "${pid}"; then
    return 0
  fi

  log "stopping ${name} (pid=${pid})"
  kill -INT "${pid}" >/dev/null 2>&1 || true
  if wait_exit "${pid}" 10; then
    return 0
  fi

  kill -TERM "${pid}" >/dev/null 2>&1 || true
  if wait_exit "${pid}" 10; then
    return 0
  fi

  log "${name} still running, SIGKILL"
  kill -KILL "${pid}" >/dev/null 2>&1 || true
  wait_exit "${pid}" 3 || true
}

wait_for_http_ok() {
  local url="$1"
  local timeout_s="$2"
  local deadline=$((SECONDS + timeout_s))
  while ((SECONDS < deadline)); do
    if curl -fsS "${url}" >/dev/null 2>&1; then
      return 0
    fi
    sleep 0.25
  done
  return 1
}

check_url() {
  local url="$1"
  url="${url/http:\/\/0.0.0.0/http:\/\/127.0.0.1}"
  url="${url/http:\/\/\\[::\\]/http:\/\/127.0.0.1}"
  url="${url/https:\/\/0.0.0.0/https:\/\/127.0.0.1}"
  url="${url/https:\/\/\\[::\\]/https:\/\/127.0.0.1}"
  echo "${url}"
}

ensure_dirs() {
  mkdir -p "${RUN_DIR}" "${LOG_DIR}" "${ARTIFACT_DIR}"
}

publish_project() {
  local project="$1"
  local out_dir="$2"
  log "dotnet publish ${project} -c ${BUILD_CONFIG} -o ${out_dir}"
  dotnet publish "${project}" -c "${BUILD_CONFIG}" -o "${out_dir}"
}

ensure_web_deps() {
  if [[ -d "${ROOT_DIR}/web/node_modules" ]]; then
    return 0
  fi

  log "web deps missing, running npm -C web ci"
  npm -C "${ROOT_DIR}/web" ci
}

start_dbworker() {
  ensure_dirs

  local pid_file="${RUN_DIR}/dbworker-prod.pid"
  if pid="$(read_pid "${pid_file}")" && is_running "${pid}"; then
    log "dbworker already running (pid=${pid})"
    return 0
  fi
  rm -f "${pid_file}"

  local out_dir="${ARTIFACT_DIR}/Hermes.DbWorker"
  if [[ "${NO_BUILD}" != "1" ]]; then
    publish_project "${ROOT_DIR}/src/Hermes.DbWorker/Hermes.DbWorker.csproj" "${out_dir}"
  fi

  local dll="${out_dir}/Hermes.DbWorker.dll"
  [[ -f "${dll}" ]] || die "not found: ${dll} (publish failed?)"

  local db_abs
  db_abs="$(resolve_path "${DB_PATH}")"

  local out="${LOG_DIR}/dbworker-prod.out"
  local logfile="${LOG_DIR}/dbworker-prod.log"

  log "starting dbworker (pipe=${PIPE_NAME}, db=${db_abs})"
  nohup dotnet "${dll}" --db "${db_abs}" --pipe "${PIPE_NAME}" --log-level "${DBWORKER_LOG_LEVEL}" --log-file "${logfile}" >>"${out}" 2>&1 &
  echo "$!" >"${pid_file}"
}

start_server() {
  ensure_dirs

  local pid_file="${RUN_DIR}/server-prod.pid"
  if pid="$(read_pid "${pid_file}")" && is_running "${pid}"; then
    log "server already running (pid=${pid})"
    return 0
  fi
  rm -f "${pid_file}"

  local out_dir="${ARTIFACT_DIR}/Hermes.Server"
  if [[ "${NO_BUILD}" != "1" ]]; then
    publish_project "${ROOT_DIR}/src/Hermes.Server/Hermes.Server.csproj" "${out_dir}"
  fi

  local dll="${out_dir}/Hermes.Server.dll"
  [[ -f "${dll}" ]] || die "not found: ${dll} (publish failed?)"

  local out="${LOG_DIR}/server-prod.out"

  log "starting server (${BACKEND_URL})"
  nohup env ASPNETCORE_ENVIRONMENT=Production DOTNET_ENVIRONMENT=Production ASPNETCORE_URLS="${BACKEND_URL}" \
    HermesDb__PipeName="${PIPE_NAME}" \
    dotnet "${dll}" --contentRoot "${out_dir}" >>"${out}" 2>&1 &
  echo "$!" >"${pid_file}"

  local health_url
  health_url="$(check_url "${BACKEND_URL}")/health"
  if wait_for_http_ok "${health_url}" 60; then
    log "server ready: ${health_url}"
  else
    log "server not ready after 60s; see ${out}"
    return 1
  fi
}

start_web() {
  ensure_dirs

  local pid_file="${RUN_DIR}/web-prod.pid"
  if pid="$(read_pid "${pid_file}")" && is_running "${pid}"; then
    log "web already running (pid=${pid})"
    return 0
  fi
  rm -f "${pid_file}"

  ensure_web_deps

  if [[ "${NO_BUILD}" != "1" ]]; then
    log "building web (vite build)"
    npm -C "${ROOT_DIR}/web" run build
  fi

  local out="${LOG_DIR}/vite-preview.out"
  log "starting web (vite preview) on :${WEB_PORT}"
  (
    cd "${ROOT_DIR}/web"
    nohup env HERMES_BACKEND_URL="${BACKEND_URL}" npm run preview -- --host "${WEB_HOST}" --port "${WEB_PORT}" >>"${out}" 2>&1 &
    echo "$!" >"${pid_file}"
  )

  local web_check
  web_check="$(check_url "http://${WEB_HOST}:${WEB_PORT}")"
  if wait_for_http_ok "${web_check}/" 30; then
    log "web ready: http://localhost:${WEB_PORT}"
  else
    log "web not ready after 30s; see ${out}"
    return 1
  fi
}

stop_one() {
  ensure_dirs

  local name="$1"
  local pid_file="${RUN_DIR}/${name}-prod.pid"
  local needle=""
  case "${name}" in
    dbworker) needle="Hermes\\.DbWorker" ;;
    server) needle="Hermes\\.Server" ;;
    web) needle="vite.*preview|npm run preview|npm" ;;
    *) die "unknown service: ${name}" ;;
  esac

  local pid=""
  if ! pid="$(read_pid "${pid_file}")"; then
    log "${name} not running (no pid file)"
    return 0
  fi

  if ! is_running "${pid}"; then
    log "${name} not running (stale pid=${pid})"
    rm -f "${pid_file}"
    return 0
  fi

  if ! pid_looks_like "${pid}" "${needle}"; then
    log "${name} pid=${pid} does not look like expected process; refusing to kill"
    log "cmd: $(pid_command "${pid}")"
    return 2
  fi

  kill_gracefully "${pid}" "${name}"
  rm -f "${pid_file}"
}

status() {
  ensure_dirs

  local name
  for name in dbworker server web; do
    local pid_file="${RUN_DIR}/${name}-prod.pid"
    local pid=""
    if pid="$(read_pid "${pid_file}")" && is_running "${pid}"; then
      log "${name}: running (pid=${pid})"
    else
      log "${name}: stopped"
    fi
  done
}

COMMAND="${1:-}"
shift || true

NO_BUILD="0"
SERVICES=()

case "${COMMAND}" in
  ""|-h|--help|help)
    usage
    exit 0
    ;;
  start|restart)
    while [[ $# -gt 0 ]]; do
      case "$1" in
        all|dbworker|server|web) SERVICES+=("$1"); shift ;;
        --db) DB_PATH="${2:-}"; shift 2 ;;
        --pipe) PIPE_NAME="${2:-}"; shift 2 ;;
        --backend-url) BACKEND_URL="${2:-}"; BACKEND_URL="${BACKEND_URL%/}"; shift 2 ;;
        --web-host) WEB_HOST="${2:-}"; shift 2 ;;
        --web-port) WEB_PORT="${2:-}"; shift 2 ;;
        --config) BUILD_CONFIG="${2:-}"; shift 2 ;;
        --no-build) NO_BUILD="1"; shift ;;
        --log-level) DBWORKER_LOG_LEVEL="${2:-}"; shift 2 ;;
        -h|--help) usage; exit 0 ;;
        *) die "unknown arg: $1" ;;
      esac
    done
    ;;
  stop)
    while [[ $# -gt 0 ]]; do
      case "$1" in
        all|dbworker|server|web) SERVICES+=("$1"); shift ;;
        -h|--help) usage; exit 0 ;;
        *) die "unknown arg: $1" ;;
      esac
    done
    ;;
  status)
    status
    exit 0
    ;;
  *)
    usage
    die "unknown command: ${COMMAND}"
    ;;
esac

if [[ "${#SERVICES[@]}" -eq 0 ]]; then
  SERVICES=(all)
fi

expand_services() {
  local s
  for s in "${SERVICES[@]}"; do
    if [[ "${s}" == "all" ]]; then
      echo dbworker
      echo server
      echo web
    else
      echo "${s}"
    fi
  done
}

uniq_services() {
  awk '!seen[$0]++'
}

SERVICE_LIST="$(expand_services | uniq_services)"

case "${COMMAND}" in
  start)
    if printf '%s\n' "${SERVICE_LIST}" | grep -Eq '^dbworker$'; then start_dbworker; fi
    if printf '%s\n' "${SERVICE_LIST}" | grep -Eq '^server$'; then start_server; fi
    if printf '%s\n' "${SERVICE_LIST}" | grep -Eq '^web$'; then start_web; fi
    status
    ;;
  stop)
    if printf '%s\n' "${SERVICE_LIST}" | grep -Eq '^web$'; then stop_one web || true; fi
    if printf '%s\n' "${SERVICE_LIST}" | grep -Eq '^server$'; then stop_one server || true; fi
    if printf '%s\n' "${SERVICE_LIST}" | grep -Eq '^dbworker$'; then stop_one dbworker || true; fi
    status
    ;;
  restart)
    if printf '%s\n' "${SERVICE_LIST}" | grep -Eq '^web$'; then stop_one web || true; fi
    if printf '%s\n' "${SERVICE_LIST}" | grep -Eq '^server$'; then stop_one server || true; fi
    if printf '%s\n' "${SERVICE_LIST}" | grep -Eq '^dbworker$'; then stop_one dbworker || true; fi

    if printf '%s\n' "${SERVICE_LIST}" | grep -Eq '^dbworker$'; then start_dbworker; fi
    if printf '%s\n' "${SERVICE_LIST}" | grep -Eq '^server$'; then start_server; fi
    if printf '%s\n' "${SERVICE_LIST}" | grep -Eq '^web$'; then start_web; fi
    status
    ;;
esac
