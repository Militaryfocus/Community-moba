class_name ArenaConstants

## Общие константы прототипа: сеть, тик, сущности, команды.
## Числа баланса живут в data/balance/*.json, тексты — в data/translations/texts.csv.

const PROTO_VERSION: String = "arena-0.2.0"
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
## Любая боевая цель: герой, Ядро или крип.
const KIND_MASK_ANY: int = KIND_HERO | KIND_CORE | KIND_CREEP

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

const SKILL_NONE: int = 0
const SKILL_COUNT: int = 3
