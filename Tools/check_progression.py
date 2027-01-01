"""Reproduce the account balance scenarios. No external dependencies or game services."""
import argparse
import csv
import json
from collections import Counter
from itertools import accumulate
from pathlib import Path

CONTENT = Path(__file__).resolve().parents[1] / "Content"


def read(name):
    return json.loads((CONTENT / name).read_text(encoding="utf-8-sig"))


def build_table(config):
    rows = config["levels"]
    table = []
    thresholds = accumulate(row["xpFromPrevious"] for row in rows)
    for level, (row, threshold) in enumerate(zip(rows, thresholds), 1):
        assert row["level"] == level
        step = row["xpFromPrevious"]
        assert isinstance(step, int) and (step == 0 if level == 1 else step > 0)
        assert ("essence" in row) != ("chest" in row)
        assert row.get("essence", 0) >= 0
        chest = row.get("chest")
        loot = config["chests"][chest] if "chest" in row else {}
        table.append(dict(level=level, xpFromPrevious=row["xpFromPrevious"],
                          totalXP=threshold, directEssence=row.get("essence", 0),
                          chest=chest or "", chestEssence=loot.get("essence", 0),
                          cardCopies=loot.get("copies", 0)))
    assert table and not table[0]["directEssence"] and not table[0]["chest"]
    return table


def win_xp(rules, stage, cleared, repeats):
    key = stage["id"]
    first = rules["firstWinXPOverrides"].get(key, rules["firstWinXP"][stage["diff"]])
    if key not in cleared:
        assert not stage["prev"] or stage["prev"] in cleared, key
        cleared.add(key)
        return first
    if (repeats[key] >= rules["dailyRepeatLimitPerStage"]
            or sum(repeats.values()) >= rules["dailyRepeatLimit"]):
        return 0
    repeats[key] += 1
    return rules["repeatXPOverrides"].get(key, first * rules["repeatPercent"] // 100)


def scenario(config, stages, table, replay_mix, quests, wins, daily_new=None):
    """Assume the listed quests were completed. Plays in catalog order, then repeats."""
    rules = config["campaign"]
    daily = sum(config["dailyQuestXP"][q] for q in quests)
    assert len(quests) == len(set(quests)) and len(replay_mix) == wins
    assert stages and wins > 0 and (daily_new is None or 0 < daily_new <= wins)
    assert "winThree" not in quests or wins >= 3
    assert not (set(rules["firstWinXPOverrides"]) | set(rules["repeatXPOverrides"])) - {
        s["id"] for s in stages}
    cleared, days = set(), {1: 0}
    xp = index = 0
    for day in range(1, 10001):
        repeats = Counter()
        take = min(wins, daily_new or wins, len(stages) - index)
        for stage in stages[index:index+take]:
            xp += win_xp(rules, stage, cleared, repeats)
        index += take
        # Pick distinct cleared stages in the specified difficulty order.
        used = set()
        for difficulty in replay_mix[:wins-take]:
            candidates = [s for s in stages[:index] if s["id"] not in used]
            if not candidates:
                # Extra wins on the same stage do not circumvent the stage quota.
                candidates = stages[:index]
            stage = next((s for s in candidates if s["diff"] == difficulty), candidates[0])
            used.add(stage["id"])
            xp += win_xp(rules, stage, cleared, repeats)
        xp = min(xp + daily, table[-1]["totalXP"])
        while len(days) < len(table) and xp >= table[len(days)]["totalXP"]:
            days[len(days)+1] = day
        if len(days) == len(table):
            return days
    raise ValueError("The chosen settings do not reach the cap in 10,000 days.")


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--csv", type=Path, help="write the full per-level table to this path")
    args = parser.parse_args()
    config = read("Account-Progression.json")
    stages = read("Campaign-Fields.json")["fields"]
    table = build_table(config)
    easy, medium, hard = "آسان", "متوسط", "سخت"
    mixed = [easy, medium, hard]
    usual = ["winThree", "playTwenty", "defeatTen", "simple"]
    full = usual + ["challenge"]
    profiles = {
        "light": ([easy, medium], ["playTwenty", "simple"], 2),
        "easy": ([easy]*3, usual, 3),
        "reference": (mixed, usual, 3),
        "slow_story": (mixed, usual, 3, 1),
        "hard": ([hard]*3, usual, 3),
        "all_quests": (mixed, full, 3),
        "five_hard": ([hard]*5, full, 5),
    }
    results = {name: scenario(config, stages, table, *params)
               for name, params in profiles.items()}
    levels = sorted({*range(10, len(table)+1, 10), len(table)})
    print("level", *levels)
    print("XP", *(table[n-1]["totalXP"] for n in levels))
    for name, days in results.items():
        print(name, *(days[n] for n in levels))
    for key in ("directEssence", "chestEssence", "cardCopies"):
        print(key, sum(r[key] for r in table))
    if args.csv:
        with args.csv.open("w", encoding="utf-8-sig", newline="") as stream:
            writer = csv.DictWriter(stream, fieldnames=[*table[0], *profiles])
            writer.writeheader()
            for row in table:
                writer.writerow(dict(row, **{k: v[row["level"]] for k, v in results.items()}))


if __name__ == "__main__":
    main()
