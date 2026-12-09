#!/usr/bin/env python3
"""Reproduce D3's audit/registration from the public Outerpedia GV 1.11.801 export.

Supply local directories containing equipment/{talisman,passives,pools}.json as
talisman.json, passives.json, pools.json and damage/buffs.json as buffs.json,
plus game-version.json. See the audit notes for exact commits and sources.
No downloads are performed; the script does not implement combat or import.
"""
import argparse
import collections
import csv
import json
import pathlib
import re

ROOT = pathlib.Path(__file__).resolve().parents[1]
PACK = ROOT / "content/packs/outerplane"
BASE = "https://github.com/Sevih/outerpedia/blob/44ddcafa295d97314524c1616aa380a490c68da6/data/generated/"
OBSERVATION = "observations/talisman-audit-gv1-11-801.md"
# Classification reflects the actual DSL scope, not mere presence in Catalog.
LIMITATIONS = {
    "assassins-charm": ("고정 132종의 선택 필살기 완료 AP", "C5 필살기 종류·버스트/자동 행동 문맥"),
    "executioners-charm": ("등록만", "C5 TARGET_RAGE와 원인 공격의 대상·행동 종료 상태 요약"),
    "gladiators-charm": ("선택 필살기 CP 및 기존 양수 WG가 있는 협공 보정", "C5 원인/부모 행동과 D5 협공의 기본 WG"),
    "mages-charm": ("선택 광역 행동 완료 AP", "C4/D4 동적 범위, C5 자동 행동/추가타 자격"),
    "of-hubris": ("선택 정량 공격의 치명 CP", "C5 실제 치명 판정/자동 공격 자격 및 D6 체인 정책"),
    "powerful-adventurers-talisman": ("고정 132종의 선택 필살기 완료 AP", "C5 필살기 종류·자동 행동 문맥"),
    "progenitors-charm": ("선택 정량 공격의 치명 CP", "C5 실제 치명 판정/자동 공격 자격 및 D6 체인 정책"),
    "prophets-charm": ("입장 CP 및 명시 대상이 있고 양수 기본 WG가 있는 단일 선택 공격 보정", "C4/D4 동적 범위, C5 자동 공격 종류·명중 경계, D5 기본 WG"),
    "rogues-charm": ("선택 정량 공격의 치명 CP", "C4/C5 대상 Break 상태 및 조건부 피해 보정, C5/D6 자동 치명 처리"),
    "sages-charm": ("양수 기본 WG가 있는 선택 광역 공격 보정", "C4/D4 동적 범위, C5 SKILL_START 유효 속성 우위와 자동 행동, D5 기본 WG"),
    "saints-charm": ("명시 분류된 지원 스킬 CP, 양수 기본 WG가 있는 체인 참가 WG", "C5 무피해 스킬·방어자 부활 패시브 요약, C6 원본 참가 종료 경계"),
    "sharp-adventurers-talisman": ("선택 정량 공격의 치명 CP", "C5 실제 치명 판정/자동 공격 자격 및 D6 체인 정책"),
    "tacticians-charm": ("등록만", "C5 SKILL_START 유효 속성 우위·실제 대상"),
    "undertakers-charm": ("선택 공격으로 확정된 적 처치 AP", "C5 부가 피해·자동 공격·처치 원인 문맥"),
    "vanguards-charm": ("선택 정량 광역 공격 피격 후 공격자 턴 정산 AP", "C4/D4 동적 범위, C5 방어자 종료 문맥/자동 행동"),
}
UNIMPLEMENTED = {"executioners-charm", "tacticians-charm"}
CP_CRIT = {"of-hubris", "progenitors-charm", "rogues-charm", "sharp-adventurers-talisman"}


def read(directory, name):
    return json.loads((directory / (name + ".json")).read_text(encoding="utf8"))


def slug(name):
    return re.sub(r"[^a-z0-9]+", "-", name.lower().replace("'", "")).strip("-")


def field(row, key):
    return row[key] if key in row else "unknown"


