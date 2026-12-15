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
const KIND_CREEP: int = 3

const ENTITY_PLAYER_HERO: int = 1
const ENTITY_BOT_HERO: int = 2
const ENTITY_CORE_TEAM0: int = 3
const ENTITY_CORE_TEAM1: int = 4

## Крипы: id выдаются из пула CREEP_ID_FIRST..CREEP_ID_LAST (u8 в снимке);
## погибший крип возвращает id в пул (см. ArenaSim).
const CREEP_ID_FIRST: int = 10
const CREEP_ID_LAST: int = 99

const SKILL_NONE: int = 0
const SKILL_COUNT: int = 3
