#!/usr/bin/env python3
"""Compare pinned OUTERPLANE raw scope and notable DamagePolicy evidence with unit DSL.

Does not treat an absent source entry as a negative observation, nor a static
comparison as runtime verification. Run against the frozen base and fixed files.
Explicit slots supply the primary join; ambiguous optional skills stay visible.
The report composes static scope and lists possible qualified overlays without
claiming that every guard was true. Runtime test evidence is provided separately
through optional JSON annotations; unannotated scope agreements are not called
complete. In the side-by-side report, '=' means the field was unchanged.
Raw source revision: https://github.com/Sevih/outerpedia/tree/44ddcafa295d97314524c1616aa380a490c68da6/data/generated
"""
import argparse
from collections import Counter, defaultdict
import csv
import json
from pathlib import Path
import re

PINNED = "44ddcafa295d97314524c1616aa380a490c68da6"
ENEMY_TEAMS = {"ENEMY", "ENEMY_TEAM", "ENEMY_ALL"}
CHAIN = {"SKT_STRIKE_AERIAL", "SKT_STRIKE_GROUND", "SKT_STRIKE_FINISH"}
ASSIST = {"SKT_BACKUP_AERIAL", "SKT_BACKUP_GROUND"}
ATTACK_NODES = {"integer_damage", "scaled_damage", "attack_contact", "attack_damage", "damage", "additional_damage", "true_damage"}
POLICY_NODES = {"damage_policy", "damage_policy_patch", "with_damage_policy",
                "prevents_enemy_responses", "prevent_counter", "prevent_responses",
                "pierce_rate", "attack_element_advantage", "force_element_advantage"}
SOURCE_TYPES = {"BT_SEAL_COUNTER", "BT_SEALED_RESURRECTION", "BT_SKILL_RANGE_SINGLE", "BT_SKILL_RANGE_ALL"}
TOKEN = re.compile(r';[^\n]*|"(?:[^"\\]|\\.)*"|[()]|[^\s();"]+')

def sexp(source):
    stack = [[]]
    for tok in TOKEN.findall(source):
        if tok.startswith(";"):
            continue
        if tok == "(":
            node = []
            stack[-1].append(node)
            stack.append(node)
        elif tok == ")":
            if len(stack) == 1:
                raise ValueError("Unbalanced close")
            stack.pop()
        else:
            stack[-1].append(tok)
    if len(stack) != 1:
        raise ValueError("Unbalanced open")
    return stack[0]

def key(node):
    return node[0] if isinstance(node, list) and node and isinstance(node[0], str) else ""

def form(node):
    return "(" + " ".join(form(x) for x in node) + ")" if isinstance(node, list) else node

def children(node, wanted):
    return [x for x in node if key(x) == wanted]

def pick(node, wanted):
    return next(iter(children(node, wanted)), None)

def walk(node):
    if isinstance(node, list):
        yield node
        for x in node:
            yield from walk(x)

def actions(steps):
    return sorted({key(x) for node in steps for x in walk(node) if key(x) in ATTACK_NODES})

def compact_fields(steps):
    values = []
    for step in steps:
        if key(step) in {"damage_policy", "damage_policy_patch"}:
            values.append(form(step))
        elif key(step) in {"prevents_enemy_responses", "prevent_counter", "prevent_responses"}:
            values.append(form(step))
    return values

def request_fields(steps):
    values = []
    for step in steps:
        for x in walk(step):
            if x is step:
                continue
            if key(x) == "with_damage_policy":
                values.append(form(x[:-1]))
            elif key(x) in POLICY_NODES - {"damage_policy", "damage_policy_patch", "with_damage_policy"}:
                values.append(form(x))
            elif key(x) == "attack_contact":
                values.extend(str(i) for i in x[1:] if i in ["prevent_counter", "prevent_responses"])
    return sorted(set(values))

def slug_name(s):
    return re.sub(r"[^\w]+", "", s.casefold())

