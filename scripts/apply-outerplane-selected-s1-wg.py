#!/usr/bin/env python3
"""Apply selected, non-burst S1 WG values already frozen in D1.

This intentionally does not map assist/counter/follow-up requests. Regex is
used only to tokenize valid DSL; edits are inserted at the matched closing
parenthesis. Re-running is idempotent. The CSV lists included and held rows.
"""
import argparse
import csv
from dataclasses import dataclass, field
from pathlib import Path
import re

TOKEN = re.compile(r';[^\n]*|"(?:[^"\\]|\\.)*"|[()]|[^\s();"]+')


@dataclass
class Form:
    start: int
    end: int = 0
    parts: list = field(default_factory=list)


def read_forms(s):
    root = Form(0)
    stack = [root]
    for match in TOKEN.finditer(s):
        token = match[0]
        if token.startswith(";"):
            continue
        if token == "(":
            node = Form(match.start())
            stack[-1].parts.append(node)
            stack.append(node)
        elif token == ")":
            stack.pop().end = match.start()
        else:
            stack[-1].parts.append(token)
    assert len(stack) == 1, "Unbalanced DSL"
    return root


def key(x):
    return x.parts[0] if isinstance(x, Form) and x.parts and isinstance(x.parts[0], str) else ""


def forms(node, name):
    return [p for p in node.parts if key(p) == name]


def descendants(node):
    if isinstance(node, Form):
        yield node
        for p in node.parts:
            yield from descendants(p)


def regular_wg(node):
    if not isinstance(node, Form) or key(node) == "burst":
        return False
    if key(node) == "when" and isinstance(node.parts[1], Form):
        if node.parts[1].parts == [">", "burst_level", "0"]:
            return False
    return key(node) == "wg_damage" or any(map(regular_wg, node.parts))


def apply(source, hero, values):
    parsed = read_forms(source)
    unit, = forms(parsed, "unit")
    selected = [s for s in forms(unit, "skill") if any(f.parts[1:] == ["1"] for f in forms(s, "slot"))]
    if len(selected) != 1:
        return source, "", "held:no single slot-1 skill"
    s = selected[0]
    name = s.parts[1]
    if any(f.parts[1:] == ["false"] for f in forms(s, "selectable")):
        return source, name, "held:slot is not directly selectable"
    if any(f.parts[1:] == ["non_attack"] for f in forms(s, "skill_class")):
        return source, name, "held:non-attack class"
    if any(f.parts[1] == "d5-selected-wg" for f in forms(s, "effect")):
        return source, name, "selected s1"
    overlays = [u for u in forms(unit, "unlock") if len(u.parts) >= 4 and u.parts[2] == name]
    if regular_wg(s) or any(map(regular_wg, overlays)):
        return source, name, "held:existing potential non-burst WG/override"
    contacts = {"integer_damage", "scaled_damage", "damage", "attack_contact", "attack_damage"}
    if not any(key(f) in contacts for effect in forms(s, "effect") for f in descendants(effect)):
        return source, name, "held:no direct attack or modeled contact"
    edits = {}
    levels = {int(f.parts[1]): f for f in forms(s, "level")}
    def effect(amount):
        return f"(effect d5-selected-wg (when (and (action_kind selected) (= burst_level 0))\n     (targets (contacts action) (wg_damage {amount}))))"
    edits[s.end] = "\n   " + effect(values[0])
    for level, value in enumerate(values[1:], start=2):
        if level not in levels:
            # Do not invent a way to extend the skill's existing enhancement.
            if value != values[level-2]:
                return source, name, f"held:no existing enhancement block for L{level}"
        elif value != values[level-2]:
            edits[levels[level].end] = "\n     " + effect(value)
    for pos, text in sorted(edits.items(), reverse=True):
        source = source[:pos] + text + source[pos:]
    return source, name, "selected s1"


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("units", type=Path)
    parser.add_argument("d1_csv", type=Path)
    parser.add_argument("output", type=Path)
    parser.add_argument("--apply", action="store_true")
    args = parser.parse_args()
    # These are reviewed in character-specific tests/docs due to D5 ownership,
    # nonstandard variants, or explicitly preserved gear/automatic behavior.
    specialized = {"sterope": "shatter", "mystic-sage-ame": "repent"}
    records = []
    with args.d1_csv.open(encoding="utf-8") as f:
        for row in csv.DictReader(f):
            hero = row["unit"]
            raw = row["s1_wgReduce"].split(";", 1)[0]
            path = args.units / (hero + ".battle")
            current = path.read_text(encoding="utf-8")
            datasets = [x.partition(":") for x in raw.split("|")]
            numbers = [level.split(",") for _, _, level in datasets]
            if hero in specialized:
                skill = specialized[hero]
                node, = forms(read_forms(current), "unit")
                skill_node, = [form for form in forms(node, "skill") if form.parts[1] == skill]
                disposition = "selected s1:character-specific" if regular_wg(skill_node) else "held:character-specific review"
                amended = current
            elif hero == "shu":
                amended, skill, disposition = current, "", "held:base and equipment WG settlement unconfirmed"
            elif any(len(values) != 5 or not all(x.isdecimal() for x in values) for values in numbers):
                amended, skill, disposition = current, "", "held:unaligned/missing raw levels"
            elif any(values != numbers[0] for values in numbers):
                amended, skill, disposition = current, "", "held:raw alternate variants disagree"
            elif not any(int(v) > 0 for v in numbers[0]):
                amended, skill, disposition = current, "", "held:no positive raw value"
            else:
                amended, skill, disposition = apply(current, hero, [int(v) for v in numbers[0]])
            if args.apply and current != amended:
                path.write_text(amended, encoding="utf-8")
            records.append((hero, row["hero_id"], skill, raw, disposition,
                            "Existing C3 selected/B0, original D1 WG, no automatic fallback"))
    assert len(records) == 132
    with args.output.open("w", encoding="utf-8", newline="") as f:
        out = csv.writer(f, lineterminator="\n")
        out.writerow(("unit", "hero_id", "dsl_skill", "raw_s1_wg", "disposition", "execution"))
        out.writerows(records)


if __name__ == "__main__":
    main()
