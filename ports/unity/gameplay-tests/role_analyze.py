"""BAL-05. Validate paired seats, retain raw differences and index review episodes."""
from __future__ import annotations

import argparse
import csv
import json
import math
from collections import defaultdict
from pathlib import Path
from statistics import mean, median

MISSING = "нет данных"
LABELS = {
    "zone_seconds": "Время в зоне, с",
    "zone": "Доля живого времени в зоне, %",
    "income": "Получено золота за живую минуту",
    "objectives": "Присутствие при захватах команды, %",
    "pressure": "Урон строениям",
    "prevented": "Поглощено щитами и предотвращено защитой",
    "control": "Продление контроля, с",
    "exits": "Успешные выходы из боя",
    "exit_rate": "Доля успешных выходов, %",
    "saves": "Смертельные удары, остановленные союзным щитом",
    "timely": "Своевременные щиты",
    "timely_rate": "Своевременные к союзным щитам, %",
    "heal": "Фактическое лечение союзников",
    "neutral": "Урон нейтральным целям",
}
EVENT = {"zone_seconds": "zone", "exit_rate": "exits", "timely_rate": "timely"}


def rate(amount, count):
    return amount * 100.0 / count if count else None


def metrics(row):
    audit = row["audit"]
    return {
        "zone_seconds": row["zone"] / 30,
        "zone": rate(row["zone"], row["live"]),
        "income": row["income"] * 1800 / row["live"] if row["live"] else None,
        "objectives": rate(row["captures"], row["chances"]),
        "pressure": audit["BuildingDamage"],
        "prevented": audit["GuardPrevented"] + audit["ShieldAbsorbed"],
        "control": audit["ControlExtensionTicks"] / 30,
        "exits": row["escaped"],
        "exit_rate": rate(row["escaped"], row["retreats"]),
        "saves": audit["LifeSavingShields"],
        "timely": audit["TimelyShields"],
        "timely_rate": rate(audit["TimelyShields"], audit["AllyWards"]),
        "heal": audit["HealAlly"],
        "neutral": audit["NeutralDamage"],
    }


def require(condition, detail):
    if not condition:
        raise ValueError(detail)