def disposition(family, effect):
    if family in UNIMPLEMENTED:
        return "", "blocked"
    if family in CP_CRIT:
        return ("critical-cp", "scoped") if effect["type"] == "BT_CP_CHARGE" else ("", "blocked")
    if family == "prophets-charm":
        return ("opening", "applied") if effect["type"] == "BT_CP_CHARGE" else ("single-attack-wg", "scoped")
    if family == "gladiators-charm":
        return ("ultimate-resource", "scoped") if effect["type"] == "BT_CP_CHARGE" else ("dual-attack-wg", "scoped")
    if family in {"assassins-charm", "powerful-adventurers-talisman"}:
        return "ultimate-resource", "scoped"
    if family == "mages-charm":
        return "aoe-ap", "scoped"
    if family == "vanguards-charm":
        return "area-hit-ap", "scoped"
    if family == "undertakers-charm":
        return "defeat-ap", "scoped"
    if family == "sages-charm":
        return ("area-wg", "scoped") if effect["type"] == "BT_WG_REVERSE_HEAL" else ("", "blocked")
    if family == "saints-charm":
        if effect["type"] == "BT_WG_REVERSE_HEAL":
            return "chain-wg", "scoped"
        return ("support-cp", "scoped") if effect["conditionType"] == "OWNER_SKILL_NO_DAMAGE" else ("", "blocked")
    raise ValueError(family)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("fixed", type=pathlib.Path)
    parser.add_argument("current", type=pathlib.Path)
    mode = parser.add_mutually_exclusive_group(required=True)
    mode.add_argument("--write", action="store_true")
    mode.add_argument("--check", action="store_true")
    args = parser.parse_args()
    blocks = ["talisman", "passives", "pools", "buffs", "game-version"]
    fixed = [read(args.fixed, name) for name in blocks]
    now = [read(args.current, name) for name in blocks]
    talismans, passives, pools, buffs, release = fixed
    assert release["resVersion"] == "1.11.801" == buffs["resVersion"]
    assert now[-1]["resVersion"] == now[-2]["resVersion"], "Inconsistent current export"
    assert talismans == now[0], "Item definitions changed; review new version before replacing scoped audit"
    buffs, now_buffs = buffs["buffs"], now[3]["buffs"]
    families = {}
    by_raw_id = collections.Counter()
    stages = {}
    rows = []
    team_rows = {}
    derived_mapping = {}
    standard_signatures = {}
    assert len(talismans) == 82
    for raw_id, data in sorted(talismans.items(), key=lambda pair: int(pair[0])):
        english, korean = data["name"]["en"], data["name"]["kr"]
        family = slug(english)
        equipment_id = family if family.startswith("talisman-") else "talisman-" + family
        # Hubris uses the canonical form without a duplicated talisman prefix.
        family = "of-hubris" if family == "talisman-of-hubris" else family
        scope, blocker = LIMITATIONS[family]
        stars = data["star"]
        derived_mapping[int(raw_id)] = equipment_id, stars
        signature = tuple((row["id"], row["level"], row["isAdd"]) for row in data["passives"])
        family_rank = equipment_id, stars
        if raw_id.startswith("95"):
            assert signature == standard_signatures[family_rank], raw_id
        else:
            assert family_rank not in standard_signatures, family_rank
            standard_signatures[family_rank] = signature
        by_raw_id[(stars, "fixed pool" if raw_id.startswith("95") else "standard")] += 1
        file = f"equipment/{equipment_id}.battle"
        path = PACK / file
        dsl = path.read_text(encoding="utf8")
        assert f"(equipment {equipment_id}" in dsl
        families[equipment_id] = (family, korean, english, file, scope, blocker)
        assert len(data["options"]) == 1
        for pool in data["options"]:
            assert pools[pool] == now[2][pool], pool
            for entry in pools[pool]:
                buff_id = entry["buff"]
                assert buffs[buff_id] == now_buffs[buff_id]
                source = buffs[buff_id][0]
                team_rows[(int(pool), entry["stat"])] = {
                    "pool_id": pool, "star": stars, "buff_id": buff_id, "stat": entry["stat"],
                    "mode": field(source, "applyingType"), "values_by_published_rank": json.dumps(entry["levels"]),
                    "target": field(source, "targetType"), "event": field(source, "createType"),
                    "duration": field(source, "turnDuration"), "weight": entry["weight"],
                    "execution": "assembled input only; no duplicate or composited application",
                    "source": BASE + "equipment/pools.json",
                }
        for option in data["passives"]:
            opt_id, unlock = option["id"], option["level"]
            source = passives[opt_id]
            assert source == now[1][opt_id]
            for buff_id in source["buff"].split(","):
                assert buffs[buff_id] == now_buffs[buff_id], buff_id
                item_rows = buffs[buff_id]
                use = next((item for item in item_rows if item["level"] == unlock), None)
                # Independent +10 effects point at a new BuffID whose only internal row is Level 1.
                if use is None and option["isAdd"] and len(item_rows) == 1:
                    use = item_rows[0]
                assert use is not None, (raw_id, opt_id, buff_id)
                assert use["createRate"] == 1000
                higher = any(s["level"] == 10 and not s["isAdd"] for s in data["passives"])
                enhancements = "+10" if unlock == 10 else "+0..+9" if higher else "+0..+10"
                effect, applies = disposition(family, use)
                if effect:
                    assert re.search(r"\((?:trigger|wg_bonus|wg_modifier) " + effect + r"\s", dsl), (raw_id, effect, file)
                stage = (opt_id, buff_id)
                stages[stage] = (use["type"], applies, equipment_id)
                lifetime = use.get("removeType", "passive" if use["createType"] == "PASSIVE" else "unknown")
                rows.append({
                    "raw_id": raw_id, "equipment_id": equipment_id, "ko": korean, "en": english,
                    "kind": "talisman/" + data["grade"], "mode": data["mode"], "stars": stars,
                    "enhancement": enhancements, "equip_condition": "talisman slot; no class restriction in family",
                    "option_id": opt_id, "buff_id": buff_id,
                    "option_operation": "add" if option["isAdd"] else "replace" if unlock == 10 else "base",
                    "effect_type": use["type"], "value_raw": field(use, "value"), "value_mode": field(use, "applyingType"),
                    "event": field(use, "createType"), "condition": field(use, "conditionType"),
                    "caller_skill_types": field(use, "callerSkillType"), "target": field(use, "targetType"),
                    "chance_permille": use["createRate"], "additive_flag": use.get("additiveAttack", "not serialized"),
                    "engine_activation_limit": "battle 1" if effect == "opening" else "positive base WG per target/action" if effect.endswith("-wg")
                        else "action 1" if effect else "",
                    "raw_independent_proc_cap": "not separately established", "duration_turns_raw": field(use, "turnDuration"),
                    "lifetime": lifetime, "main_option_pool": pool,
                    "registration": file, "declared_effect": effect, "runtime_effect": applies,
                    "import": "confirmed definition-id; synthetic account only",
                    "runtime_dependency": "explicit document or registered scenario; not autoloaded by gear ID",
                    "completeness": "unimplemented" if family in UNIMPLEMENTED else "partial",
                    "verification": "catalog + D3 focused representative cases" if effect else "catalog only",
                    "outstanding": blocker + "; team option composition/ordinary builder dependency",
                    "evidence": BASE + "equipment/talisman.json | " + BASE + "damage/buffs.json",
                })
    assert set(f for f, *_ in families.values()) == set(LIMITATIONS)

    import_file = ROOT / "src/BattleLab.Runtime/OuterplaneImport.fs"
    text = import_file.read_text(encoding="utf8")
    mapping = text.split("let private talismanDefinitions =", 1)[1].split("|> List.collect", 1)[0]
    actual_mapping = {}
    for gear_id, ranks in re.findall(r'"(talisman-[a-z-]+)", (.*)', mapping):
        for stars, raw_ids in re.findall(r"\(([456]), \[([\d; ]+)\]\)", ranks):
            for raw in raw_ids.split(";"):
                assert int(raw) not in actual_mapping, raw
                actual_mapping[int(raw)] = gear_id, int(stars)
    assert actual_mapping == derived_mapping, "D3 Import raw ID, rank or family mapping drifted"

    entries = []
    for gear_id, (family, ko, en, file, scope, limitation) in sorted(families.items()):
        omitted = {
            "subject": "전투·조립 계약",
            "specification": "기존 개인 효과 원본과 팀 주옵션",
            "missing": limitation,
            "required": "감사 문서에 정리한 일반 구성·원인 문맥 또는 게임 관측",
            "impact": "표현 불확실 또는 문서 없는 경로에서는 적용하지 않음",
            "observation": "GV 1.11.801, talisman-audit-gv1.11.801.csv",
        }
        entries.append({
            "id": gear_id, "kind": "equipment", "name": ko, "localizedNames": {"en": en},
            "file": file, "dependencies": [],
            "implementation": "Draft" if family in UNIMPLEMENTED else "Partial",
            "verification": "Untested" if family in UNIMPLEMENTED else "Tested",
            "sources": [BASE + "equipment/talisman.json", BASE + "damage/buffs.json"],
            "baseline": "GV 1.11.801", "scope": scope, "observations": [OBSERVATION],
            "evidence": [{"rule": "원본 장비 ID·성급·효과 및 기존 DSL 실행 범위", "level": "SourceDerived"}],
            "limitations": [limitation, "일반 빌더에서 장착 ID로 문서를 자동 공급하지 않음"],
            "omissions": [omitted],
        })
    scenarios = [{
        "id": "ame-mages-charm", "file": "scenarios/ame-mages-charm.battle",
        "definitions": ["outerplane/mystic-sage-ame", "outerplane/talisman-mages-charm", "synthetic/reserve"],
        "description": "마법사 6성 +0 AP 30과 삼장법사 아메의 실제 추가 턴 버스트 2를 검증한다.",
    }]
    import io
    def csv_text(data):
        out = io.StringIO(newline="")
        writer = csv.DictWriter(out, fieldnames=list(data[0]), lineterminator="\n")
        writer.writeheader()
        writer.writerows(data)
        return out.getvalue()

    expected = {
        PACK / "observations/talisman-audit-gv1.11.801.csv": csv_text(rows),
        PACK / "observations/talisman-team-options-gv1.11.801.csv": csv_text([team_rows[key] for key in sorted(team_rows)]),
        PACK / "registrations/talismans.json":
            json.dumps({"entries": entries, "scenarios": scenarios}, ensure_ascii=False, indent=2) + "\n",
    }
    for file, contents in expected.items():
        if args.write:
            file.write_text(contents, encoding="utf8")
        else:
            assert file.read_text(encoding="utf8") == contents, file
    print(f"{len(talismans)} IDs, {len(families)} families, {len(rows)} item/effect rows, {len(stages)} independent option/buff records")
    print(dict(by_raw_id))
    print(sorted(collections.Counter((kind, result) for kind, result, _ in stages.values()).items()))


if __name__ == "__main__":
    main()
