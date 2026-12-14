#!/usr/bin/env sh
# Сетевой smoke этапа 0: поднимает headless-сервер матча, подключает
# smoke-клиент с одноразовым билетом, ждёт итог матча (RESULT).
# Успех — сервер и клиент оба вернули код 0.
#
# Запуск:
#   GODOT=/путь/к/godot sh tools/net_smoke.sh
# Переменные: PORT (7891), SPEED (20 — ускорение симуляции), TICKET.
set -u

GODOT_BIN="${GODOT:-godot}"
PORT="${PORT:-7891}"
SPEED="${SPEED:-60}"
TICKET="${TICKET:-SMOKETICKET01}"
cd "$(dirname "$0")/.."

echo "[net_smoke] импорт проекта (godot --headless --import)..."
"$GODOT_BIN" --headless --path . --import > /tmp/arena_import.log 2>&1

echo "[net_smoke] сервер на порту $PORT, ускорение x$SPEED..."
"$GODOT_BIN" --headless --path . --script res://tools/run_server.gd -- --server --port="$PORT" --sim-speed="$SPEED" --seed=42 --timeout-sec=90 > /tmp/arena_server.log 2>&1 &
SRV=$!
sleep 2

echo "[net_smoke] smoke-клиент, билет $TICKET..."
"$GODOT_BIN" --headless --path . --script res://tests/run_smoke_client.gd -- --host=127.0.0.1 --port="$PORT" --ticket="$TICKET" > /tmp/arena_client.log 2>&1
CLI=$?

wait "$SRV"
SRV=$?

echo "--- сервер (хвост лога) ---"
tail -n 10 /tmp/arena_server.log
echo "--- клиент (хвост лога) ---"
tail -n 10 /tmp/arena_client.log
if [ "$CLI" -eq 0 ] && [ "$SRV" -eq 0 ]; then
        echo "[net_smoke] PASS"
        exit 0
fi
echo "[net_smoke] FAIL (клиент $CLI, сервер $SRV)"
exit 1