def name_matches(node, source):
    name = pick(node, "display_name")
    if not name:
        return False
    shown = slug_name(" ".join(name[1:]))
    return shown in {slug_name(s) for s in source.values() if s}

def groups(stages):
    # Compact adjacent levels with exact same auditable policy and attack encoding.
    ret = []
    for n, v in stages:
        if ret and ret[-1][2] == v and ret[-1][1] + 1 == n:
            ret[-1] = (ret[-1][0], n, v)
        else:
            ret.append((n, n, v))
    return ret

def stage_range(start, end):
    return str(start) if start == end else f"{start}-{end}"

def buf_compact(r):
    return "/".join(str(r[k]) for k in ("type", "stat", "applyingType", "value", "targetType", "createType", "removeType",
                                         "callerSkillType", "conditionType", "conditionValue", "createRate") if k in r)

def relevant(r):
    return r["type"] in SOURCE_TYPES or r.get("stat") == "ST_PIERCE_POWER_RATE" or (
        r.get("stat") == "ST_DEF" and abs(r.get("value", 0)) >= 9999
    )

def last_level(levels, number):
    return next((row for row in reversed(levels) if row["level"] <= number), None)

def scope_now(steps):
    scope = "single"
    conditional = set()
    for step in steps:
        if key(step) == "damage_policy":
            scope = step[1]
            conditional.clear()
        elif key(step) == "damage_policy_patch":
            scopes = children(step, "scope")
            if not scopes:
                continue
            if pick(step, "when"):
                conditional.update(x[1] for x in scopes)
            else:
                scope = scopes[-1][1]
                conditional.clear()
    return scope if not conditional or conditional == {scope} else "dynamic:" + "/".join(sorted(conditional | {scope}))

def simulate(skill, level, burst, unlocks=()):
    if skill is None:
        return [], [], []
    policies = [x for x in skill if key(x) in POLICY_NODES]
    attack = {x[1]:x for x in children(skill, "effect")}
    changes = [row[2:] for row in children(skill, "level") if int(row[1]) <= level]
    changes += unlocks
    changes += [row[4:] for row in children(skill, "burst") if int(row[1]) <= burst]
    for row in changes:
        for x in row:
            if key(x) == "damage_policy":
                policies = [p for p in policies if key(p) != "damage_policy_patch"]
            if key(x) in POLICY_NODES:
                policies.append(x)
            if key(x) == "effect":
                attack[x[1]] = x
            if key(x) == "disable":
                attack.pop(x[1], None)
    return policies, list(attack.values()), changes

def describe_unlocks(unit, dsl_id):
    out = []
    if not dsl_id:
        return out
    for node in children(unit, "unlock"):
        if len(node) < 4 or node[2] != dsl_id:
            continue
        relevant = request_fields(node[3:]) + compact_fields(node[3:])
        # An unlock's effect can change selection or cause an additional action,
        # even if the old DSL didn't name its affected damage-policy boundary.
        select = [form(x) for x in node[3:] if key(x) == "input_targets"]
        auto = {key(x) for step in node[3:] for x in walk(step)} & {"additional_attack", "follow_up", "use_skill", "assist"}
        if relevant or select or auto:
            out.append(form(node[1]) + ":" + ";".join(relevant + select + sorted(auto)))
    return out

def grouped_reaction_bindings(unit, statuses):
    labels = defaultdict(set)
    self_basic = next((x[1] for x in children(unit, "skill") if pick(x, "slot") == ["slot", "1"]), None)
    assist = pick(unit,"assist_skill")
    if assist:
        labels[assist[1]].add("dedicated assist")
    else:
        labels[self_basic].add("fallback assist/basic")
    def scan(node, label):
        for x in walk(node):
            if key(x) in {"follow_up", "use_skill"} and len(x)>1 and isinstance(x[1],str):
                labels[x[1]].add(key(x) + ":" + label)
            if key(x) == "counter_basic":
                labels[self_basic].add("counter_basic:" + label)
    for node in unit:
        if not isinstance(node,list):
            continue
        scan(node, ":".join(str(x) for x in node[:2] if isinstance(x,str)))
    refs = {x[1] for x in walk(unit) if key(x) == "apply" and len(x)==2 and isinstance(x[1],str)}
    for status in sorted(refs & statuses.keys()):
        scan(statuses[status], "status:" + status)
    return labels

