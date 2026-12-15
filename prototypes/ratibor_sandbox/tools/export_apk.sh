#!/usr/bin/env sh
# Собирает APK «песочница + сетевой клиент» со ЗАШИФРОВАННЫМИ скриптами.
# Использование: PERF_REVISION=dev14-<sha> sh tools/export_apk.sh <каталог stage> <выходной.apk>
#
# Ключ шифрования (64 hex, AES-256) берётся из файла SCRIPT_KEY_FILE
# (по умолчанию ~/godot/keys/script_encryption.key) и нигде не печатается.
# Godot 4.8 при экспорте из командной строки читает ключ из GODOT_SCRIPT_ENCRYPTION_KEY.
# SCRIPT_AES256_ENCRYPTION_KEY тоже выставляется: этим именем ключ задаётся при сборке
# шаблонов экспорта из исходников.
# Расшифровать файлы может только шаблон, собранный с тем же ключом, поэтому экспорт идёт
# своим шаблоном TPL_DEBUG (по умолчанию ~/godot/templates-enc/android_debug.apk).
# В export_presets.cfg включены encrypt_pck и encrypt_directory, фильтр *.gd,*.gdc,*.gde.
# Без ключа или шаблона экспорт останавливается.
set -eu
STAGE="$1"
APK="$2"
HERE="$(cd "$(dirname "$0")" && pwd)"
GODOT="${GODOT:-$HOME/godot/Godot_v4.8-stable_linux.x86_64}"
KEY_FILE="${SCRIPT_KEY_FILE:-$HOME/godot/keys/script_encryption.key}"
TPL_DEBUG="${TPL_DEBUG:-$HOME/godot/templates-enc/android_debug.apk}"
if [ ! -r "$KEY_FILE" ]; then
	echo "export_apk: ключ шифрования не найден: $KEY_FILE" >&2
	exit 2
fi
if [ ! -r "$TPL_DEBUG" ]; then
	echo "export_apk: шаблон экспорта с ключом не найден: $TPL_DEBUG" >&2
	exit 2
fi
KEY="$(tr -d ' \n\r\t' < "$KEY_FILE")"
if ! printf '%s' "$KEY" | grep -Eq '^[0-9a-fA-F]{64}$'; then
	echo "export_apk: ключ шифрования должен быть 64 hex-символа" >&2
	exit 2
fi
export GODOT_SCRIPT_ENCRYPTION_KEY="$KEY"
export SCRIPT_AES256_ENCRYPTION_KEY="$KEY"
unset KEY
sh "$HERE/stage_dev5.sh" "$STAGE"
# Путь к своему шаблону подставляется только в копии stage, пресет в репозитории не меняется.
python3 - "$STAGE/export_presets.cfg" "$TPL_DEBUG" <<'PY'
import sys
p, tpl = sys.argv[1], sys.argv[2]
s = open(p, encoding="utf-8").read()
assert 'custom_template/debug=""' in s
s = s.replace('custom_template/debug=""', 'custom_template/debug="%s"' % tpl, 1)
open(p, "w", encoding="utf-8").write(s)
PY
nice "$GODOT" --headless --path "$STAGE" --import
nice "$GODOT" --headless --path "$STAGE" --export-debug "Android" "$APK"
unset GODOT_SCRIPT_ENCRYPTION_KEY SCRIPT_AES256_ENCRYPTION_KEY
echo "export_apk: $APK"
