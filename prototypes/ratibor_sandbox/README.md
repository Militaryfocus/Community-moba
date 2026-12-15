# Песочница: Ратибор, Страж Рубежа

Отдельный проект Godot **4.8** (рендер GL Compatibility, альбомная ориентация, физика 30 Гц с интерполяцией).
Не связан с корневым `project.godot`: открывать как отдельный проект из этой папки.
Боковые лагеря стали боевыми целями: [правила и награды](MAP_SIDE_CAMPS_README.md).


## Что внутри
- Активная карта — **Рубеж: лес и бой со Стражем**. Готовая сцена `maps/rubezh_v2.tscn`, инструкции в [MAP_JUNGLE_README.md](MAP_JUNGLE_README.md). Игровая зона 34 × 64 м и координаты объектов из [docs/MAP.md](../../docs/MAP.md) не изменились.
- В `assets/rubezh_v2/` отдельные оригинальные GLB. Непрозрачная карта загружается из одного запечённого меша. Простые коллизии только у башен, Ядер, Стража, камней и границ. Лес, нейтралы и скалы — декор. Щиты над парой и Ядром остаются визуальным превью, а не серверной логикой.
- В сцене мир Z = −y из MAP.md: своя база внизу экрана. Общая симуляция и протокол не меняются.
- Мини-карта справа вверху, кнопка «Предметы»: превью 9 предметов без магазина.
- Ратибор из примитивов: бег 5 м/с, разворот по движению, атака, «Бросок копья», «Щитовой рывок», ульта «Клич Рубежа», пассивка «Стойкость Рубежа».
- Манекен: 5000 HP, полоска HP, цифры урона, слабая атака (40 урона раз в 1,5 с вблизи), возрождение через 3 с.
- Управление: джойстик слева, кнопки справа (мультитач). На ПК: WASD, J — атака, 1/2/3 — умения, R — сброс, I — предметы.

## Пролог «Перед звоном»

Нажмите «Пролог: Перед звоном» вверху экрана. Дойдите до золотой метки, попадите
по манекену обычной атакой и затем броском копья, после чего вернитесь к
метке у Острога. Манекен не наносит урон во время пролога; промах не
засчитывается и не завершает тренировку. Пролог можно пропустить или
повторить, а обычная песочница доступна без обучения. Это локальная глава:
серверные механики и запуск сетевого матча не имитируются.

## Код
- `scripts/sim/` — цифры и состояния без узлов сцены (`UnitState`, `RatiborKit`, `DummySim`).
- `scripts/view/` — модели, эффекты, движение героя.
- `scripts/ui/` — HUD, джойстик, кнопки.
- `scripts/main.gd` — ввод и разбор боя.

## Проверки
```
godot --headless --path prototypes/ratibor_sandbox --import
godot --headless --path prototypes/ratibor_sandbox -- --selftest
godot --headless --fixed-fps 30 --path prototypes/ratibor_sandbox --script res://tests/run_prologue.gd
godot --headless --path prototypes/ratibor_sandbox -s tests/check_rubezh_v2.gd   # 85 проверок карты и материалов
godot --headless --path prototypes/ratibor_sandbox -s tests/check_map_life.gd     # анимации и реакция на героя
godot --headless --path prototypes/ratibor_sandbox -s tools/check_sym.gd          # зеркальность раскладки и список коллайдеров
godot --headless --path prototypes/ratibor_sandbox -s tools/bake_map.gd -- --check
xvfb-run godot --path prototypes/ratibor_sandbox --rendering-driver opengl3 -- --shot=/tmp/shot.png
# для скриншота можно добавить --at=x,y (координаты MAP.md), --items или --overview
```

## APK с сетевым клиентом (dev5)
Корневой проект (экран подключения, «Первый бой: Пятый удар», клиент PR #9) — отдельный проект Godot. Чтобы он попал в тот же APK, `sh tools/stage_dev5.sh /tmp/dev5-stage` собирает копию песочницы со сценами, клиентом и общей симуляцией корня, затем экспорт из этого каталога. В такой сборке вверху слева есть кнопка «Сетевой бой»: она открывает экран подключения. В обычной песочнице кнопки нет. В пресете включён `permissions/internet` (нужен для ENet). Скрипт кладёт и портреты героев (assets/portraits) для меню выбора. С `PERF_REVISION=dev12-<sha>` в debug-сборке включается кнопка «Замер FPS». Сборка APK: `PERF_REVISION=dev12-<sha> sh tools/stage_dev5.sh /tmp/stage && godot --headless --path /tmp/stage --import && godot --headless --path /tmp/stage --export-debug "Android" arena.apk`.

## APK
`godot --headless --path prototypes/ratibor_sandbox --export-debug "Android" ratibor_sandbox.apk`
Нужны шаблоны экспорта 4.8, Android SDK (build-tools 36.1.0) и JDK 17 в настройках редактора.
Подпись debug-ключом из настроек редактора; паролей в `export_presets.cfg` нет.

## Сборка карты после правок

```sh
cd prototypes/ratibor_sandbox
python3 tools/make_rubezh_v2.py
godot --headless --path . --import
godot --headless --path . -s tools/bake_map.gd
godot --headless --path . -s tools/bake_map.gd -- --check
godot --headless --path . -s tests/check_rubezh_v2.gd
```

В чистом исходном патче при первом импорте отдельной сцены её меш ещё не
сгенерирован: запеките меш и повторите импорт. В готовом ZIP он уже на месте.
Прежний пакет оставлен рядом как архив; в игре не используется.

## Шифрование скриптов и лицензия

В пресете Android включены `encrypt_pck` и `encrypt_directory`, а `encryption_include_filters="*.gd,*.gdc,*.gde"`: скрипты (`.gd`/`.gdc`) в APK шифруются AES-256, а имена файлов в каталоге заменяются хешами. Остальные ресурсы (сцены, текстуры, JSON) не шифруются.

Android теперь собирается **только** через `PERF_REVISION=dev14-<sha> sh tools/export_apk.sh /tmp/stage arena.apk`. Скрипт читает ключ из `~/godot/keys/script_encryption.key` (или `SCRIPT_KEY_FILE`) и передаёт его Godot через `GODOT_SCRIPT_ENCRYPTION_KEY`. Экспорт идёт своим Android-шаблоном `~/godot/templates-enc/android_debug.apk` (или `TPL_DEBUG`), собранным из исходников Godot 4.8 с тем же ключом (`SCRIPT_AES256_ENCRYPTION_KEY` при `scons platform=android target=template_debug arch=arm64`). Путь к шаблону подставляется в `custom_template/debug` только в копии stage. Без ключа или шаблона скрипт останавливается: официальный шаблон не расшифрует APK, и игра не запустится. Ручной экспорт из редактора или старой командой даст нерабочий APK.

Ключ в репозиторий не кладётся. Сам репозиторий публичный, поэтому шифрование защищает только собранный APK. Лицензия проекта — проприетарная, см. [LICENSE](../../LICENSE).