def conditional_scopes(unit, skill, lo, hi, burst):
    if not skill:
        return ""
    verdicts = []
    for declaration in children(unit, "unlock"):
        if declaration[2] != skill[1]:
            continue
        gate = declaration[1]
        fields = declaration[3:]
        if not compact_fields(fields):
            continue
        for n in {lo,hi}:
            policies, _, _ = simulate(skill,n,burst,[fields])
            verdicts.append(form(gate)+":"+scope_now(policies))
    return ";".join(sorted(set(verdicts)))

def penetration_sources(nodes,statuses):
    seen = set()
    for node in nodes:
        for x in walk(node):
            if key(x) in {"apply","apply_for","apply_with_duration"} and len(x)>1 and isinstance(x[1],str):
                status = statuses.get(x[1])
                if status:
                    mods = [form(m) for m in walk(status) if key(m) == "modifier" and m[1] == "penetration"]
                    if mods:
                        seen.add(("granted status",x[1],";".join(mods)))
            elif key(x) == "penetration" and len(x)>1:
                seen.add(("participating DSL penetration",form(x),""))
    return [" ".join(s).strip() for s in sorted(seen)]

def read(directory, name):
    return json.loads((directory / (name + ".json")).read_text(encoding="utf8"))

def audit(raw_dir, unit_dir, status_dir=None):
    chars = read(raw_dir, "characters")
    linked = read(raw_dir, "characters-slug-to-id")
    skills = read(raw_dir, "skills")
    base = read(raw_dir, "damage_characters")
    buffs = read(raw_dir, "damage_buffs")
    ee = read(raw_dir, "equipment_ee")
    gear = read(raw_dir, "equipment-passives")
    assert base["resVersion"] == buffs["resVersion"] == read(raw_dir,"game-version")["resVersion"] == "1.11.801"
    slugs = set(linked)
    assert slugs == {p.stem for p in unit_dir.glob("*.battle")}, (slugs ^ {p.stem for p in unit_dir.glob("*.battle")})
    assert len(slugs) == 132
    effect_index = {i:r for i,r in buffs["buffs"].items() if any(map(relevant, r))}
    raw_skill = base["skills"]
    status_dir = status_dir or unit_dir.parent / "statuses"
    statuses = {}
    for f in status_dir.glob("*.battle"):
        for st in sexp(f.read_text(encoding="utf8")):
            if key(st) == "status":
                statuses[st[1]] = st
    rows, counts = [], Counter()
    for slug in sorted(linked):
        char_id = linked[slug]
        char = chars[char_id]
        unitfile = unit_dir / (slug + ".battle")
        unit, = [x for x in sexp(unitfile.read_text(encoding="utf8")) if key(x) == "unit"]
        dsls = children(unit, "skill")
        action_refs = grouped_reaction_bindings(unit, statuses)
        slots = {int(v[1]):node for node in dsls if (v:=pick(node,"slot"))}
        assert set(slots) == {1,2,3}, (slug,slots.keys())
        raw_slots = {row["slot"]:row["id"] for row in base["characters"][char_id]["skills"]}
        burst_bases = [i for i in range(1,4) if skills[raw_slots[i]].get("burstAP") or children(slots[i],"burst")]
        assist = pick(unit,"assist_skill")
        known = {node[1]:node for node in dsls}
        chain = known.get("chain-strike")
        assert chain is not None
        mapped = set()
        ee_row = ee.get(char.get("ee"), {})
        ee_ids = {}
        for part in ee_row.get("passives", []):
            bb = gear.get(part["id"],{}).get("buff","")
            for i in bb.split(","):
                if i in effect_index:
                    ee_ids[i] = f"equipment+{part['level'] if part['level'] > 1 else 0}"
        growth_ids = {
            i:"transcendence buff id"
            for i in effect_index if char_id in i and "trancendent" in i.lower()
        }
        # Generic shared transcendence effect assignment cannot be inferred by
        # the BuffTemplet key alone; persist actually declared DSL overlays below.
        char_skills = sorted(set(raw_slots.values()) | set(char["skills"]), key=lambda x:(len(x),x))
        # Some buffs are attached to a unit's raw passive row and have an
        # explicit caller whitelist. Preserve that link as overlay *evidence*,
        # not a claim that every listed instance satisfies the activation gate.
        skills_to_effects = {}
        for source_id in char_skills:
            data = raw_skill.get(source_id,{})
            direct = {i for l in data.get("levels",[]) for i in l.get("buffIds",[])} & effect_index.keys()
            public = {x["buff"] for x in skills.get(source_id,{}).get("effects",[]) if "buff" in x} & effect_index.keys()
            skills_to_effects[source_id] = direct | public
        passive_refs = {}
        for slot, source_id in raw_slots.items():
            if slot > 3 and "PASSIVE" in raw_skill.get(source_id,{}).get("type",""):
                for i in skills_to_effects[source_id]:
                    passive_refs[i] = "raw passive "+source_id
        for raw_id in char_skills:
            source = raw_skill.get(raw_id, {})
            public = skills.get(raw_id, {})
            typ = source.get("type", "SKT_"+public.get("type","unknown").upper())
            scope = source.get("rangeType", public.get("range","unknown").upper())
            team = source.get("targetTeamType", public.get("target","unknown").upper())
            slot = next((i for i,v in raw_slots.items() if v == raw_id), None)
            burst = int(typ[-1]) if typ in {"SKT_BURST_1", "SKT_BURST_2", "SKT_BURST_3"} else 0
            mapping = "unmapped"
            target = None
            if slug == "demiurge-luna" and raw_id in {"12001", "12002", "12003", "12019", "12020", "12021"}:
                # A documented source-form alias, not a display-name match.
                form_slots = {"12001":1, "12002":2, "12003":3, "12019":1, "12020":1, "12021":1}
                target = slots[form_slots[raw_id]]; mapping = "raw Polar Night form shares DSL action"
            elif slot in slots:
                target = slots[slot]; mapping = "raw active slot"
            elif burst and len(burst_bases) == 1 and raw_id in raw_slots.values():
                target = slots[burst_bases[0]]; mapping = "single declared burst base"
            elif typ in CHAIN and raw_id in raw_slots.values():
                target = chain; mapping = "chain raw role/clip collapsed to common DSL"
            elif typ in ASSIST and raw_id in raw_slots.values():
                target = known[assist[1]] if assist else slots[1]
                mapping = "shared assist DSL; position-independent model" if assist else "S1 assist fallback; not an exact source join"
            else:
                matching = [x for x in dsls if name_matches(x, public.get("name",{}))]
                if len(matching)==1:
                    target = matching[0]; mapping = "normalized display name only"
            if target:
                mapped.add(target[1])
            exact_refs = skills_to_effects[raw_id]
            def may_apply(i):
                return any(typ in r.get("callerSkillType","").split(",") or r.get("callerSkillType") == "SKT_ALL" for r in effect_index[i])
            matching_ees = {i for i in ee_ids if may_apply(i)}
            matching_growth = {i for i in growth_ids if may_apply(i)}
            matching_passives = {i for i in passive_refs if may_apply(i)}
            matching_base = {
                i for i in skills_to_effects[raw_slots[burst_bases[0]]] if may_apply(i)
            } if burst and len(burst_bases)==1 else set()
            levels = sorted(source.get("levels",[]) or public.get("levels",[]) or [{"level":1}],key=lambda x:x["level"])
            variants = tuple((v["key"],v.get("trigger","unknown")) for v in source.get("variants",[]))
            team_parts = {part.strip() for part in team.split(",")}
            off = public.get("offensive") is True and bool(team_parts) and team_parts <= ENEMY_TEAMS
            per_level = []
            for l in levels:
                n = l["level"]
                direct = []
                actual_refs = (set(l.get("buffIds",[])) if "buffIds" in l else exact_refs) & exact_refs
                for i in sorted(actual_refs | matching_ees | matching_growth | matching_passives | matching_base):
                    r = last_level(effect_index[i], n)
                    if r and relevant(r):
                        how = ("skill ref" if i in actual_refs else
                               ee_ids.get(i) or growth_ids.get(i) or passive_refs.get(i) or "explicit burst caller on base")
                        direct.append(i + "[" + how + "]:" + buf_compact(r))
                policy, atk, _ = simulate(target,n,burst)
                base_scope = scope_now(policy) if target else "unmapped"
                attack_nodes = actions(atk)
                patches = compact_fields(policy)
                request = request_fields(atk) + penetration_sources(atk,statuses)
                scoped = [i for i in actual_refs if any(r["type"] in {"BT_SKILL_RANGE_ALL", "BT_SKILL_RANGE_SINGLE"} for r in effect_index[i])]
                compare = "not attack-policy evidence"
                if off and target and "not an exact" not in mapping and "name only" not in mapping:
                    wanted = "area" if scope == "ALL" else "single" if scope == "SINGLE" else ""
                    if scoped or base_scope.startswith("dynamic:"):
                        compare = "dynamic guard review"
                    elif not wanted:
                        compare = "range outside explicit single/all review"
                    elif not attack_nodes:
                        compare = "attack missing or external review"
                    elif wanted != base_scope:
                        compare = "base scope mismatch candidate"
                    else:
                        compare = "base scope agrees (static only)"
                elif off:
                    compare = "source attack/automatic mapping not proven"
                counts["raw_skill_levels"] += 1
                per_level.append((n, (direct,base_scope,attack_nodes,patches,request,compare)))
            counts["raw_slot_rows" if slot else "noncanonical_source_skill_rows"] += 1
            counts["source_clip_count"] += len(variants)
            for lo,hi,(direct,base_scope,attack_nodes,patches,request,compare) in groups(per_level):
                counts[compare]+=1
                unlock = describe_unlocks(unit, target[1] if target else None)
                rows.append(dict(character_id=char_id,name_ko=char["name"]["kr"],name_en=char["name"]["en"],unit=slug,
                                 original_skill=raw_id,raw_type=typ,raw_slot=slot or "",level=stage_range(lo,hi),
                                 original_clip_variants=";".join(f"{v}:{trigger}" for v,trigger in variants),
                                 raw_target=team,raw_range=scope,raw_offensive=public.get("offensive","unknown"),
                                 source_policy_refs=";".join(direct),
                                 dsl_skill=target[1] if target else "",dsl_mapping=mapping,dsl_action_scope=base_scope,
                                 dsl_attack_ops=";".join(attack_nodes),dsl_action_policy=";".join(patches),
                                 dsl_request_policy=";".join(request),dsl_unlock_policy=";".join(unlock),
                                 dsl_unlock_trace_scope=conditional_scopes(unit,target,lo,hi,burst),
                                 dsl_automatic_bindings=";".join(sorted(action_refs[target[1]])) if target else "",
                                 review=compare,evidence="pinned raw + static DSL; runtime not established",
                                 source="damage/characters.json:"+raw_id if source else "skills.json:"+raw_id))
        # Preserve all extra modeled actions not mapped to a known raw slot;
        # broad-grammar scans shouldn't silently hide an automatic action.
        for target in dsls:
            if target[1] in mapped:
                continue
            policy, atk, _=simulate(target,1,0)
            rows.append(dict(character_id=char_id,name_ko=char["name"]["kr"],name_en=char["name"]["en"],unit=slug,
                             raw_type="unknown",dsl_skill=target[1],dsl_mapping="modeled action without exact source join",
                             dsl_action_scope=scope_now(policy),dsl_attack_ops=";".join(actions(atk)),
                             dsl_action_policy=";".join(compact_fields(policy)),
                             dsl_request_policy=";".join(request_fields(atk)+penetration_sources(atk,statuses)),
                             dsl_unlock_policy=";".join(describe_unlocks(unit,target[1])),
                             dsl_unlock_trace_scope=conditional_scopes(unit,target,1,1,0),
                             dsl_automatic_bindings=";".join(sorted(action_refs[target[1]])),review="unmatched modeled action review",
                             evidence="static DSL only; source ID unknown"))
            counts["unmatched modeled action review"]+=1
    counts["roster"]=len(slugs)
    counts["distinct_original_skill_ids"]=len({row.get("original_skill") for row in rows if row.get("original_skill")})
    counts["distinct_raw_policy_refs"]=len({detail.split("[",1)[0] for row in rows for detail in row.get("source_policy_refs","").split(";") if detail})
    counts["audit_rows"]=len(rows)
    return rows,counts

