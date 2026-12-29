#!/usr/bin/env python3
"""Regenerate the current OUTERPLANE blocker ledger, preserving audit provenance.

Underlying rows are historical claims, not evidence of live implementation.
Only explicit namespaces and reviewed aliases collapse claims; separate issues
sharing a contract or a raw ID remain separate. Source ordinals refer to CSV
records, not physical lines. No source dumps or external network are required.
"""
import argparse
import csv
import io
import json
from collections import Counter
from dataclasses import dataclass, field
from pathlib import Path
import re

OBSERVATIONS = Path("content/packs/outerplane/observations")
REGISTRY = "d7-blocker-registry.csv"
COLUMNS = ("blocker_id", "target", "skill_scope", "source_effect_ids", "status",
           "cause", "contract", "dependencies", "resolution", "verification",
           "audit_occurrences", "audit_sources")
D1 = "resource-audit-gv1.11.801.csv"
D2 = "chain-audit-gv1.11.801.csv"
D3 = "talisman-audit-gv1.11.801.csv"
D4 = "damage-policy-audit-gv1.11.801.csv"
D41 = "remaining-source-audit-d41-gv1.11.801.csv"
D5 = "resource-auto-action-d5-gv1.11.801.csv"
D6 = "chain-completion-d6-gv1.11.801.csv"
D41_KEYS = """polar-s3-clip vlada-raptor-clip vlada-punish-rate lisha-s2-clip
cf-lisha-b3-policy brush-enemy-curve lisha-ee-penetration cf-lisha-earth-pen
akari-reaction-chance bell-nonattack-suppression epsilon-ee-gauge titia-ee-damage titia-boss-pen
skadi-boss-rate skadi-s3-stack skadi-mode-tag santa-ee-first santa-s2-target santa-turn-damage-cap
talisman-import-alias""".split()
D5_KEYS = """ap-normal-nonranger ap-normal-ranger ap-attacker ap-defender ap-healer ap-mage
cp-isolated cp-same-team resource-entry-cap cp-burst selected-basic-wg
sterope-parent-wg ame-mandala-wg iota-dark-assist-wg luna-water-assist-wg delta-counter-wg
rey-mode-tag rey-assist-ap caren-followup-wg saeran-burst-wg santa-auto-wg skadi-auto-wg
talisman-prophets-charm talisman-sages-charm talisman-advantage
talisman-executioners-charm talisman-saints-charm talisman-rogues-charm talisman-automatic-evidence""".split()
D5_TOPICS = """비속도형 일반 턴 AP|속도형 일반 턴 AP|공격형 종료 AP|방어형 피격 종료 AP|회복형 아군 피격 종료 AP|마법형 스킬별 AP|관측 고립 속성 CP|그 외 팀 속성 CP|입장과 자원 상한|내재 버스트 CP|선택 B0 기본 WG|버스트가 요청한 추가타 WG|선택과 만다라 자원 분기|암속성 협공 WG|수속성 협공 WG|자신 반격 WG|전용장비 +10 WG|상성 AP와 협공 AP|S2 자동기 WG|변신 전 B1/B2 WG|선택과 자동 S1 WG|선택 및 협공 WG|장착자 단일 후속 WG|장착자 광역 후속 WG|상성 기반 AP/CP|분노 기반 CP/AP|방어형 부활|브레이크 대상 +10 피해|피격 집계·치명 결과·자동 자격""".split("|")
D5_ENGINE = {"talisman-executioners-charm", "talisman-rogues-charm"}
D5_ADVANTAGE = {
    "talisman-tacticians-charm": "전술가 AP",
    "talisman-sages-advantage": "현자 CP",
}
D5_AUTOMATIC = {
    "talisman-vanguards-charm": "방어자 종료 범위",
    "talisman-of-hubris": "실제 치명 결과",
    "talisman-progenitors-charm": "실제 치명 결과",
    "talisman-sharp-adventurers-talisman": "실제 치명 결과",
    "talisman-mages-charm": "광역 자동 행동",
    "talisman-undertakers-charm": "처치 원인",
    "talisman-assassins-charm": "실제 필살기 종류",
    "talisman-powerful-adventurers-talisman": "실제 필살기 종류",
}
ENGINE_DEPENDENCIES = {
    "akari-reaction-chance": ("C4 action damage policy", "선행 결과: 난수 단위·대상과 동일 seed 재생"),
    "bell-nonattack-suppression": ("C3 action_kind / C4 response scope", "선행 결과: 비공격이 허용/차단할 반응 종류"),
    "santa-turn-damage-cap": ("C4 damage application / C5 direct parent", "선행 결과: 뿌리 일반 턴·자동기 합류/리셋 실측"),
    "dot-chain-damage-cap": ("C4 damage application", "선행 결과: DoT 및 복수 출처의 합산 범위"),
    "talisman-rogues-charm": ("C4 damage policy / active Break query", "Break 상태 전이를 변경하지 않는 읽기 계약"),
    "talisman-tacticians-charm": ("C4 damage policy / C5 skill event", "피해 전 최종 상성 판정·실제 대상의 의미 확인"),
    "talisman-sages-advantage": ("C4 damage policy / C5 skill event", "피해 전 최종 상성 판정·실제 대상의 의미 확인"),
    "talisman-executioners-charm": ("C5 action settlement", "TARGET_RAGE 원본 분류 및 피격 경계"),
    "skadi-mode-tag": ("C4 combat_tag / scenario scope", "게임 모드 표식 4089002·4089003 실제 공급자"),
    "rey-mode-tag": ("C4 combat_tag / scenario scope", "적별 4089002 부여 범위 원본과 실측"),
    "chain-opener-autoload": ("C6 chain_opener / enable_chain", "수동 명시 실행 계약 유지, 모드별 근거 분리"),
    "equipment-doc-autoload": ("C3.1 equipment / Import", "기존 manifest·Import 의존성 및 버전 정책 유지"),
    "talisman-team-option": ("C3.1 equipment / assembled stat source", "실전 주옵션 동일계열 중복 규칙과 적용 시점"),
    "ee-rank-stages": ("C3.1 equipment ranks / assembled stat source", "기존 +0·+10 별칭 및 Import 강화단계 동치"),
    "chain-clip-kuro": ("C4 피해 요청 / 미모델링 전투 스탯", "2000079_2_8: ST_GET_GOLD_RATE 피해 스탯의 원본 의미"),
}

FIND = set("dahlia dianne epsilon eternal hanbyul-lee sigma viella".split())
MARKED = set("lily mero monad-iota pesketh tamara".split())
D4_ALIASES = {
    "ais-wallenstein":"chain-role-ais-wallenstein", "akari":"akari-reaction-chance",
    "anarky":"anarky-auto-order", "bell-cranel":"bell-nonattack-suppression",
    "core-fusion-lisha":"cf-lisha-b3-policy", "core-fusion-snow":"chain-role-core-fusion-snow",
    "demiurge-luna":"polar-s3-clip", "rin":"chain-role-rin", "vera":"chain-role-vera",
    "midnight-rush-skadi":"skadi-chain-start-policy",
}

@dataclass
class Entry:
    sources: set = field(default_factory=set)
    ids: set = field(default_factory=set)
    priority: int = -1
    fields: tuple = ()

