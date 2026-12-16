class_name ArenaConstants

## Общие константы прототипа: сеть, тик, сущности, команды.
## Числа баланса живут в data/balance/*.json, тексты — в data/translations/texts.csv.

## 0.3.0: в записи сущности байт цели последнего выстрела (башни, Ядра, герои).
## 0.4.0: байт level у Стража — биты 0–1 награда команд, биты 2–3 фаза (сон/готов/замах/удар);
## кусты и видимость по командам (снимок без скрытых героев).
## 0.5.0: сущность KIND_CAMP (боковые лагеря): для неё stun = остаток награды,
## target = владелец награды, level = фаза у живого / секунды до возрождения у мёртвого; раскладка в docs/SIDE_CAMP_GAMEPLAY.md.
## 0.6.0: эффекты умений героя в снимке и состав 5 на 5 в WELCOME (решение №19).
## 0.7.0: флаги атаки/прицела во вводе, КД умений своего героя в снимке, хвосты TLV
## (тег u8 + длина u16) после снимка и итога: табло, события боя, ассисты.
const PROTO_VERSION: String = "arena-0.7.0"
## Сколько сервер держит последнюю «атаку зажата» без новых пакетов (решение: 200 мс):
## переживает потерю пары пакетов, но свёрнутый клиент не бьёт секунду без игрока.
const ATTACK_HOLD_SEC: float = 0.2
const DEFAULT_PORT: int = 7777
const MAX_CLIENTS: int = 1
const CHANNEL_COUNT: int = 2

const TICK_RATE: int = 30
const TICK_DT: float = 1.0 / 30.0
const SNAPSHOT_EVERY_TICKS: int = 2

const TEAM_PLAYER: int = 0
const TEAM_BOT: int = 1
const TEAM_NONE: int = -1

const KIND_HERO: int = 1
const KIND_CORE: int = 2
## Виды сущностей — битовые флаги для масок _nearest_of: значения не пересекаются
## (крип = 4, а не 3, иначе он проходил бы фильтр «только герои»; ревью PR #16).
const KIND_CREEP: int = 4
## Башня (MAP.md: две пары с каждой стороны, пара — ворота).
const KIND_TOWER: int = 8
## Страж — нейтральный босс в центре (MAP.md). Не входит в KIND_MASK_ANY:
## крипы, башни и Ядра его не трогают.
const KIND_STRAZH: int = 16
## Боковой нейтрал: не цель крипов и сооружений.
const KIND_CAMP: int = 32
const KIND_RIVER_SPIRIT: int = 64
## Любая боевая цель команды: герой, Ядро, крип или башня.
const KIND_MASK_ANY: int = KIND_HERO | KIND_CORE | KIND_CREEP | KIND_TOWER

const ENTITY_PLAYER_HERO: int = 1
const ENTITY_BOT_HERO: int = 2
const ENTITY_CORE_TEAM0: int = 3
const ENTITY_CORE_TEAM1: int = 4

## Крипы: id выдаются из пула CREEP_ID_FIRST..CREEP_ID_LAST (u8 в снимке);
## погибший крип возвращает id в пул (см. ArenaSim).
const CREEP_ID_FIRST: int = 10
const CREEP_ID_LAST: int = 99

## Радиусы препятствий карты по умолчанию (map.json может задать свой radius).
## Их же берёт клиент при отрисовке, чтобы круги совпадали с симуляцией.
const OBSTACLE_RADIUS_TOWER: float = 1.5
const OBSTACLE_RADIUS_STRAZH: float = 2.5
const OBSTACLE_RADIUS_STONE: float = 1.0
## Башни: id = TOWER_ID_FIRST + индекс в map.json "towers" (до 8 башен).
const TOWER_ID_FIRST: int = 100
const TOWER_ID_LAST: int = 107
## Страж: одна сущность команды TEAM_NONE.
const STRAZH_ID: int = 110
const RIVER_SPIRIT_ID: int = 111
## Guardian snapshot: level bits 0–1 are faction rewards, bits 2–3 are stance.
const STRAZH_PHASE_SHIFT: int = 2
const STRAZH_PHASE_MASK: int = 3
const STRAZH_SLEEP: int = 0
const STRAZH_READY: int = 1
const STRAZH_WINDUP: int = 2
const STRAZH_IMPACT: int = 3

## 5 на 5 (решение №19): игрок 1 и бот 2 как раньше, ещё 4 союзника 130–133 и 4 врага 134–137.
## Диапазон не пересекается с крипами (10–99), башнями (100–107), Стражем (110) и лагерями (120–123).
const TEAM_SIZE_5V5: int = 5
const ALLY_HERO_IDS: Array[int] = [130, 131, 132, 133]
const FOE_HERO_IDS: Array[int] = [134, 135, 136, 137]

const CAMP_ID_FIRST: int = 120
const CAMP_ID_LAST: int = 123

const SKILL_NONE: int = 0
const SKILL_COUNT: int = 3
