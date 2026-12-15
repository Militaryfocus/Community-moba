class_name ArenaTicketStub
extends RefCounted

## ЗАГЛУШКА билета входа (этап 0, вопрос решается в issue #1).
## Сейчас: билет — строка 8..64 символов [A-Za-z0-9_-]; одноразовость
## держится в памяти сервера матча.
## Контракт подписанного билета (base64url(payload) + "." + HMAC-SHA256,
## payload = {sub, mid, exp, jti}, выдача через Supabase Edge Function
## game_get_ticket) будет зафиксирован в docs/ticket.md в PR с документами.

const PATTERN: String = "^[A-Za-z0-9_-]{8,64}$"

static func is_well_formed(ticket: String) -> bool:
	if ticket.is_empty():
		return false
	var re := RegEx.new()
	if re.compile(PATTERN) != OK:
		return false
	return re.search(ticket) != null

## Одноразовость: помечает билет использованным; false, если он уже был использован.
static func take(used: Dictionary, ticket: String) -> bool:
	if used.has(ticket):
		return false
	used[ticket] = true
	return true
