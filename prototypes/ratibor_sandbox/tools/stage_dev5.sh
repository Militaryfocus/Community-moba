#!/usr/bin/env sh
# Собирает каталог для APK «песочница + сетевой клиент»: копия песочницы, в неё
# кладутся сцены и скрипты корневого проекта (клиент, общая симуляция, данные)
# и тексты клиента. Песочница показывает кнопку «Сетевой бой», если рядом есть
# res://scenes/boot.tscn. Использование: sh tools/stage_dev5.sh <каталог>
set -eu
OUT="$1"
HERE="$(cd "$(dirname "$0")/.." && pwd)"
ROOT="$(cd "$HERE/../.." && pwd)"
rm -rf "$OUT"
mkdir -p "$OUT"
cp -r "$HERE"/. "$OUT"/
rm -rf "$OUT/.godot" "$OUT/tests"
mkdir -p "$OUT/scripts" "$OUT/data"
cp -r "$ROOT/scenes" "$OUT/scenes"
cp -r "$ROOT/scripts/client" "$ROOT/scripts/shared" "$ROOT/scripts/server" "$OUT/scripts/"
cp -r "$ROOT/data/balance" "$ROOT/data/translations" "$OUT/data/"
# Портреты героев для меню выбора (hero_select.gd: res://assets/portraits/...).
# Без них карточки героев в APK пустые (dev11 копировали вручную).
if [ -d "$ROOT/assets/portraits" ]; then
	mkdir -p "$OUT/assets"
	cp -r "$ROOT/assets/portraits" "$OUT/assets/portraits"
fi
# 3D-герои клиента, включая метаданные импорта и сведения о лицензии.
if [ -d "$ROOT/assets/hero_models" ]; then
	mkdir -p "$OUT/assets"
	cp -r "$ROOT/assets/hero_models" "$OUT/assets/"
fi
# data/heroes есть только с данными Ратибора (PR #3); без них клиент работает.
if [ -d "$ROOT/data/heroes" ]; then cp -r "$ROOT/data/heroes" "$OUT/data/"; fi
# Тексты клиента добавляются к текстам песочницы.
python3 - "$OUT/project.godot" <<'PY'
import sys
p = sys.argv[1]
s = open(p, encoding="utf-8").read()
langs = ["ru", "en", "id", "tl", "zh_CN"]
extra = ", ".join('"res://data/translations/texts.%s.translation"' % l for l in langs)
needle = 'locale/translations=PackedStringArray('
assert needle in s
s = s.replace(needle, needle + extra + ", ", 1)
open(p, "w", encoding="utf-8").write(s)
PY
# Кнопка «Замер FPS» в debug-сборке: PERF_REVISION=dev12-<sha> sh tools/stage_dev5.sh <каталог>
# добавляет в project.godot секцию [arena] perf/enabled=true и метку ревизии для отчёта.
if [ -n "${PERF_REVISION:-}" ]; then
	printf '\n[arena]\n\nperf/enabled=true\nperf/revision="%s"\n' "$PERF_REVISION" >> "$OUT/project.godot"
fi
echo "stage: $OUT"