def csv_rows(directory, name):
    with (directory / name).open(encoding="utf-8", newline="") as file:
        yield from enumerate(csv.DictReader(file), 1)

def ledger(directory):
    entries = {}
    def add(key, order, ref, target, scope, ids, status, cause, contract,
            need, verify, dependencies="-"):
        e = entries.setdefault(key, Entry())
        if ref in e.sources:
            raise ValueError(f"duplicate source locator for {key}: {ref}")
        e.sources.add(ref)
        if ids and ids != "-":
            e.ids.add(ids)
        if order > e.priority or order == e.priority and not e.fields:
            e.fields = (target, scope, status, cause, contract, dependencies, need, verify)
            e.priority = order

    def md(name, slug, key, target, scope, status, cause, contract, need, verify, deps="-", ids=""):
        source = directory / name
        if slug not in source.read_text(encoding="utf-8"):
            raise ValueError(f"changed historical anchor: {name}:{slug}")
        add(key, 0, f"{name}:{slug}", target, scope, ids, status, cause,
            contract, need, verify, deps)

    completion = "content-completion-gv1.11.801.md"
    for key, target, scope, state, kind, contract, need, anchor in [
        ("assist-clip-selection","27개 협공 후보 중 14종","전용 협공 공중/지상","open","observation","assist_skill","같은 계정 랭크·적 조건에서 자세와 타격 구성 분리 검사","협공 분기와 랭크"),
        ("assist-import-rank","전용 협공 사용자","Import 협공 랭크","partial","observation","C3.1 / stat_source assembled","실계정 협공 스킬 레벨/일반 슬롯과 상속 여부 비교","협공 분기와 랭크"),
        ("polar-s3-policy","데미우르고스 루나","극야 S3 범위·+10 정책","resolved","none","C4 damage_policy_patch","D4의 형태별 광역 분류와 반응 억제 합성 유지","형태별 광역 정책"),
        ("akari-reaction-chance","아카리","S3 확률형 반응 억제","open","engine","C4 행동 시작 마스크","행동/대상 난수 스코프 확인 후 의미 계약 추가","확률형 반응 억제"),
        ("bell-nonattack-suppression","벨 크라넬","S2 비공격 반응 억제","open","engine","C4 요청 정책","비공격 행동 전체와 레벨별 마스크 계약","비공격 효과 발동 뒤 반응 억제"),
        ("viella-b3-policy","그노시스 비엘라","S1 B3 × 초월 정책","resolved","none","C4 damage_policy_patch","버스트 범위와 초월 마스크를 독립 합성한 D4 범위 유지","버스트와 초월 정책 합성"),
        ("ee-rank-stages","전용장비","강화 +0~+9 및 계층","open","engine","C3 장착 조건 / 조립 경계","기존 별칭과 별도로 D3 계급 조건을 재사용할지 검토","강화 +0~+9"),
        ("dot-chain-damage-cap","DoT·추가 피해 사용자","다중 출처/폭발 피해 상한","open","engine","C4 피해 요청","상한 바구니의 원본 스코프와 리셋 증거 후 합산 계약 검토","다중 DoT/추가타 합산 피해 상한"),
        ("buff-transfer-scope","강화 강탈·이전 사용자","전체 인스턴스 및 아군 재분배","partial","engine","C1/C4 대상·트리거","원본 강탈 범위/가중치 및 동시에 여러 강화 이동 계약","전체 강화 인스턴스 강탈"),
    ]:
        md(completion, anchor, key, target, scope, state, kind, contract, need,
           "고정 원본과 조건별 Native 재생")

    d1md = "resource-audit-gv1.11.801.md"
    for key, actor, anchor in [
        ("iota-dark-assist-wg","모나드 요타","모나드 요타의 암속 협공 WG"),
        ("luna-water-assist-wg","일반 루나","일반 루나 EE"),
        ("delta-counter-wg","일반 델타","일반 델타 EE"),
        ("rey-mode-tag","레이","상태 4089002"),
        ("sterope-parent-wg","스테로페","스테로페 추가타"),
        ("selected-basic-wg","플레이어블","일반 S1과 기본기 협공"),
        ("cp-burst","공통","내재 `GainCP`"),
        ("ap-mage","마법형","마법형의 내재 `GainAP`"),
        ("caren-followup-wg","캐런","캐런의 후속타"),
        ("saeran-burst-wg","데미우르고스 세이란","데미우르고스 세이란의 다른 형태"),
    ]:
        md(d1md, anchor, key, actor, "자원 적용 경계", "open", "observation",
           "C1/C5", "D5 원본 감사로 현재 결과 확인", "일반·자동 및 WG/AP/CP 변화 비교")

    hold_keys = {"caren":"caren-followup-wg", "demiurge-saeran":"saeran-burst-wg"}
    for n, r in csv_rows(directory, D1):
        if not r["slot_holds"]:
            continue
        add(hold_keys[r["unit"]], 1, f"{D1}:row {n}", r["unit"], r["slot_holds"],
            "", "open", "source", "C5", "후속 원본 슬롯 매핑", "자원 정산 경로 테스트")

    # C8.2 resolves supplying documents explicitly, not mode detection or opt-in policy.
    d112_ref = "../../../../docs/OUTERPLANE_D112_SHARED_SUPPLY.md"
    if (directory / d112_ref).is_file():
        add("chain-opener-autoload", 12, d112_ref + ":공통 체인 개시", "공통 체인",
            "빌더·Import의 명시 공급 및 활성화", "", "partial", "observation",
            "C8.2 라이브러리 문서 / C6 enable_chain",
            "카탈로그에서 선택 공급하는 경로와 수동 공급의 전체 실행이 동치. 모드별 자동 활성화 보류",
            "d11-shared-supply: 개시 50 CP, 4인 순서, 실제 AP·CP·WG 사건")
        add("equipment-doc-autoload", 12, d112_ref + ":공통 장비", "전체 탈리스만",
            "빌더·Import의 명시 공급 및 조립 보존", "", "partial", "engine",
            "C8.2 sharedEquipment / 라이브러리 의존성",
            "기존 장비 ID와 조립을 보존하고 공통 장비 문서를 선택 공급; 미선택 문서는 자동 장착하지 않음",
            "ImportTests의 sharedEquipment 출력과 Native/WASM 명시 문서 공급 비교")

    d2md = "chain-audit-gv1-11-801.md"
    for key, anchor, status, cause, contract, why in [
        ("chain-common-opener","정식 콘텐츠·일반 시나리오 빌더·계정 Import의 개시 미지원","resolved","none","C6 chain_opener / enable_chain","명시적으로 로드하는 PvE 공통 예제"),
        ("chain-opener-autoload","구성 계약","open","engine","C6 수동 공급","UI·Import 자동 공급은 별도"),
        ("chain-mode-eligibility","일반 아레나 미지원","partial","observation","C6 requires_action / normal_turn_only","모드별 허용·비용과 행동 불가 관측"),
        ("chain-hit-selection","지상/공중 애니메이션의 실제 선택","open","observation","C2/C6 순서 및 실행","공중/지상 트리거와 치명·빗나감 판정의 선택 조건 구분"),
    ]:
        md(d2md, anchor, key, "공통 체인", "개시/실행", status, cause, contract, why,
           "수동 순서·비용·종료와 모드별 실전 재생")

    for n, r in csv_rows(directory, D2):
        actor, note = r["unit"], r["remaining and source notes"]
        ref = f"{D2}:row {n}/{actor}"
        if r["role runtime verification"] != "적용":
            why = ("활성 Break 판정" if actor in FIND else
                   "Marked 대상 강제 및 피해 합성" if actor in MARKED else note)
            cause = "engine" if actor in FIND | MARKED | {"anarky"} else "observation"
            add(f"chain-role-{actor}", 2, ref + ":role", actor, r["role"],
                "; ".join(sorted(set(re.findall(r"(?:[0-9]{7}_[0-9a-z_]+)", note)))),
                "partial" if r["role runtime verification"] == "부분 작동" else "open",
                cause, "C2/C6 체인 순번·수명", why,
                "실행 역할·비동일 위치·후속 피해/자원 원인 비교")
        if r["ordinary quantified"] == "False" or r["last finisher quantified"] == "False":
            strike = json.loads(r["raw strikes (id/type/target/range/damageFactor/clip/WG/GainAP/GainCP/buffs)"])
            is_ground = {"strike_aerial", "strike_ground"}
            relevant = [x for x in strike if x["type"] in is_ground or r["last finisher quantified"]=="False" and x["type"]=="strike_finish"]
            missing = any(x.get("clip") is None for x in relevant)
            add(f"chain-clip-{actor}", 2, ref + ":clip", actor, "chain-strike 변형",
                "; ".join(str(x["id"]) for x in relevant), "open",
                "engine" if actor == "kuro" else ("source" if missing else "observation"),
                "integer_damage / C6 체인 실행", "누락·불일치 클립과 판정 근거를 확보한 변형만 정량화",
                "레벨별 실제 HP·타격·접촉 대상 대조", "OPB-chain-hit-selection")

    for n, r in csv_rows(directory, D3):
        if not r["outstanding"]:
            continue
        key = r["equipment_id"]
        kind = "engine" if key in {"talisman-rogues-charm","talisman-executioners-charm","talisman-tacticians-charm"} else "observation"
        ref = f"{D3}:row {n}/{r['raw_id']}"
        ids = r["buff_id"] or r["option_id"]
        note = r["outstanding"].split(";")[0]
        status = "partial" if r["completeness"]=="partial" else "open"
        if key == "talisman-sages-charm":
            add("talisman-sages-advantage", 3, ref + ":advantage", key, "상성 CP", ids,
                "open", "engine", "C4/C5", "실제 SKILL_START 상성·원인 행동",
                "지정 속성 상성과 강제 속성 우위 전후의 CP 비교")
            note = "선택 이외 광역·자동 WG의 포함 경계와 기본 WG"
            ref += ":wg"
        if key == "talisman-rogues-charm":
            add("talisman-rogues-crit-boundary", 3, ref + ":critical", key, "자동 공격 및 체인 치명", ids,
                "open", "observation", "C4/C6", "치명 결과와 실제 자동 공격 자격 관측",
                "정량 일반·협공·추가타/체인 각각 비교")
            note = "피해 시점의 활성 Break 상태와 조건부 피해"
            ref += ":break"
        add(key, 3, ref, key, "등급·발동 단계 전체", ids, status,
            kind, "C3.1/C4/C5/C6", note,
            "장착/미장착 및 성급·강화·자동기/체인 구간 비교")
    talisman_md = "talisman-audit-gv1-11-801.md"
    for key, anchor, why in [
        ("talisman-team-option", "팀원 전파", "팀 주옵션 전파·비중첩·선택과 조립 우선순위"),
        ("equipment-doc-autoload", "일반 빌더나 Import에서 장비 문서를 자동", "명시 등록 의존성 없이 일반 빌더/Import가 정의를 공급"),
    ]:
        md(talisman_md, anchor, key, "전체 탈리스만", "조립·문서 공급", "open", "engine",
           "C3.1 equipment / stat_source assembled", why, "팀 중복 장착과 조립/수동 입력 재생")

    for n, r in csv_rows(directory, D4):
        note = r["blocker"]
        if not note:
            continue
        actor = r["unit"]
        if actor == "demiurge-vlada":
            key = "vlada-raptor-clip" if r["original_skill"] == "7502" else "vlada-boss-pierce"
        elif actor == "gnosis-viella":
            key = "viella-chain-policy-evidence" if "공식 6성" in note else "viella-auto-pierce"
        else:
            key = D4_ALIASES[actor]  # explicit review required for newly populated rows
        add(key, 4, f"{D4}:row {n}/{r['original_skill']}", actor,
            r["dsl_skill"] or r["raw_type"], r["original_skill"], "open", "observation",
            "C4 피해 정책", note, "단일·광역·형태·반응의 실제 실행 비교")
        if key == "vlada-raptor-clip":  # disjoint unresolved rate in the same historical row
            add("vlada-punish-rate", 4, f"{D4}:row {n}/rate", actor, "징벌 보정",
                "2000075_2_2", "open", "observation", "C4 per-request damage rate",
                note, "보호/징벌 자동기별 피해·발동 순서 비교")

    status = {"resolved":"resolved", "partial":"partial", "unresolved":"open"}
    d41_causes = {"clip_unconfirmed":"source", "rules_observation":"observation",
                  "source_conflict":"source_conflict", "source_insufficient":"source",
                  "dsl_underused":"content", "engine_contract":"engine"}
    for n, r in csv_rows(directory, D41):
        if r["id"] != f"D41-{n:02}":
            raise ValueError(f"Review changed D4.1 audit order: {r['id']}")
        key = D41_KEYS[n-1]
        condition = r["remaining"] or r["change"]
        add(key, 5, f"{D41}:{r['id']}", r["character"], r["scope"], r["source_ids"],
            status[r["status"]], "none" if r["status"]=="resolved" else d41_causes[r["category"]],
            r["existing_contract"], condition, r["verification"])
    for n, r in csv_rows(directory, D5):
        if r["구분"] != D5_TOPICS[n-1]:
            raise ValueError(f"Review changed D5 audit topic: {r['구분']}")
        key = D5_KEYS[n-1]
        s = {"반영":"resolved","부분":"partial","보류":"open"}[r["처리"]]
        if key == "talisman-advantage":
            for k, actor in D5_ADVANTAGE.items():
                add(k, 6, f"{D5}:row {n}/{k}", actor, r["구분"], r["원본"], "open", "engine",
                    "C4/C5 최종 행동 상성", r["후속"],
                    "자연 상성·강제 상성·실제 표적으로 AP/CP 사건 비교")
            continue
        if key == "talisman-automatic-evidence":
            for k, scope in D5_AUTOMATIC.items():
                # Broad follow-up is provenance, not a new item or a replacement
                # for the narrower D3 descriptions.
                add(k, 2, f"{D5}:row {n}/{k}", k, scope, "", "open", "observation",
                    "C3/C5/C6", r["후속"], "일반·자동·체인 경계별 자원/피해 비교")
            continue
        cause = "none" if s=="resolved" else ("engine" if key in D5_ENGINE else "observation")
        add(key, 6, f"{D5}:row {n}", r["대상"], r["구분"], r["원본"], s, cause,
            "C1/C3/C5 자원·자동 행동",
            ("현재 활성 Break 대상만 +10 피해; 기존 Break 전이와 분리" if key=="talisman-rogues-charm" else
             r["후속"] if s!="resolved" else r["구현 범위"]),
            "원본 행동 원인과 등급을 고정하고 실제 AP/CP/WG 변화 대조")
    for n, r in csv_rows(directory, D6):
        actor = r["캐릭터"]
        key = "chain-clip-"+actor if actor in {"demiurge-luna","iris"} else "chain-role-"+actor
        s = {"해결":"resolved","부분":"partial","미해결":"open"}[r["처리"]]
        cause = "none" if s=="resolved" else ("engine" if actor in FIND | MARKED | {"anarky"} else "observation")
        # Some D6 rows point back to the exact per-character D2 ID rather than repeating it.
        ids = r["원본 ID"] if "CSV 참조" not in r["원본 ID"] else ""
        add(key, 7, f"{D6}:row {n}/{actor}", actor, r["적용 경계"], ids,
            s, cause, "C2/C6 chain_finished·상태 수명", r["후속"], r["실행 검증"])

    d5_selected = "selected-s1-wg-audit-d5-gv1.11.801.csv"
    for n, r in csv_rows(directory, d5_selected):
        if r["unit"] != "shu":
            continue
        ref = f"{d5_selected}:row {n}/shu"
        add("selected-basic-wg", 8, ref, "플레이어블 132종", "선택 무버스트 S1 WG",
            r["raw_s1_wg"], "resolved", "none", "C3/C5 선택 B0 + wg_bonus",
            "D7의 슈 적용으로 D5의 대상별 선택 B0 정산 132/132; 자동기에는 미상속",
            "캐릭터 S1 레벨별 및 자동/장비 WG 회귀", "OPB-shu-s1-ee-wg")
        add("shu-s1-ee-wg", 8, ref, "shu", "S1 일반/버스트 및 EE WG",
            "3801,3819,3820,3821; BID_CEQUIP_2000038", "resolved", "none",
            "C3 실제 행동 및 C5 wg_bonus",
            "선택 S1 WG와 단계·장비 보정 합성; 기존 버스트 경계 보존",
            "선택 기본기·버스트·별칭 및 자동 행동 WG 변화 확인")
    for key, target, scope, ids, need in [
        ("saeran-s3-cooldown-version", "saeran", "S3 CT", "2303",
         "GV801 수치 6/6/6/5/5와 2025-10-23 공식 패치 및 공개 표기 5/5/5/4/4의 대응 버전 미확인"),
        ("cf-snow-s2-cooldown-source", "core-fusion-snow", "S2 CT Lv4", "352",
         "고정 원본 단일 Lv4에서 5, DSL 3; 공개 툴팁 및 실제 레벨별 재사용 시점 대조"),
    ]:
        add(key, 8, f"{D1}:unit {target}", target, scope, ids, "open", "source_conflict",
            "기존 레벨별 cooldown", need, "동일 버전 원본·공식 및 회귀 실행")

    # C8.5 content uses the already merged keyed rank contract for initial stats.
    d13_static = "../../../../docs/OUTERPLANE_D13_STATIC_EQUIPMENT.md"
    if (directory / d13_static).is_file():
        add("ee-rank-stages", 15, d13_static + ":검증", "전용장비",
            "강화·기존 별칭·Import 정적 스탯", "2000102 / 2100112 / 2100061 / 2100084 / 2100063 / 2100089",
            "partial", "content", "C8.5 equipment_family / stat_source assembled",
            "D12의 정적 HP·방어력 예외 6종을 같은 장비 계열로 정리; 페스케트는 독립 반영",
            "기본 ID·명시 +0/+9/+10·별칭·동시 입력 전투 초기화 및 Native/WASM 대조",
            "범위 밖 장비 효과의 원본 및 실측과 팀 정적 보정 계약은 별도")

    # D13's independent Pesketh extension does not change the open static-stat scope.
    d13_pesketh = "pesketh.md"
    d13_anchor = "D13 독립 적용: 전용장비 +10"
    if d13_anchor in (directory / d13_pesketh).read_text(encoding="utf-8"):
        add("ee-rank-stages", 14, d13_pesketh + ":" + d13_anchor, "전용장비",
            "+0~+9 / +10 및 기존 별칭·Import 예외", "2000041 / 2100041; BID_CEQUIP_MAIN_DMG_EARTH",
            "partial", "content", "C3.1 EquipmentAtLeast / 동일 해금 키 / 제한된 Import 매핑",
            "D12 27종에 페스케트 1종 추가. 초기 스탯 계층은 C8.5 이후 검토",
            "전투 회귀: +9/+10 강탈 수, 장비 표현 동시 입력, 표식 후 실제 대상 피해와 WG",
            "동일 장비 계열의 초기 스탯 키/순위 합성과 나머지 원본·실측")

    # D12 refines the same equipment blocker, leaving the D8 and D10 evidence intact.
    d12_ref = "../../../../docs/OUTERPLANE_D12_EQUIPMENT_EXCEPTIONS.md"
    if (directory / d12_ref).is_file():
        add("ee-rank-stages", 13, d12_ref + ":보완", "전용장비",
            "+0~+9 / +10 및 기존 별칭·Import 예외", "", "partial", "content",
            "C3.1 EquipmentAtLeast / 동일 해금 키 / 제한된 Import 매핑",
            "D10 보류 43종 검토, 27종의 장비 효과 연결·기본 복구; 키 없는 초기 스탯과 미확정 자료는 보류",
            "EquipmentEffectTests, 대표 전투, ImportTests에서 중복·스탯·정책 검증",
            "동일 장비 계열의 초기 스탯 키/순위 합성과 나머지 원본·실측")

    # D10 expands the scoped migration without redefining any historical audit evidence.
    d10_ref = "../../../../docs/OUTERPLANE_D10_EQUIPMENT_RANKS.md"
    if (directory / d10_ref).is_file():
        add("ee-rank-stages", 10, d10_ref + ":변경 대상 원본 ID", "전용장비",
            "+0~+9 / +10 및 기존 별칭", "", "partial", "content",
            "C3.1 EquipmentAtLeast / 동일 해금 키 교체",
            "D8 2종 유지, +10 수치가 확인된 69종을 추가. 공유 장비·수동 스탯·패치 합성 등 예외 미이식",
            "EquipmentEffectTests: 전체 연결 캐릭터의 성장·스킬 단계 구성 비교 및 대표 효과의 실제 실행",
            "나머지 캐릭터의 원본 ID 및 별칭/조립/동시 장착 동치 검증")

    ember = "summer-knights-dream-ember.md"
    for key, anchor, scope, ids, status, cause, contract, need, test in [
        ("summer-ember-s3-cooldown", "10603", "S3 sudden-strike cooldown", "10603",
         "resolved", "none", "레벨별 cooldown",
         "GV702/GV801 원본·최대 레벨 도감과 동치: Lv4/5 CT 5→4",
         "SummerEmberTests의 S3 강화 레벨별 cooldown"),
        ("summer-ember-s3-boss-nonlethal", "10603", "S3 보스 후속 고정 피해",
         "2000106_3_5; 2000106_3_6", "resolved", "none",
         "profile_damage 고정 피해 / CanKill=false",
         "보스 공격 뒤 기본 8%, 푸른 열정 5스택에서 16%; 기존 소유자 기반 선행 고정 피해 보존",
         "SummerEmberTests의 일반·보스, 0/5 스택, HP 1에서 비살상 대조"),
        ("summer-ember-boss-ee", "10603", "전용장비 보스 보정", "2000106 전용장비",
         "open", "source", "C3.1 equipment / per-target damage",
         "장착·강화별 피해 스코프·수치 확보, 기본 후속 고정 피해에 합산하지 않음",
         "미장착/기본/+10에서 보스와 비보스 HP 비교"),
        ("summer-ember-defender-cap", "10603", "방어형 단독 피해 상한", "2000106",
         "open", "engine", "C4 damage application",
         "원본의 상한 대상·스코프·리셋 실측 후 합산 계약",
         "단독·혼합 직업의 한 턴/연속 피해로 제한 및 리셋 비교"),
    ]:
        md(ember, anchor, key, "summer-knights-dream-ember", scope, status, cause,
           contract, need, test, ids=ids)
        e = entries[key]
        e.sources.add(f"../registrations/summer-knights-dream-ember.json:{key}")

    d114_ref = "../../../../docs/OUTERPLANE_D114_DAMAGE_RATE_GEAR.md"
    if (directory / d114_ref).is_file():
        add("talisman-rogues-charm", 14, d114_ref + ":도적", "talisman-rogues-charm", "6★ +10",
            "BID_OOPART_CP_6_03_lv10", "resolved", "none", "C8.3 장비 damage_rate_modifier",
            "착용자 정수 피해의 활성 Break 대상에 +100‰. 별도 치명 CP 및 자동 자격은 유지",
            "현재 활성 Break와 일반 대상, +9/+10, 기존 피해율 합성·고정 피해 제외")
        add("summer-ember-boss-ee", 14, d114_ref + ":엠버", "summer-knights-dream-ember",
            "전용장비 수속성 아군의 보스 피해율", "BID_CEQUIP_2000106", "resolved", "none",
            "C8.3 상태 damage_rate_modifier / 동일 장착 Trigger ID",
            "수속성 아군(조건에 맞는 착용자 포함)의 보스 정수 피해 +500‰; 별개 +10 열정 유지",
            "혼합 속성·보스 대상, 미장착/장착과 장비 표현 동시 입력, 기존 피해율과 합성")

    # D8 adds current dispositions without changing the historical D0–D7 anchors.
    for key, name, anchor, target, scope, ids, state, cause, contract, dependencies, need, verify in [
        ("ee-rank-stages", "hanbyul-lee.md", "D8 전용장비 강화 단계",
         "전용장비", "+0~+9 / +10 및 기존 별칭", "2000021 / 2100021; 2700021 / 2710021",
         "partial", "content", "C3.1 EquipmentAtLeast / 동일 Trigger ID 교체",
         "다른 전용장비마다 원본 강화 교체/추가 및 Import 별칭·수동 스탯 경계를 대조",
         "이한별·레조넌스 이한별의 명시 +10을 기존 별칭과 동치로 구성. 다른 전용장비는 미이식",
         "HanbyulLeeTests: +0/+9/+10 및 별칭, 동시 장착과 조립 입력 게이지"),
        ("ee-rank-stages", "resonance-hanbyul-lee.md", "D8 전용장비 강화 단계",
         "전용장비", "+0~+9 / +10 및 기존 별칭", "",
         "partial", "content", "C3.1 EquipmentAtLeast / 동일 Trigger ID 교체",
         "다른 전용장비마다 원본 강화 교체/추가 및 Import 별칭·수동 스탯 경계를 대조",
         "이한별·레조넌스 이한별의 명시 +10을 기존 별칭과 동치로 구성. 다른 전용장비는 미이식",
         "HanbyulLeeTests: +0/+9/+10 및 별칭, 동시 장착과 조립 입력 게이지"),
        ("chain-clip-demiurge-saeran", "demiurge-saeran.md", "12905/12906",
         "demiurge-saeran", "변신 전/후 chain-strike", "12905/12906; 13005/13006",
         "partial", "source", "integer_damage / C6 체인 실행", "OPB-chain-hit-selection",
         "12905/12906의 공통 3타 정량화; 13005/13006 직접 타격 클립과 변신 상태는 보류",
         "OuterplaneD6LunaTests: 5레벨, 복수 대상, HP·타격·WG·역할 피해"),
        ("saeran-burst-wg", "demiurge-saeran.md", "12921",
         "데미우르고스 세이란", "선택 S1 B1/B2 및 변신하지 않는 B3 WG", "12921 / 13021",
         "partial", "observation", "C5 실제 행동·버스트 분기", "기존 HP 0 상태 전이 변경 금지",
         "12921은 반동 후 생존 경로에서 WG 1/2/2/3/3; HP 0 및 별도 13021 형태의 정산은 보류",
         "OuterplaneD5Tests: 5레벨 비치명 반동 및 기존 B0/B1/B2/HP 0 경계"),
        ("vlada-punish-rate", "demiurge-vlada.md", "D8",
         "demiurge-vlada", "선택 S1 및 B1–B3의 기존 징벌 중 피해 보정", "2000075_2_2",
         "partial", "observation", "기존 상태 조건 / 피해 요청별 damage_rate",
         "S3 신규 부여와 자동·체인 적용 경계 실측",
         "이미 징벌인 선택 S1/B1–B3에 +100‰; D4.1 랩터 보존, 다른 자동·체인은 미확정",
         "VladaTests: S1 및 3단계 버스트 실제 피해의 징벌 유무 비교"),
        ("summer-ember-boss-ee", "summer-knights-dream-ember.md", "D8 전용장비 보스 피해 원본 확인",
         "summer-knights-dream-ember", "전용장비 수속성 아군의 보스 피해율", "BID_CEQUIP_2000106",
         "open", "engine", "아군 피해 요청별 대상 조건 및 출처별 피해율 가산",
         "전용장비 기본 및 +10의 별도 효과와 구분",
         "500‰ 및 수속성·보스 조건 확인; 피해율 정산 계층을 보존하는 공통 장비 계약이 필요",
         "향후 미장착/기본/+10과 수속성·다른 속성, 보스·일반 적 실제 피해 비교"),
        ("vlada-boss-pierce", "demiurge-vlada.md", "trancendent_8_2000075_1",
         "demiurge-vlada", "5★+ S3 destruction-blade", "7503 / trancendent_8_2000075_1",
         "resolved", "none", "C3 초월 / C4 피해 요청별 pierce_rate", "-",
         "원본 SKT_ULTIMATE 및 TARGET_IS_BOSS 확인. S3 보스 관통 +30%p만 적용",
         "VladaTests: 혼합 광역, 4/5/6★, 조립 입력, S1 B3와 징벌 랩터 분리"),
    ]:
        if anchor not in (directory / name).read_text(encoding="utf-8"):
            raise ValueError(f"changed D8 observation anchor: {name}:{anchor}")
        add(key, 9, f"{name}:{anchor}", target, scope, ids, state, cause, contract, need, verify, dependencies)

    # D9: original role activation is distinct from the bounded damage consumers.
    d9_ref = "../../../../docs/OUTERPLANE_D9_C7_CONTENT.md"
    d9_doc = directory / d9_ref
    if d9_doc.is_file():
        add("chain-role-anarky", 10, d9_ref + ":구현/아나키", "anarky", "Companion",
            "2000116_chain_1_1", "resolved", "none", "C7.2 equipped_ultimate",
            "참가 공격 뒤 아군 각자의 등록 궁극기만 CT -1; 형태·사망 아군 게임 경계는 미확인",
            "AnarkyGv801Tests: 슬롯이 다른 궁극기, 미정의 및 비참가 대조")
        for slug, raw, timing in [
            ("dianne", "2000074_chain_1_1", "첫 참가 공격 완료"),
            ("viella", "2000108_chain_1_1", "첫 참가 공격 완료"),
            ("eternal", "2000043_chain_1_1", "Companion 참가 공격 완료"),
            ("sigma", "2000052_chain_1_1", "Companion 참가 공격 완료"),
            ("hanbyul-lee", "2000021_chain_1_1", "마지막 Finisher 타격 완료"),
        ]:
            add("chain-role-" + slug, 10, d9_ref + ":구현/Find Weakness", slug, timing,
                raw, "partial", "engine", "C7.1 is_break_active + 요청별 damage_rate",
                "아군 2턴, 활성 Break 대상 +50%를 연결한 7종의 정량 공격에 적용; 미연결 아군 및 다른 피해 종류 보류",
                "실제 활성 Break 진입 전·후, 체인 참가 위치와 피해 대상별 차이",
                "공통 장비·아군 상태에서 모든 적용 대상의 피해율을 조건부 공급하는 계약 및 중첩 관측")
        for slug, raw in [("dahlia", "2000068_chain_1_1"), ("epsilon", "2000070_chain_1_1")]:
            add("chain-role-" + slug, 10, d9_ref + ":보류/달리아·엡실론", slug, "Starter 상태 부여",
                raw, "open", "source_conflict", "C7.1 조회 가능 / 원본 시작과 공개 공격 후 충돌",
                "다른 체인 역할로 받은 상태의 정량 소비만 지원. 자신의 부여 시점은 미구현",
                "첫 참가자 본인 타격과 첫 후속 참가 타격의 활성 Break 피해를 각각 비교")
        add("talisman-rogues-charm", 10, d9_ref + ":보류/도적", "talisman-rogues-charm", "6★ +10",
            "BID_OOPART_CP_6_03_lv10", "open", "engine", "C7.1 조회 가능 / 공통 장비 피해율 미지원",
            "활성 Break 대상 +10%를 기존 공식 피해율에 전달할 장비 계약이 필요. 치명 CP 별개",
            "활성 Break 전·후와 미장착/6★ +9/+10의 실제 공식 피해 비교")
        for key, name, amount in [
            ("talisman-tacticians-charm", "전술가", "AP 10/15/20/30"),
            ("talisman-sages-advantage", "현자", "CP 5/7/10"),
        ]:
            add(key, 10, d9_ref + ":보류/" + name, name, "상성 자원 지급", "", "open", "engine",
                "C7.3 공식 피해 사건 조회 / SKILL_START 및 정산 단위 미확정",
                amount + " 원본 보존, 타격 후/대상마다 지급하지 않음",
                "자연 및 강제 우위, 광역 혼합, 자동 행동의 실제 지급량과 스킬 시작 경계")

    # D11.1 preserves the unobserved multi-contact recipient and targeting policy.
    d111_ref = "../../../../docs/OUTERPLANE_D111_MARKED.md"
    if (directory / d111_ref).is_file():
        for slug, raw in [
            ("lily", "2000011_chain_1_1"), ("mero", "2000040_chain_1_1"),
            ("monad-iota", "2000111_chain_1_1"), ("pesketh", "2000041_chain_1_1"),
            ("tamara", "2000060_chain_1_1"),
        ]:
            add("chain-role-" + slug, 12, d111_ref + ":체인 역할", slug, "Companion 2턴 표식",
                raw, "partial", "observation", "C8.1 선택 DSL / 기존 marked 피해 단계",
                "유일한 생존·실접촉 대상에서만 부여; 요타 체인 및 페스케트 선택 S1만 소비",
                "생존/복수/면역 조건과 실제 표적·피해·WG·반응의 귀속 비교",
                "다중 접촉의 부여 수신자, 복수 표식 우선순위 및 전체 적용 행동을 실측")

    d113_ref = "../../../../docs/OUTERPLANE_D113_FIND_WEAKNESS.md"
    if (directory / d113_ref).is_file():
        for slug, raw, timing in [
            ("dianne", "2000074_chain_1_1", "첫 참가 공격 완료"),
            ("viella", "2000108_chain_1_1", "첫 참가 공격 완료"),
            ("eternal", "2000043_chain_1_1", "Companion 참가 공격 완료"),
            ("sigma", "2000052_chain_1_1", "Companion 참가 공격 완료"),
            ("hanbyul-lee", "2000021_chain_1_1", "마지막 Finisher 타격 완료"),
        ]:
            add("chain-role-" + slug, 13, d113_ref + ":공통 피해율", slug, timing,
                raw, "resolved", "none", "C8.3 공통 상태 damage_rate_modifier + C7.1 is_break_active",
                "정상 역할이 부여한 상태를 모든 보유자의 정수 피해에 적용. 부여 경계 유지",
                "실제 상태 수신자·활성 Break·회복, 기존 7종과 신규 수신자의 피해, 중복 방지")

    d30_ref = "../../../../docs/OUTERPLANE_D30_PUBLIC_EVIDENCE.md"
    if (directory / d30_ref).is_file():
        # Keep historical states/causes and inputs; attach narrower, versioned evidence.
        reviews = {
            "chain-clip-alice": "802 2005 클립 확인; 2006 반복 이벤트와 6/12타 판정은 미확인",
            "chain-clip-lily": "802 1105 전체 클립 확인; 1106 클립과 변형 선택 미확인",
            "chain-clip-lisha": "802 505/506의 타격 행 확인, 대응 실행 클립 미확인",
            "chain-clip-core-fusion-lisha": "802 556 지상 클립 확인; 555 공중 클립 및 선택 미확인",
            "chain-clip-demiurge-saeran": "802 12905/12906 기존 클립 유지; 13005/13006 정량 행 누락",
            "lisha-s2-clip": "802 B0/B1/B2 hit 2만 확인; 별개 521 B3 클립 재사용하지 않음",
            "cf-lisha-b3-policy": "802 571 ALL과 2700005_2_2 단일 조건 공존; 치피 상태 B3 우선순위 관측 필요",
            "cf-snow-s2-cooldown-source": "702/801/802 Lv4 cool 5, startCool 3; 공개 강화 Lv3 CT 감소와 교차 비교, DSL 유지",
            "saeran-s3-cooldown-version": "702/801/802 모두 6/6/6/5/5, 공식 조정과의 차이를 실측할 때까지 DSL 유지",
            "chain-role-dahlia": "802 CHAIN_STARTER_START와 공개 공격 후 설명 충돌; 첫 타격 및 후속 타격 대조",
            "chain-role-epsilon": "802 CHAIN_STARTER_START와 공개 공격 후 설명 충돌; 첫 타격 및 후속 타격 대조",
            "brush-enemy-curve": "802 기본 100‰ 확인; 적 1~4명 실제 곡선 미확인; +10 관통은 별개",
            "ee-rank-stages": "D13 유지. D30 융합 리샤 2700005 마법형 타 아군 +500‰ 추가; 나머지 장비 경계 미확인",
        }
        for key, resolution in reviews.items():
            e = entries[key]
            target, scope, status, cause, contract, dependencies, _, verification = e.fields
            ids = "BID_CEQUIP_2700005 / 2710005" if key == "ee-rank-stages" else ""
            if key == "ee-rank-stages":
                verification += "; CoreFusionLishaTests: 미장착/브러시/기본/+10/별칭 및 동시 입력"
            add(key, 30, d30_ref + ":" + key, target, scope, ids, status, cause, contract,
                resolution, verification, dependencies)

    current_ref = "../../../../docs/OUTERPLANE_D7_FOLLOWUP.md"
    if (directory / current_ref).is_file():
        # Reclassify existing rows, without creating a second blocker inventory.
        reviews = {
            "santa-turn-damage-cap": (
                "open", "observation", "C18 turn_budget / 실게임 묶음 경계 미확정",
                "공식 45%·협공/추가타 포함·지속 피해 제외; C18 예산을 적용하고 DoT 틱·상태이상 폭발은 상한과 예산 차감에서 제외하는 모델 채택",
                "실드·DoT/폭발·반응 및 일반/추가 턴 리셋 대조", "#346 산타 상한 관측"),
            "dot-chain-damage-cap": (
                "open", "observation", "C18 turn_budget / 피해 종류별 제한·소비 분리",
                "일반 DoT·폭발·추가/분담 피해가 실제로 같은 예산을 쓰는지 미확인",
                "공식/실측으로 제한 피해와 소비 피해를 따로 구분", "합산 범위 확인"),
            "summer-ember-defender-cap": (
                "open", "observation", "C18 turn_budget / S2 스킬 레벨·방어형 인원 조건 별도",
                "협공·추가타를 포함한 단독 방어형 상한 원문; 단일 턴 정책 미적용",
                "Lv.1/3/5 및 동료 방어형 생존 변화·실드·리셋을 대조", "적용 시점과 리셋 실측"),
            "ap-normal-nonranger": (
                "resolved", "none", "C19 class-ap-gv1.11.801 / 선택 공급",
                "+5: 동일 조건에서 일반·추가 턴 시작. 자동 행동은 턴이 아님.",
                "OuterplaneD5Tests: 클래스 별칭 및 산타 B3→추가 턴", "-"),
            "ap-normal-ranger": (
                "resolved", "none", "C19 class-ap-gv1.11.801 / 선택 공급",
                "+20: 동일 조건에서 일반·추가 턴 시작. 비속도형 지급과 중복하지 않음.",
                "OuterplaneD5Tests: 클래스 별칭 및 아메 S3→추가 턴 버스트", "-"),
            "ap-attacker": (
                "partial", "observation", "C19 class-ap-gv1.11.801 / action_finished",
                "등록 3슬롯 선택 B0의 +20은 추가 턴에도 적용. 버스트·자동은 이 규칙에서 제외.",
                "OuterplaneD5Tests: 일반 델타 선택 및 산타 B3→추가 턴 선택", "B1–B3·자동·특수 모드 실측"),
            "cp-isolated": (
                "partial", "observation", "C19/D32 관측 PvE 프로필",
                "고립 속성·전원 생존·일반 턴 시작 +4만. 추가 턴 AP와 분리.",
                "OuterplaneD5Tests: 산타 한 일반 턴/한 추가 턴에도 +4 한 번", "다른 편성·턴·모드 실측"),
            "cp-same-team": (
                "open", "observation", "C19 turn_ended 및 same_element로 가설 표현 가능",
                "턴 종료 +4/+6/+7/+8은 합성 가설. 관측 PvE +4 또는 PvP 기본 규칙으로 채택하지 않음.",
                "C19 합성 1–4명 및 CP 상한 0 대조", "사망/생존·추가 턴·모드 실측"),
            "talisman-rogues-charm": (
                "resolved", "none", "C8.3 damage_rate_modifier / C19 활성 Break",
                "착용자 정량 +100‰는 WG 0 직후가 아니라 종료 정산 후 Break에만 적용; 회복 즉시 종료.",
                "OuterplaneD5Tests / OuterplaneD6RoleTests / OuterplaneTalismanTests", "-"),
            "ee-rank-stages": (
                "partial", "content", "C8.5 equipment_family / D38 장착 특수장비·스킬 재조립",
                "D30 마법형 타 아군 +500‰ 보존. 지원 랭크는 현재 Import 입출력과 정적/전투 효과를 함께 갱신.",
                "CoreFusionLishaTests와 SpecLoadoutTests: canonical/별칭·스킬·특수장비 witness",
                "미등록 단계·융합 단계 효과·실제 조립/장비 전투 경계 관측"),
        }
        for key, (status, cause, contract, resolution, verification, remaining) in reviews.items():
            target, scope, *_ = entries[key].fields
            add(key, 38, current_ref + ":C18·C19·D38 재검수", target, scope, "", status,
                cause, contract, resolution, verification, remaining)

        reaction_review = "#554 아카리·벨 반응 억제 재검수"
        if reaction_review in (directory / current_ref).read_text(encoding="utf-8"):
            for key, contract, resolution, verification, remaining in [
                ("akari-reaction-chance", "대상별 chance / with_damage_policy (#537)",
                 "S3 Lv.1–4는 적별 80% 추첨을 다단 타격에 공유; Lv.5는 확정 억제",
                 "ProtectedContentTests: 두 대상의 성공·실패, 다단 타격 및 Lv.1–5 합성 회귀",
                 "실게임 대상별 추첨과 다단 타격 적용 경계 관측"),
                ("bell-nonattack-suppression", "자동 비공격 행동 suppress_responses (#537)",
                 "Lv.5 자동 S2의 반격·복수·신속 대응만 억제; 선행 S1/S3 및 일반 반응은 유지",
                 "ProtectedContentTests: 선행 S1/S3와 자동 S2, Lv.1–4 및 Lv.5 합성 회귀",
                 "실게임 비공격 반응 분류와 자동 S2·선행 공격 사건 경계 관측"),
            ]:
                target, scope, *_ = entries[key].fields
                add(key, 39, current_ref + ":" + reaction_review, target, scope, "",
                    "partial", "observation", contract, resolution, verification, remaining)

    # Update the current judgment separately from the historical audit locator.
    buff_transfer = entries["buff-transfer-scope"]
    target, scope, *_ = buff_transfer.fields
    buff_transfer.fields = (
        target, scope, "partial", "observation", "steal_all_buffs (#521) / 콘텐츠 연결 (#522) / transfer (#569)",
        "실게임의 동일 ID 중복·이전 충돌·강탈 판정 단위 확인",
        "적격 강화 전체 강탈 및 에델바이스 S3·여름 레지나 S2 연결; 도미네 S1/S3 아군 재분배 #569 지원",
        "Native/WASM 전체 강탈 동치 (#521), 두 스킬의 타이밍·저항 회귀 (#522), GnosisDomineGv801Tests (#569)",
    )

    # Reconcile merged implementations separately from still-open observation questions.
    current_reviews = {
        "santa-turn-damage-cap": (
            "C18 shared turn_budget (#534)", "실게임 실드·추가 턴 리셋 및 절삭",
            "45% 상한 실행: S3→자동 S1, 프리미네 협공, 만다라 동일 예산; DoT/상태 폭발 별도",
            "SantaSweetheartLunaTests: tenGiftHolidayAndAutomaticCannonShareTheBudget, primineAssistFillsTheBudgetAndMandalaUsesTheSameRemainder, periodicTicksAndDetonationsDoNotConsumeDamageBudget"),
        "summer-ember-defender-cap": (
            "C18 shared turn_budget (#582)", "실게임 사망 시점·실드 및 추가 턴 경계",
            "단독 생존 방어형의 S2 Lv1–2 65%, Lv3–4 55%, Lv5 45%; 협공·추가타 예산 공유",
            "SummerEmberTests: soleDefenderSharesBudgetWithAssistAndAdditionalDamage, otherDefenderDisablesCapUntilDefeated"),
        "ap-attacker": (
            "C19 class AP / basic assist (#536)", "버스트·기타 자동 행동·실게임 모드별 수급",
            "명시 직업 규칙에서 자기 턴 B0 및 공격형 기본기 협공 AP +20, 별도 AP·상한 유지",
            "OuterplaneD5Tests: onlyOptedInAttackerBasicAssistReceivesClassAp"),
        "talisman-tacticians-charm": (
            "유효 상성 / 첫 공격 대상 단일 시작 지급 (#538)", "혼합 광역·자동 및 실게임 지급 경계 #359",
            "자연/강제 우위에서 장착자 AP 10/15/20, 6성 +10 30으로 교체. 행동당 한 번",
            "MidnightRushSkadiTests: tacticiansCharmPaysOnceAtSkadisAttackStart"),
        "talisman-sages-advantage": (
            "유효 상성 / 첫 공격 대상 단일 시작 지급 (#599)", "혼합 광역·자동 및 실게임 지급 경계 #359",
            "자연/강제 우위에서 팀 CP 5/7/10, 상한 및 기존 +10 광역 WG 유지",
            "OuterplaneTalismanTests: sagePaysOnceForResolvedSingleTargetAdvantage"),
        "talisman-team-option": (
            "개인 표시 / 팀 전투 스탯 투영 (#604)", "실게임 생존 공급자 선택·최대 HP 재정산",
            "GV802 9종 팀 옵션: 생존 제공자의 스탯별 최대값·사망/부활 재계산. Import와 후보 재조립 지원",
            "ImportTests: TeamTalismanPreservesPersonalBattleStatsAndResolvesPublicOption; OuterplaneTalismanTests: teamTalismanUsesLargestLivingProviderAndUpdatesForRevival"),
        "dot-chain-damage-cap": (
            "C18 shared turn_budget (#534, #582) / 시치후샤 별도 종류 상한 (#637)", "실게임 피해 종류/스킬별 정산 및 실드 앞뒤 경계",
            "산타·엠버의 DoT 틱·폭발은 공유 예산 밖; 시치후샤 비체인 고정 피해·저주 틱 상한은 별도",
            "SantaSweetheartLunaTests: periodicTicksAndDetonationsDoNotConsumeDamageBudget; #637 집중 회귀"),
    }
    for slug in ("lily", "mero", "monad-iota", "pesketh", "tamara"):
        current_reviews["chain-role-" + slug] = (
            "공통 수신자 일반 피해 1150‰ (#634)", "복수 접촉 부여 대상과 팀 표식 교체 순서 #363",
            "유일한 생존·실접촉 부여는 유지. 보유자에 대한 모든 일반 공격에 한 번 적용, 대상 강제 없음",
            "OuterplaneD6RoleTests: markedCompanionRequiresAnUnambiguousLiveContactAndAppliesAfterAttack, markedPeskethAssistUsesTheReceiverMultiplier")
    for key, (contract, remaining, resolution, verification) in current_reviews.items():
        entry = entries[key]
        target, scope, *_ = entry.fields
        entry.fields = (target, scope, "partial", "observation", contract, remaining, resolution, verification)

    # GV903 exposes both Polar Night chain clips; keep the older audit sources
    # and distinguish model quantification from actual combat observations.
    add("chain-clip-demiurge-luna", 100, "demiurge-luna.md:GV903 극야 S1 및 체인 클립 (#751)",
        "demiurge-luna", "백야/극야 체인 클립", "12005/12006", "partial", "observation",
        "C6 confirmed form clip", "백야 2타/극야 4타 정량화; 실제 타격 및 난수 경계 미관측",
        "OuterplaneD6LunaTests: 양 형태 Lv1–5, 복수 대상, HP/WG/AP", "OPB-chain-hit-selection")

    rows = []
    for key, e in sorted(entries.items()):
        target, scope, s, cause, c, dependencies, need, verify = e.fields
        if key.startswith("chain-role-") and key[11:] in FIND and e.priority < 10:
            c, dependencies = ("C4 per-target damage / active Break query",
                               "기존 브레이크 전이·잔여 수명과 독립된 읽기 조건")
        elif key.startswith("chain-role-") and key[11:] in MARKED and e.priority < 12:
            c, dependencies = ("C4 target policy + damage policy", "Marked 실제 대상 선택·동률·반응 우선순위 실측")
        elif key == "chain-role-anarky" and e.priority < 10:
            c, dependencies = ("C3/C6 effect targeting / current Ultimate", "장착/형태 변경 시 실제 궁극기 슬롯의 해석")
        elif key in ENGINE_DEPENDENCIES and e.priority < 9:
            c, dependencies = ENGINE_DEPENDENCIES[key]
        elif key.startswith("chain-clip-") and s!="resolved":
            dependencies = "OPB-chain-hit-selection"
        if key == "chain-clip-kuro":
            need = "쿠로 7905/06/07 클립은 알려져 있으나 ST_GET_GOLD_RATE 연동 피해를 임의 생략할 수 없음"
        source = " | ".join(sorted(e.sources))
        rows.append((f"OPB-{key}", target, scope, " | ".join(sorted(e.ids)), s,
                     cause, c, dependencies, need, verify, len(e.sources), source))
    return rows

def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--root", type=Path, default=Path(__file__).resolve().parents[1])
    parser.add_argument("--check", action="store_true", help="Validate the committed CSV instead of overwriting it.")
    args = parser.parse_args()
    directory = args.root / OBSERVATIONS
    rows = ledger(directory)
    out = io.StringIO(newline="")
    writer = csv.writer(out, lineterminator="\n")
    writer.writerow(COLUMNS)
    writer.writerows(rows)
    target = directory / REGISTRY
    data = out.getvalue().encode()
    if args.check:
        if not target.is_file() or target.read_bytes() != data:
            raise SystemExit(f"Registry differs: regenerate {target}")
    else:
        target.write_bytes(data)
    print(json.dumps({"source_occurrences":sum(x[10] for x in rows), "blockers":len(rows),
                      "deduplicated_occurrences":sum(x[10] for x in rows)-len(rows),
                      "status":dict(Counter(x[4] for x in rows)),
                      "unresolved_causes":dict(Counter(x[5] for x in rows if x[4]!="resolved"))},
                     ensure_ascii=False, sort_keys=True))

if __name__ == "__main__":
    main()
