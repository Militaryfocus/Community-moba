# Песочница: Ратибор, Страж Рубежа

Отдельный проект Godot **4.8** (рендер GL Compatibility, альбомная ориентация, физика 30 Гц с интерполяцией).
Не связан с корневым `project.godot`: открывать как отдельный проект из этой папки.

## Что внутри
- Тестовая карта 60×60 м: стены, камни, башня-колонна.
- Ратибор из примитивов: бег 5 м/с, разворот по движению, атака, «Бросок копья», «Щитовой рывок», ульта «Клич Рубежа», пассивка «Стойкость Рубежа».
- Манекен: 5000 HP, полоска HP, цифры урона, слабая атака (40 урона раз в 1,5 с вблизи), возрождение через 3 с.
- Управление: джойстик слева, кнопки справа (мультитач). На ПК: WASD, J — атака, 1/2/3 — умения, R — сброс.

## Код
- `scripts/sim/` — цифры и состояния без узлов сцены (`UnitState`, `RatiborKit`, `DummySim`).
- `scripts/view/` — модели, эффекты, движение героя.
- `scripts/ui/` — HUD, джойстик, кнопки.
- `scripts/main.gd` — ввод и разбор боя.

## Проверки
```
godot --headless --path prototypes/ratibor_sandbox --import
godot --headless --path prototypes/ratibor_sandbox -- --selftest
xvfb-run godot --path prototypes/ratibor_sandbox --rendering-driver opengl3 -- --shot=/tmp/shot.png
```

## APK
`godot --headless --path prototypes/ratibor_sandbox --export-debug "Android" ratibor_sandbox.apk`
Нужны шаблоны экспорта 4.8, Android SDK (build-tools 36.1.0) и JDK 17 в настройках редактора.
Подпись debug-ключом из настроек редактора; паролей в `export_presets.cfg` нет.
