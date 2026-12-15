#!/usr/bin/env sh
# Сетевой smoke этапа 0. Три фазы:
#   1) smoke-клиент с одноразовым билетом до итога матча (RESULT);
#   2) клиент с вводом движения и кастом — проверка смещения героя в снимках
#      и того, что каст не рвёт протокол (п.8 ревью issue #1);
#   3) клиентское предсказание: сходимость локальной позиции с авторитетной.
# Успех — все фазы вернули код 0.
#
# Запуск:
#   GODOT=/путь/к/godot sh tools/net_smoke.sh
# Переменные: PORT (7891), SPEED (60 — ускорение симуляции), TICKET.
set -u

GODOT_BIN="${GODOT:-godot}"
PORT="${PORT:-7891}"
SPEED="${SPEED:-60}"
TICKET="${TICKET:-SMOKETICKET01}"
cd "$(dirname "$0")/.."

# Логи в mktemp-каталог: параллельные прогоны не затирают друг друга (ревью п.3).
LOG_DIR="$(mktemp -d /tmp/arena_smoke.XXXXXX)"
SRV_PID=0

cleanup() {
        if [ "$SRV_PID" -ne 0 ] && kill -0 "$SRV_PID" 2>/dev/null; then
                kill "$SRV_PID" 2>/dev/null
        fi
        rm -rf "$LOG_DIR"
}
# Ревью PR #8 (блокер 4): EXIT чистит за собой, а INT/TERM дополнительно
# завершают скрипт — в sh ловушка сигнала сама процесс не останавливает.
trap cleanup EXIT
trap 'cleanup; exit 130' INT TERM

echo "[net_smoke] импорт проекта (godot --headless --import), логи: $LOG_DIR"
"$GODOT_BIN" --headless --path . --import > "$LOG_DIR/import.log" 2>&1

# run_phase <номер> <клиентский скрипт> [доп. аргументы клиента...]
# Без local: он не входит в POSIX sh (ревью PR #8), переменные глобальные,
# run_phase вызывается строго последовательно.
run_phase() {
        PHASE="$1"; shift
        CLIENT="$1"; shift
        echo "[net_smoke] фаза $PHASE: сервер :$PORT x$SPEED, клиент $CLIENT ..."
        "$GODOT_BIN" --headless --path . --script res://tools/run_server.gd -- \
                --server --port="$PORT" --sim-speed="$SPEED" --seed=42 --timeout-sec=150 \
                > "$LOG_DIR/server$PHASE.log" 2>&1 &
        SRV_PID=$!
        # Ждём строку «сервер поднят» до 10 с вместо sleep 2 (ревью п.2: гонка на CI).
        waited=0
        ready=0
        while [ "$waited" -lt 100 ]; do
                if grep -q "сервер поднят" "$LOG_DIR/server$PHASE.log" 2>/dev/null; then
                        ready=1
                        break
                fi
                if ! kill -0 "$SRV_PID" 2>/dev/null; then
                        echo "[net_smoke] фаза $PHASE FAIL: сервер упал при старте"
                        tail -n 10 "$LOG_DIR/server$PHASE.log"
                        return 1
                fi
                sleep 0.1
                waited=$((waited + 1))
        done
        if [ "$ready" -eq 0 ]; then
                # Ревью PR #8 (блокер 4): «сервер поднят» не появился за 10 с, хотя
                # процесс жив, — клиент не стартуем: фиксируем FAIL и убираем сервер,
                # иначе ловим ту же гонку, что и с упавшим сервером.
                echo "[net_smoke] фаза $PHASE FAIL: сервер не поднялся за 10 с"
                kill "$SRV_PID" 2>/dev/null
                wait "$SRV_PID" 2>/dev/null
                SRV_PID=0
                tail -n 10 "$LOG_DIR/server$PHASE.log"
                return 1
        fi
        "$GODOT_BIN" --headless --path . --script "$CLIENT" -- \
                --host=127.0.0.1 --port="$PORT" --ticket="$TICKET" "$@" \
                > "$LOG_DIR/client$PHASE.log" 2>&1
        CLI=$?
        SRV=0
        if [ "$CLI" -ne 0 ]; then
                # Клиент упал — убиваем сервер, не ждём его таймаут (ревью п.2).
                kill "$SRV_PID" 2>/dev/null
                wait "$SRV_PID" 2>/dev/null
        else
                wait "$SRV_PID"
                SRV=$?
        fi
        SRV_PID=0
        echo "--- фаза $PHASE, сервер (хвост лога) ---"
        tail -n 8 "$LOG_DIR/server$PHASE.log"
        echo "--- фаза $PHASE, клиент (хвост лога) ---"
        tail -n 8 "$LOG_DIR/client$PHASE.log"
        if [ "$CLI" -eq 0 ] && [ "$SRV" -eq 0 ]; then
                return 0
        fi
        echo "[net_smoke] фаза $PHASE FAIL (клиент $CLI, сервер $SRV)"
        return 1
}

run_phase 1 res://tests/run_smoke_client.gd || exit 1
run_phase 2 res://tests/run_smoke_input.gd || exit 1
run_phase 3 res://tests/run_client_pred.gd || exit 1

# Фаза 4 (ревью «Пятого удара» п.7): сюжетный матч в общем раннере.
# Фикстура теста сама поднимает ENet на порту от ОС, внешний сервер не нужен.
echo "[net_smoke] фаза 4: сюжетный матч run_match_story (свой ENet)..."
MS_START="$(date +%s)"
"$GODOT_BIN" --headless --path . --script res://tests/run_match_story.gd \
	> "$LOG_DIR/match_story.log" 2>&1
MS=$?
MS_END="$(date +%s)"
echo "[net_smoke] фаза 4: run_match_story за $((MS_END - MS_START)) с (код $MS)"
tail -n 5 "$LOG_DIR/match_story.log"
if [ "$MS" -ne 0 ]; then
	echo "[net_smoke] FAIL: фаза 4, сюжетный матч"
	exit 1
fi

# Фаза 0 (после сетевых — чтобы не мешать таймингам): сцены инстанцируются и
# проходят _ready без ошибок.
"$GODOT_BIN" --headless --path . --script res://tests/run_scenes_check.gd \
        > "$LOG_DIR/scenes.log" 2>&1
if [ $? -ne 0 ]; then
        echo "[net_smoke] FAIL: проверка сцен"
        tail -n 10 "$LOG_DIR/scenes.log"
        exit 1
fi
echo "[net_smoke] сцены OK"

echo "[net_smoke] PASS (все фазы)"
exit 0