def validate(rows):
    indexed = {}
    catalogue = {}
    for row in rows:
        key = (row["pair"], row["sample"], row["side"], row["variant"])
        name, sample, side, variant = key
        require(key not in indexed, f"Дубликат {key}")
        require(side in (0, 1) and variant in (0, 1) and 0 <= sample < 60, key)
        require(row["complete"] is True and 0 < row["tick"] <= 54000, f"Матч не завершён {key}")
        require(row["series"] == sample // 30 + 1 and row["seed"] == 61000 + sample, key)
        require(row["row"] == sample % 12 + 1, key)
        require(name.split("/")[variant] == row["hero"], f"Герой {key}")
        slot = row["slot"]
        roster = row["roster"]
        require(len(roster) == 10 and slot // 5 == side and roster[slot] == row["hero"], key)
        require(roster[(slot + 5) % 10] == row["opponent"], f"Соперник {key}")
        require(len(set(roster[:5])) == len(set(roster[5:])) == 5, f"Дубль героя {key}")
        require(0 <= row["zone"] <= row["live"] <= row["tick"], f"Время {key}")
        require(0 <= row["escaped"] <= row["retreats"] and 0 <= row["captures"] <= row["chances"], key)
        require(all(v is None or math.isfinite(v) and v >= 0 for v in metrics(row).values()), key)
        info = (row["role"], row["classes"], row["laneRadius"], row["pitRadius"], slot % 5)
        require(catalogue.setdefault(name, info) == info, f"Несовместимые настройки {key}")
        indexed[key] = row
    require(indexed, "Пустой журнал")
    for (name, sample, side, variant), row in indexed.items():
        opposite = indexed.get((name, sample, 1 - side, variant))
        other = indexed.get((name, sample, side, 1 - variant))
        require(opposite and other, f"Неполная четвёрка {name} #{sample}")
        roster = row["roster"]
        require(roster[5:] + roster[:5] == opposite["roster"], f"Не зеркальные стороны {name} #{sample}")
        changes = [n for n, (a, b) in enumerate(zip(roster, other["roster"])) if a != b]
        require(changes == [row["slot"]] and row["id"] == other["id"], f"Лишняя замена {name} #{sample}")
    return indexed


def percentile(values, p):
    if not values:
        return None
    values = sorted(values)
    rank = (len(values) - 1) * p
    low = math.floor(rank)
    return values[low] + (values[math.ceil(rank)] - values[low]) * (rank - low)


def fmt(value):
    return MISSING if value is None else f"{value:.4f}".rstrip("0").rstrip(".")


def episode(row, metric):
    event = row["peaks"].get(EVENT.get(metric, metric))
    # A missing event cannot be called a successful observation.
    if event is None:
        return {"hero": row["hero"], "event": None, "command": None}
    tick = event["tick"]
    require(0 < tick <= row["tick"], "Тик эпизода за границами матча")
    file = f'{row["pair"].replace("/", "-")}-{row["sample"]}-{row["side"]}-{row["variant"]}-{tick}.jsonl'
    command = (f'dotnet run -c Release -- roles-review {row["pair"]} {row["sample"]} '
               f'{row["side"]} {row["variant"]} {tick} {file}')
    return {"hero": row["hero"], "event": event, "command": command}


def analyze(rows, folder):
    indexed = validate(rows)
    folder.mkdir(parents=True, exist_ok=False)
    groups = defaultdict(list)
    for (name, sample, side, variant), left in sorted(indexed.items()):
        if variant:
            continue
        right = indexed[(name, sample, side, 1)]
        groups[(name, left["series"])].append((left, right, metrics(left), metrics(right)))
    report = [
        "# Сравнение на одной позиции",
        "",
        f"Прочитано завершённых матчей {len(indexed)}. Единица сравнения — одинаковые стартовое число, сторона и девять остальных мест.",
        "Разность равна показателю второго героя минус показатель первого. Значения в процентах сравниваются в процентных пунктах.",
        "Время, золото и зона учитываются для тиков с живым героем в начале тика. Стартовое золото исключено.",
        "Фонтан исключён из зоны. Для линии считается расстояние до маршрута, для роумера до живого союзника вне фонтана, для лесника до лагеря или активной эпической цели.",
        "Участие — присутствие живого героя в радиусе цели при её захвате командой. Этот показатель не доказывает нанесение последнего удара.",
        "Выход — окончание боевого таймера живым после решения отступать. Смерть прерывает попытку. Незавершённые попытки учитываются в знаменателе.",
        "Защита суммирует поглощение авторских щитов и предотвращённый входящий урон. Контроль учитывает продление, без повторного зачёта перекрытия.",
        "Сохранённые жизни отражают счётчик LifeSavingShields. Своевременность измеряется механикой TimelyShields Тихона. Для героев без наложений доля не определена.",
        "Для нулевого знаменателя выводится «нет данных». В парные распределения входят только наблюдения с двумя определёнными значениями.",
        "Серии 1 и 2 имеют разные начальные числа. Для вывода нужны по 60 сравнений в каждой серии и ручная проверка эпизодов. Автоматический вывод о балансе не делается.",
        "",
    ]
    with (folder / "paired.csv").open("x", encoding="utf-8", newline="") as pairs, \
         (folder / "distribution.csv").open("x", encoding="utf-8", newline="") as dist, \
         (folder / "deciles.csv").open("x", encoding="utf-8", newline="") as buckets, \
         (folder / "episodes.jsonl").open("x", encoding="utf-8") as examples:
        raw = csv.writer(pairs)
        summary = csv.writer(dist)
        ranks = csv.writer(buckets)
        raw.writerow(["pair", "series", "seed", "side", "opponent", "metric", "A", "B", "B-A", "decile"])
        summary.writerow(["pair", "series", "role", "metric", "valid", "median_A", "median_B", "mean_delta", "p10_delta", "p50_delta", "p90_delta"])
        ranks.writerow(["pair", "series", "metric", "decile", "n", "min_delta", "max_delta", "sample", "side"])
        for (pair, series), comparisons in sorted(groups.items()):
            first = comparisons[0][0]
            job = first["role"]
            kind = "разные классы на одной позиции" if len(set(first["classes"])) == 2 else "один класс"
            mirrors = sum(a["opponent"] in pair.split("/") for a, *_ in comparisons)
            report += [
                f"## {pair} · {job} · серия {series}",
                "",
                f"{kind.capitalize()} ({' / '.join(first['classes'])}). Принято {len(comparisons)} из 60 сравнений. Сравнений с зеркальным героем в одном из вариантов {mirrors}.",
                f"Радиус обычной задачи {first['laneRadius']} м. Радиус эпической цели {first['pitRadius']} м.",
                "",
                "| Показатель | Пар | Медиана A | Медиана B | Δ p10 | Δ p50 | Δ p90 |",
                "|---|---:|---:|---:|---:|---:|---:|",
            ]
            for name, title in LABELS.items():
                data = []
                for a, b, x, y in comparisons:
                    if x[name] is None or y[name] is None:
                        raw.writerow([pair, series, a["seed"], a["side"], a["opponent"], name, fmt(x[name]), fmt(y[name]), MISSING, MISSING])
                        continue
                    data.append((y[name] - x[name], a, b, x[name], y[name]))
                data.sort(key=lambda t: (t[0], t[1]["seed"], t[1]["side"]))
                deltas = [t[0] for t in data]
                med_a = median(t[3] for t in data) if data else None
                med_b = median(t[4] for t in data) if data else None
                dec = [percentile(deltas, p) for p in (0.1, 0.5, 0.9)]
                stats = [med_a, med_b, mean(deltas) if data else None, *dec]
                summary.writerow([pair, series, job, name, len(data), *(fmt(v) for v in stats)])
                cells = [title, str(len(data)), fmt(med_a), fmt(med_b), *(fmt(v) for v in dec)]
                report.append("| " + " | ".join(cells) + " |")
                bins = defaultdict(list)
                for rank, (delta, a, b, x, y) in enumerate(data):
                    bucket = rank * 10 // len(data) + 1 if len(data) >= 10 else None
                    raw.writerow([pair, series, a["seed"], a["side"], a["opponent"], name, x, y, delta, bucket or MISSING])
                    if bucket:
                        bins[bucket].append((delta, a, b, x, y))
                for bucket, group in sorted(bins.items()):
                    # Choose the nearest-to-centre record with an actual event, if one exists.
                    event = EVENT.get(name, name)
                    i = min(range(len(group)), key=lambda j: (
                        event not in group[j][1]["peaks"] and event not in group[j][2]["peaks"],
                        abs(2*j - len(group) + 1)))
                    delta, a, b, x, y = group[i]
                    ranks.writerow([pair, series, name, bucket, len(group), group[0][0], group[-1][0], a["sample"], a["side"]])
                    review = dict(pair=pair, series=series, metric=name, decile=bucket, seed=a["seed"], side=a["side"],
                                  a=x, b=y, delta=delta, left=episode(a, name), right=episode(b, name))
                    examples.write(json.dumps(review, ensure_ascii=False, allow_nan=False) + "\n")
            report.append("")
    report += [
        "## Проверка эпизодов",
        "",
        "В paired.csv сохранены исходные значения и разности. В distribution.csv приведены медианы и квантили. В deciles.csv записаны границы групп. Для выборки меньше десяти пар дециль не назначается.",
        "Децили строятся отдельно по каждой метрике из рангов разности с разрешением равенства по начальному числу и стороне. В episodes.jsonl для каждого дециля сохранена центральная пара с событием, если оно было.",
        "Команды в episodes.jsonl воспроизводят до трёх секунд до и после отмеченного тика с состоянием всех героев. Пустое событие означает отсутствие наблюдаемого действия. Ручная проверка остаётся отдельной задачей.",
    ]
    (folder / "role-report.md").write_text("\n".join(report) + "\n", encoding="utf-8")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("raw", type=Path)
    parser.add_argument("new_directory", type=Path)
    args = parser.parse_args()
    with args.raw.open(encoding="utf-8-sig") as src:
        analyze((json.loads(line) for line in src if line.strip()), args.new_directory)
