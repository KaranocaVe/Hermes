#!/bin/sh
# Starts Hermes.DbWorker + Hermes.Server in one container and forwards env configuration.
set -eu

DB_PATH="${HERMES_DB_PATH:-/data/hermes.db}"
PIPE_NAME="${HERMES_PIPE_NAME:-hermesdb}"
PIPE_SERVER="${HERMES_PIPE_SERVER:-.}"
CONNECT_TIMEOUT_MS="${HERMES_DB_CONNECT_TIMEOUT_MS:-5000}"

mkdir -p "$(dirname "$DB_PATH")" /app/logs

export HermesDb__PipeName="$PIPE_NAME"
export HermesDb__ServerName="$PIPE_SERVER"
export HermesDb__ConnectTimeoutMs="$CONNECT_TIMEOUT_MS"

export ASPNETCORE_URLS="${ASPNETCORE_URLS:-http://0.0.0.0:5289}"
export ASPNETCORE_ENVIRONMENT="${ASPNETCORE_ENVIRONMENT:-Development}"

dotnet /app/Hermes.DbWorker/Hermes.DbWorker.dll --db "$DB_PATH" --pipe "$PIPE_NAME" --log-file /app/logs/hermes-dbworker.log &
DBWORKER_PID="$!"

sleep 0.2

dotnet /app/Hermes.Server/Hermes.Server.dll &
SERVER_PID="$!"

shutdown() {
  if [ "${SERVER_PID:-}" ]; then
    kill -TERM "$SERVER_PID" 2>/dev/null || true
  fi
  if [ "${DBWORKER_PID:-}" ]; then
    kill -TERM "$DBWORKER_PID" 2>/dev/null || true
  fi
}

trap shutdown INT TERM EXIT

wait "$SERVER_PID"
SERVER_EXIT="$?"

shutdown
wait "$DBWORKER_PID" 2>/dev/null || true

exit "$SERVER_EXIT"