def intervals(value):
    parts = [int(i) for i in value.split("-") if i]
    return (parts[0], parts[-1]) if parts else (1, 1)

def combine(previous,current,annotations):
    ix = defaultdict(list)
    for r in previous:
        ix[r["unit"],r.get("original_skill",""),r.get("dsl_skill","")].append(r)
    fields = ("dsl_action_scope","dsl_action_policy","dsl_request_policy","dsl_unlock_policy","dsl_unlock_trace_scope")
    for r in current:
        slug, raw, dsl = r["unit"],r.get("original_skill",""),r.get("dsl_skill","")
        lo, hi = intervals(r.get("level",""))
        before = [p for p in ix[slug,raw,dsl] if intervals(p.get("level",""))[0] <= hi and intervals(p.get("level",""))[1] >= lo]
        changed = False
        for f in fields:
            old = list(dict.fromkeys(p.get(f,"") for p in before))
            f_changed = r.get(f,"") not in old
            r["previous_" + f] = " | ".join(old) if f_changed else "="
            changed |= f_changed
        annotation = annotations.get(f"{slug}/{raw}") or annotations.get(f"{slug}/{dsl}") or {}
        r["changed"] = "yes" if changed else "no"
        r["finding"] = annotation.get("finding","")
        r["execution"] = annotation.get("execution","not independently verified")
        r["classification"] = annotation.get("classification","partial" if r.get("dsl_skill") else "unimplemented_or_unmapped")
        r["blocker"] = annotation.get("blocker","")
        if r["review"] == "not attack-policy evidence" and not r.get("source_policy_refs") and not annotation:
            r["classification"] = "not applicable"
    return current

