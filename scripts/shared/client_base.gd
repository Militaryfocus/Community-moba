class_name ArenaClientBase
extends RefCounted

## Базовый класс обработчиков серверных пакетов (п.7 ревью issue #1; в
## scripts/shared/ перенесён по блокеру 3 ревью PR #8: сетевой слой не должен
## зависеть от scripts/client). ArenaNet доставляет on_welcome/on_snapshot/on_result
## объекту, присвоенному в net.client_logic; тип поля — ArenaClientBase, так что
## контракт обработчиков проверяется компилятором, а не «утиной типизацией».
## Наследники: smoke-клиенты (tests/run_smoke_*.gd) и настоящий клиент
## (scripts/client/game_client.gd).

var welcomed: bool = false
var snapshots: int = 0

var _rtt_sum: float = 0.0
var _rtt_n: int = 0
var _sent_at_ms: Dictionary[int, int] = {}  # seq -> мс отправки, для RTT по ack

# ---------- контракт обработчиков (переопределяется наследниками) ----------

func on_welcome(_payload: PackedByteArray) -> void:
	pass

func on_snapshot(_payload: PackedByteArray) -> void:
	pass

func on_result(_payload: PackedByteArray) -> void:
	pass

# ---------- учёт RTT (общий для всех наследников) ----------

## Отметить отправку ввода с номером seq (вызывает наследник перед rpc).
func note_sent(seq: int) -> void:
	_sent_at_ms[seq] = Time.get_ticks_msec()
	# П.6 ревью: не даём словарю расти бесконечно, если сервер перестал слать ack:
	# записи старше 10 с чистим, размер держим в пределах 128.
	if _sent_at_ms.size() > 128:
		var cutoff: int = Time.get_ticks_msec() - 10000
		for s: int in _sent_at_ms.keys():
			if int(_sent_at_ms[s]) < cutoff:
				_sent_at_ms.erase(s)

## Сверить номер подтверждённого ввода из снимка и накопить RTT.
func note_ack(ack_seq: int) -> void:
	if _sent_at_ms.is_empty():
		return
	var now: int = Time.get_ticks_msec()
	for s: int in _sent_at_ms.keys():
		if s <= ack_seq:
			_rtt_sum += float(now - int(_sent_at_ms[s]))
			_rtt_n += 1
			_sent_at_ms.erase(s)

func avg_rtt_ms() -> float:
	return _rtt_sum / maxf(1.0, float(_rtt_n))
