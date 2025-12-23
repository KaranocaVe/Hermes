#!/usr/bin/env bash
# Local dev helper: start/stop dbworker/server/web with pid files and logs.
set -euo pipefail

ROOT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
RUN_DIR="${ROOT_DIR}/.run"
LOG_DIR="${ROOT_DIR}/logs"

PIPE_NAME="${HERMES_PIPE_NAME:-hermesdb}"
DB_PATH="${HERMES_DB_PATH:-${ROOT_DIR}/hermes.db}"
BACKEND_URL="${HERMES_BACKEND_URL:-http://localhost:5289}"
BUILD_CONFIG="${HERMES_BUILD_CONFIG:-Debug}"
DBWORKER_LOG_LEVEL="${HERMES_DBWORKER_LOG_LEVEL:-Information}"

BACKEND_URL="${BACKEND_URL%/}"

die() {
  echo "[dev] error: $*" >&2
  exit 1
}

log() {
  echo "[dev] $*"
}

usage() {
  cat <<'EOF'
Usage:
  ./scripts/dev.sh start [all|dbworker|server|web] [--db <path>] [--pipe <name>] [--backend-url <url>] [--config <Debug|Release>] [--no-build]
  ./scripts/dev.sh stop  [all|dbworker|server|web]
  ./scripts/dev.sh restart [all|dbworker|server|web]
  ./scripts/dev.sh status

Env overrides:
  HERMES_DB_PATH=./hermes.db
  HERMES_PIPE_NAME=hermesdb
  HERMES_BACKEND_URL=http://localhost:5289
  HERMES_BUILD_CONFIG=Debug
  HERMES_DBWORKER_LOG_LEVEL=Information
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

ensure_dirs() {
  mkdir -p "${RUN_DIR}" "${LOG_DIR}"
}

build_project() {
  local project="$1"
  log "dotnet build ${project} -c ${BUILD_CONFIG}"
  dotnet build "${project}" -c "${BUILD_CONFIG}"
}

start_dbworker() {
  ensure_dirs

  local pid_file="${RUN_DIR}/dbworker.pid"
  if pid="$(read_pid "${pid_file}")" && is_running "${pid}"; then
    log "dbworker already running (pid=${pid})"
    return 0
  fi
  rm -f "${pid_file}"

  if [[ "${NO_BUILD}" != "1" ]]; then
    build_project "${ROOT_DIR}/src/Hermes.DbWorker/Hermes.DbWorker.csproj"
  fi

  local dll="${ROOT_DIR}/src/Hermes.DbWorker/bin/${BUILD_CONFIG}/net8.0/Hermes.DbWorker.dll"
  [[ -f "${dll}" ]] || die "not found: ${dll} (build failed?)"

  local db_abs
  db_abs="$(resolve_path "${DB_PATH}")"

  local out="${LOG_DIR}/dbworker-dev.out"
  local logfile="${LOG_DIR}/dbworker-dev.log"

  log "starting dbworker (pipe=${PIPE_NAME}, db=${db_abs})"
  nohup dotnet "${dll}" --db "${db_abs}" --pipe "${PIPE_NAME}" --log-level "${DBWORKER_LOG_LEVEL}" --log-file "${logfile}" >>"${out}" 2>&1 &
  echo "$!" >"${pid_file}"
}

start_server() {
  ensure_dirs

  local pid_file="${RUN_DIR}/server.pid"
  if pid="$(read_pid "${pid_file}")" && is_running "${pid}"; then
    log "server already running (pid=${pid})"
    return 0
  fi
  rm -f "${pid_file}"

  if [[ "${NO_BUILD}" != "1" ]]; then
    build_project "${ROOT_DIR}/src/Hermes.Server/Hermes.Server.csproj"
  fi

  local dll="${ROOT_DIR}/src/Hermes.Server/bin/${BUILD_CONFIG}/net8.0/Hermes.Server.dll"
  [[ -f "${dll}" ]] || die "not found: ${dll} (build failed?)"

  local out="${LOG_DIR}/server-dev.out"

  log "starting server (${BACKEND_URL})"
  (
    cd "${ROOT_DIR}/src/Hermes.Server"
    nohup env ASPNETCORE_ENVIRONMENT=Development ASPNETCORE_URLS="${BACKEND_URL}" HermesDb__PipeName="${PIPE_NAME}" \
      dotnet "${dll}" >>"${out}" 2>&1 &
    echo "$!" >"${pid_file}"
  )

  if wait_for_http_ok "${BACKEND_URL}/health" 60; then
    log "server ready: ${BACKEND_URL}/health"
  else
    log "server not ready after 60s; see ${out}"
    return 1
  fi
}

start_web() {
  ensure_dirs

  local pid_file="${RUN_DIR}/web.pid"
  if pid="$(read_pid "${pid_file}")" && is_running "${pid}"; then
    log "web already running (pid=${pid})"
    return 0
  fi
  rm -f "${pid_file}"

  local out="${LOG_DIR}/vite.out"
  log "starting web (vite)"
  (
    cd "${ROOT_DIR}/web"
    nohup env HERMES_BACKEND_URL="${BACKEND_URL}" npm run dev >>"${out}" 2>&1 &
    echo "$!" >"${pid_file}"
  )
}

stop_one() {
  ensure_dirs

  local name="$1"
  local pid_file="${RUN_DIR}/${name}.pid"
  local needle=""
  case "${name}" in
    dbworker) needle="Hermes\\.DbWorker" ;;
    server) needle="Hermes\\.Server" ;;
    web) needle="vite|npm run dev|npm" ;;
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
    local pid_file="${RUN_DIR}/${name}.pid"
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