def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("raw", type=Path)
    parser.add_argument("units", type=Path, help="Frozen baseline unit folder")
    parser.add_argument("output", type=Path)
    parser.add_argument("--statuses", type=Path, help="Status folder for binding inventory")
    parser.add_argument("--current", type=Path, help="Final/current unit folder for a side-by-side audit")
    parser.add_argument("--annotations", type=Path, help="Optional JSON evidence by slug/raw-skill or slug/dsl-skill")
    args=parser.parse_args()
    rows, counts=audit(args.raw,args.units,args.statuses)
    if args.current:
        current, counts=audit(args.raw,args.current,args.statuses)
        annotation = json.loads(args.annotations.read_text(encoding="utf8")) if args.annotations else {}
        rows=combine(rows,current,annotation)
        counts["changed_rows"] = sum(r["changed"] == "yes" for r in rows)
        counts["changed_characters"] = len({r["unit"] for r in rows if r["changed"] == "yes"})
        counts["changed_dsl_skills"] = len({(r["unit"],r.get("dsl_skill")) for r in rows if r["changed"] == "yes" and r.get("dsl_skill")})
        counts.update(Counter("completeness_"+r["classification"] for r in rows))
    with args.output.open("w", encoding="utf8", newline="") as f:
        w=csv.DictWriter(f,fieldnames=list(dict.fromkeys(k for r in rows for k in r)),lineterminator="\n")
        w.writeheader(); w.writerows(rows)
    print(json.dumps(counts,ensure_ascii=False,indent=2))

if __name__ == "__main__":
    main()
