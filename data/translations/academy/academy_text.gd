extends RefCounted

# Kept independent of the match translation catalog; no global locale mutation.
const STRINGS := {
	"title": ["Учебный плац", "Training grounds", "Arena latihan", "Palaruan ng pagsasanay", "训练场"],
	"move": ["1/3 · Веди Искру джойстиком в золотое кольцо.", "1/3 · Move Iskra into the gold ring with the joystick.", "1/3 · Gunakan joystick untuk membawa Iskra ke lingkaran emas.", "1/3 · Gamitin ang joystick para dalhin si Iskra sa gintong bilog.", "1/3 · 用摇杆让伊斯克拉走进金色圆圈。"],
	"attack": ["2/3 · Подойди к манекену и зажми кнопку атаки.", "2/3 · Approach the dummy and hold the attack button.", "2/3 · Dekati boneka lalu tahan tombol serang.", "2/3 · Lumapit sa manikin at pindutin nang matagal ang atake.", "2/3 · 靠近假人并按住普攻键。"],
	"auto": ["2/3 · Автоатака включена: подойди к манекену, чтобы Искра ударила.", "2/3 · Auto-attack is on: approach the dummy so Iskra can hit it.", "2/3 · Serangan otomatis aktif: dekati boneka agar Iskra menyerang.", "2/3 · Naka-on ang auto-attack: lapitan ang manikin para tamaan ito ni Iskra.", "2/3 · 自动攻击已开启：靠近假人，让伊斯克拉自动攻击。"],
	"bolt": ["3/3 · Потяни кнопку первого умения и попади Шаром молнии в движущийся манекен.", "3/3 · Drag the first skill button and hit the moving dummy with Lightning Ball.", "3/3 · Seret tombol kemampuan pertama dan kenai boneka bergerak dengan Bola Petir.", "3/3 · Hilahin ang unang skill at patamaan ng Bola ng Kidlat ang gumagalaw na manikin.", "3/3 · 拖动一技能按钮，用闪电球击中移动假人。"],
	"repeat": ["Повторить", "Retry", "Ulangi", "Ulitin", "重试"],
	"skip": ["Пропустить", "Skip", "Lewati", "Laktawan", "跳过"],
	"exit": ["Выйти", "Exit", "Keluar", "Lumabas", "退出"],
	"again": ["Ещё раз", "Play again", "Latih lagi", "Mag-ensayo muli", "再练一次"],
	"menu": ["В меню", "Main menu", "Ke menu", "Sa menu", "返回菜单"],
	"loading": ["Подключение к тренировке…", "Connecting to practice…", "Menghubungkan ke latihan…", "Kumokonekta sa pagsasanay…", "正在连接训练…"],
	"lost": ["Нет связи с тренировкой. Вернись в меню, чтобы начать заново.", "Practice connection lost. Return to the menu to start over.", "Koneksi latihan terputus. Kembali ke menu untuk memulai lagi.", "Naputol ang koneksyon. Bumalik sa menu para magsimula muli.", "训练连接已断开。返回菜单重新开始。"],
	"summary": ["Итоги плаца", "Training results", "Hasil latihan", "Resulta ng pagsasanay", "训练结果"],
	"move_result": ["Движение", "Movement", "Gerakan", "Paggalaw", "移动"],
	"attack_result": ["Обычная атака", "Basic attack", "Serangan dasar", "Karaniwang atake", "普通攻击"],
	"bolt_result": ["Шар молнии", "Lightning Ball", "Bola Petir", "Bola ng Kidlat", "闪电球"],
	"done": ["выполнено", "complete", "selesai", "nakumpleto", "完成"],
	"skipped": ["пропущено", "skipped", "dilewati", "nilaktawan", "已跳过"],
}

static func get_text(key: String) -> String:
	var locale := TranslationServer.get_locale()
	var language := locale.get_slice("_", 0)
	var index := ["ru", "en", "id", "tl", "zh"].find(language)
	return STRINGS[key][1 if index < 0 else index]
