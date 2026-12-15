#!/usr/bin/env sh
# Собирает APK «песочница + сетевой клиент» со ЗАШИФРОВАННЫМИ скриптами.
# Использование: PERF_REVISION=dev14-<sha> sh tools/export_apk.sh <каталог stage> <выходной.apk>
# Ключ шифрования (64 hex, AES-256) берётся из файла SCRIPT_KEY_FILE
# (по умолчанию ~/godot/keys/script_encryption.key) и передаётся Godot только через
# переменную окружения SCRIPT_AES256_ENCRYPTION_KEY. В репозиторий и логи ключ не попадает.
# В export_presets.cfg включены encrypt_pck и encrypt_directory; без ключа экспорт прерывается.
set -eu
STAGE="$1"
APK="$2"
HERE="$(cd "$(dirname "$0")" && pwd)"
GODOT="${GODOT:-$HOME/godot/Godot_v4.8-stable_linux.x86_64}"
KEY_FILE="${SCRIPT_KEY_FILE:-$HOME/godot/keys/script_encryption.key}"
if [ ! -r "$KEY_FILE" ]; then
	echo "export_apk: ключ шифрования не найден: $KEY_FILE" >&2
	exit 2
fi
SCRIPT_AES256_ENCRYPTION_KEY="$(tr -d ' \n\r\t' < "$KEY_FILE")"
export SCRIPT_AES256_ENCRYPTION_KEY
if ! printf '%s' "$SCRIPT_AES256_ENCRYPTION_KEY" | grep -Eq '^[0-9a-fA-F]{64}$'; then
	echo "export_apk: ключ шифрования должен быть 64 hex-символа" >&2
	exit 2
fi
sh "$HERE/stage_dev5.sh" "$STAGE"
nice "$GODOT" --headless --path "$STAGE" --import
nice "$GODOT" --headless --path "$STAGE" --export-debug "Android" "$APK"
unset SCRIPT_AES256_ENCRYPTION_KEY
echo "export_apk: $APK"
