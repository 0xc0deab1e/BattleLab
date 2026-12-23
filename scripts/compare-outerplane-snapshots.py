#!/usr/bin/env python3
"""Compare two local, pinned Outerpedia generated-data snapshots and optionally apply reviewed DSL scalars."""
from __future__ import annotations

import argparse
from collections import Counter, defaultdict
import csv
from dataclasses import dataclass
from hashlib import sha256
import json
import math
from pathlib import Path
import re
import sys

ROW_KEYS = {
    "transcend": ("basicStar", "transStar", "characterId"),
    "archive": ("level",), "maxLevelSteps": ("basicStar", "element", "step"),
    "awakening": ("id",), "monad": ("id",), "guildMaxHp": ("level",),
    "titleMaxHp": ("group", "title"), "enchant": ("subType", "level"),
    "breakLimits": ("id",), "singularity": ("subType", "enchantType", "level"),
    "artifacts": ("id",), "trust": ("id",), "personalGift": ("id",),
}
SOURCE = {
    "game-version.json": {"resVersion"},
    "characters.json": None,
    "skills.json": None,
    "damage/characters.json": {"resVersion", "characters", "skills"},
    "damage/buffs.json": {"resVersion", "buffs", "trust", "unresolved"},
    "damage/equipment.json": {"resVersion", "pieces", "optionGroups", "specialGroups",
                              "enchant", "breakLimits", "singularity", "artifacts"},
    "damage/growth.json": {"resVersion", "transcend", "archive", "maxLevelSteps", "awakening",
                          "monad", "guildMaxHp", "titleMaxHp"},
}
# GV902/903 exports the following additional *separate* source tables.
# Do not silently accept arbitrary extra keys or merge alternate forms into the hero index.
EXTENDED_SOURCE = {
    "damage/characters.json": {"forms"},
    "damage/buffs.json": {"groups", "tooltipGroups"},
    "damage/growth.json": {"personalGift"},
}
EXTENSION_TABLES = {"forms", "groups", "tooltipGroups", "personalGift"}

KINDS = {
    "characters": "character", "skills": "skill", "pieces": "equipment",
    "publicCharacters": "character", "publicSkills": "skill",
}
RENDER = {"name", "nickname", "icon", "profile", "voiceActor", "costumes", "appearances",
          "description", "desc", "text", "localizedNames", "recommendedSets"}
REFS = {"skills", "buffIds", "buffId", "dailyGiftBuffId", "mainOptionGroups", "subOptionGroups", "uniqueOptionGroups",
        "setOptionGroups", "breakLimitGroup", "characterId", "baseId", "fusionId", "targetId", "characterLimit"}
BUFF_LINKS = {"buffId", "buffIds", "dailyGiftBuffId"}

class SourceError(ValueError):
    pass

def require(test, where, message):
    if not test:
        raise SourceError(f"{where}: {message}")

def unique(pairs):
    result = {}
    for key, value in pairs:
        require(key not in result, "JSON", f"duplicate key {key}")
        result[key] = value
    return result

def reject_constant(token):
    raise SourceError(f"JSON: invalid numeric value {token}")

def load_json(path):
    try:
        content = path.read_bytes()
        return (json.loads(content, object_pairs_hook=unique, parse_constant=reject_constant),
                sha256(content).hexdigest())
    except (OSError, ValueError) as exc:
        raise SourceError(f"{path}: {exc}") from exc

def object_of(value, where):
    require(isinstance(value, dict), where, "unsupported schema: expected object")
    return value

def rows(value, where, require_data=False):
    require(isinstance(value, list) and (value or not require_data), where, "expected array" +
            (" with data" if require_data else ""))
    return value

def shape(value, mandatory, where):
    require(mandatory <= object_of(value, where).keys(), where,
            f"unsupported schema: missing {', '.join(sorted(mandatory - value.keys()))}")
    return value

def integer(value, where):
    require(type(value) is int, where, "expected integer")
    return value

def raw_id(value, where, numeric=True):
    regex = r"[0-9]+" if numeric else r"[A-Za-z0-9_:.%\-]+"
    require(isinstance(value, str) and re.fullmatch(regex, value), where, "invalid source ID")
    return value

def index(value, where, require_data=True):
    object_of(value, where)
    require(value or not require_data, where, "empty source table")
    for key, row in value.items():
        raw_id(key, where)
        shape(row, {"id"}, where)
        require(row["id"] == key, f"{where}/{key}", "row ID differs from key")
    return value

def by_level(value, where, is_skill=False):
    result = {}
    for row in rows(value, where, True):
        fields = {"level", "damageFactor", "wgReduce", "buffIds", "cool", "startCool"} if is_skill else {"level"}
        shape(row, fields, where)
        level = integer(row["level"], where)
        require(level > 0 and str(level) not in result, where, f"invalid or duplicate level {level}")
        if is_skill:
            for field in fields - {"level", "buffIds"}:
                integer(row[field], f"{where}/{level}/{field}")
        result[str(level)] = row
    return result

def keyed(rows_value, table):
    fields = ROW_KEYS[table]
    result = {}
    for row in rows(rows_value, table):
        require(isinstance(row, dict), table, "expected row object")
        # characterId is an optional, explicit override suffix in transcend.
        values = [row.get(field) for field in fields]
        if table == "transcend" and values[-1] is None:
            values[-1] = "*"
        require(all(type(value) is int or isinstance(value, str) and value for value in values),
                table, "missing or invalid row identity")
        ident = ":".join(str(value) for value in values)
        require(ident not in result, table, f"duplicate source row {ident}")
        result[ident] = row
    return result

def id_array(values, where, numeric=True):
    return [raw_id(value, where, numeric) for value in rows(values, where)]

def links(node, where, buffs):
    if isinstance(node, dict):
        for name, value in node.items():
            path = f"{where}/{name}"
            if name in BUFF_LINKS:
                refs = id_array(value, path, False) if name == "buffIds" else [raw_id(value, path, False)]
                require(all(ref in buffs for ref in refs), path, "missing referenced buff: " +
                        ", ".join(ref for ref in refs if ref not in buffs))
            else:
                links(value, path, buffs)
    elif isinstance(node, list):
        for i, child in enumerate(node):
            links(child, f"{where}/{i}", buffs)
    elif isinstance(node, float):
        require(math.isfinite(node), where, "non-finite number")

@dataclass
class Snapshot:
    metadata: dict
    data: dict
    slots: dict
    owners: dict
    formOwners: dict

def snapshot(directory, revision):
    files, hashes, extended = {}, {}, set()
    for name, expected in SOURCE.items():
        data, hashes[name] = load_json(directory / name)
        object_of(data, name)
        if expected is not None:
            extras = EXTENDED_SOURCE.get(name)
            if extras and data.keys() == expected | extras:
                extended.add(name)
            else:
                require(data.keys() == expected, name,
                        f"unsupported schema: expected {', '.join(sorted(expected))}" +
                        (f" or extended keys {', '.join(sorted(extras))}" if extras else ""))
        files[name] = data
    version = files["game-version.json"]["resVersion"]
    require(isinstance(version, str) and re.fullmatch(r"\d+(?:\.\d+)+", version),
            "game-version.json", "invalid resVersion")
    require(not extended or extended == EXTENDED_SOURCE.keys(), "damage",
            "unsupported schema: incomplete extended source tables")
    # The pinned versions have known layouts. Future versions are allowed only
    # when every loaded file matches one of these exact, coherent profiles.
    if version in {"1.11.902", "1.11.903"}:
        require(extended, "damage", "unsupported schema: extended tables required for " + version)
    if version == "1.11.802":
        require(not extended, "damage", "unsupported schema: base tables required for " + version)
    for name in SOURCE:
        if name.startswith("damage/"):
            require(files[name]["resVersion"] == version, name, f"resVersion must be {version}")
    damage = files["damage/characters.json"]
    chars = index(damage["characters"], "damage characters")
    forms = index(damage["forms"], "damage forms", require_data=False) if extended else {}
    require(not (forms.keys() & chars.keys()), "forms", "form ID overlaps playable character ID")
    skills = index(damage["skills"], "damage skills")
    visible_chars = index(files["characters.json"], "public characters")
    visible_skills = index(files["skills.json"], "public skills")
    require(visible_chars.keys() == chars.keys(), "characters", "public / damage character IDs differ")
    buffs = files["damage/buffs.json"]["buffs"]
    require(object_of(buffs, "buffs"), "buffs", "empty source table")
    for ident, levels in buffs.items():
        raw_id(ident, "buffs", False)
        for level in rows(levels, f"buffs/{ident}", True):
            object_of(level, f"buffs/{ident}")
    slots, owners, form_owners = {}, defaultdict(set), defaultdict(set)
    for ident, char in {**chars, **forms}.items():
        is_form = ident in forms
        where = f"{'forms' if is_form else 'characters'}/{ident}"
        if is_form:
            shape(char, {"baseId", "changeType"}, where)
            require(raw_id(char["baseId"], where) in chars, where, "missing referenced base character")
            raw_id(char["changeType"], where, False)
        shape(char, {"skills", "baseStats", "evolution"}, where)
        base = object_of(char["baseStats"], where)
        require(base, where, "empty base stats")
        for stat, interval in base.items():
            pos = f"{where}/baseStats/{stat}"
            shape(interval, {"min", "max"}, pos)
            require(integer(interval["min"], pos) <= integer(interval["max"], pos), pos, "min exceeds max")
        rows(char["evolution"], where)
        if "trust" in char:
            rows(char["trust"], where)
        char_slots = {}
        for slot in rows(char["skills"], where, True):
            shape(slot, {"slot", "id"}, where)
            number = integer(slot["slot"], where)
            skill_id = raw_id(slot["id"], where)
            require(number not in char_slots, where, f"duplicate skill slot {number}")
            require(skill_id in skills, where, f"missing referenced damage skill {skill_id}")
            char_slots[number] = skill_id
            (form_owners if is_form else owners)[skill_id].add(ident)
        if is_form:
            continue
        slots[ident] = char_slots
        public = shape(visible_chars[ident], {"skills"}, f"public characters/{ident}")
        for skill in id_array(public["skills"], f"public characters/{ident}"):
            require(skill in visible_skills, f"public characters/{ident}", f"missing referenced public skill {skill}")
    raw_skills = {}
    for ident, skill in skills.items():
        where = f"skills/{ident}"
        shape(skill, {"type", "levels", "hits"}, where)
        rows(skill["hits"], where)
        raw_skills[ident] = {**skill, "levels": by_level(skill["levels"], where, True)}
    for ident, skill in visible_skills.items():
        shape(skill, {"type", "levels"}, f"public skills/{ident}")
        rows(skill["levels"], f"public skills/{ident}")
    equipment = files["damage/equipment.json"]
    pieces = index(equipment["pieces"], "equipment pieces")
    groups = {k: object_of(equipment[k], "equipment/" + k)
              for k in ("optionGroups", "specialGroups")}
    for k, group in groups.items():
        require(group, "equipment/" + k, "empty source table")
        for ident, value in group.items():
            raw_id(ident, "equipment/" + k)
            rows(value, f"equipment/{k}/{ident}", True)
    for ident, piece in pieces.items():
        where = f"equipment/pieces/{ident}"
        shape(piece, {"subType", "basicStar", "mainOptionGroups", "subOptionGroups",
                      "uniqueOptionGroups", "setOptionGroups"}, where)
        integer(piece["basicStar"], where)
        for key in ("mainOptionGroups", "subOptionGroups", "uniqueOptionGroups", "setOptionGroups"):
            refs = id_array(piece[key], f"{where}/{key}")
            # Main/sub groups can be omitted by upstream; do not invent a value.
            if key in {"uniqueOptionGroups", "setOptionGroups"}:
                require(all(ref in groups["specialGroups"] for ref in refs), where,
                        f"missing referenced {key}: " +
                        ", ".join(ref for ref in refs if ref not in groups["specialGroups"]))
    growth = {k: keyed(v, k) for k, v in files["damage/growth.json"].items() if k != "resVersion"}
    equipment_detail = {k: keyed(equipment[k], k)
                        for k in ("enchant", "breakLimits", "singularity", "artifacts")}
    buff_export = files["damage/buffs.json"]
    rows(buff_export["trust"], "trust")
    rows(buff_export["unresolved"], "unresolved")
    buff_groups = object_of(buff_export["groups"], "buff groups") if extended else {}
    tooltip_groups = object_of(buff_export["tooltipGroups"], "tooltip groups") if extended else {}
    for ident, group in buff_groups.items():
        where = f"groups/{raw_id(ident, 'groups')}"
        shape(group, {"buffIds"}, where)
        require(group.keys() <= {"buffIds", "rates", "all"}, where, "unsupported group fields")
        refs = id_array(group["buffIds"], where, False)
        require(refs, where, "empty buff group")
        if "rates" in group:
            rates = rows(group["rates"], where)
            require(len(rates) == len(refs) and all(type(rate) is int and rate >= 0 for rate in rates),
                    where, "invalid group rate vector")
        if "all" in group:
            require(type(group["all"]) is bool, where, "expected boolean all flag")
    for ident, group in tooltip_groups.items():
        where = f"tooltipGroups/{raw_id(ident, 'tooltipGroups')}"
        require(all(type(value) is int and value >= 0 for value in rows(group, where, True)),
                where, "expected numeric tooltip IDs")
        # These are tooltip IDs, not executable buff IDs. No cross-table inference.
    for ident, levels in buffs.items():
        if extended:
            for level in levels:
                if isinstance(level, dict) and level.get("type") == "BT_GROUP":
                    where = f"buffs/{ident}"
                    group_id = integer(level.get("value"), where)
                    require(str(group_id) in buff_groups, where, "missing referenced buff group")
    personal = growth.get("personalGift", {})
    for ident, gift in personal.items():
        where = f"personalGift/{raw_id(ident, 'personalGift')}"
        raw_id(gift["id"], where)
        shape(gift, {"groupId", "groupType", "nodeType", "applyType", "applyTypeValue",
                     "requireMainNodeId", "requireMainNodeLevel", "levels"}, where)
        raw_id(gift["groupId"], where)
        for field in ("groupType", "nodeType", "applyType"):
            raw_id(gift[field], where, False)
        integer(gift["applyTypeValue"], where)
        main_id = raw_id(gift["requireMainNodeId"], where)
        integer(gift["requireMainNodeLevel"], where)
        require(main_id == "0" or main_id in personal and main_id != ident and
                personal[main_id].get("groupId") == gift["groupId"], where,
                "missing or invalid personal gift prerequisite")
        for level in by_level(gift["levels"], where).values():
            shape(level, {"optionType", "value"}, where)
            raw_id(level["optionType"], where, False)
            integer(level["value"], where)
    validation_tables = {"characters": chars, "forms": forms, "skills": raw_skills, "equipment": equipment,
                         "growth": growth, "trust": buff_export["trust"], "groups": buff_groups}
    for k, v in validation_tables.items():
        links(v, k, buffs)
    diagnostics = sorted({(key, group_id) for piece in pieces.values()
                          for key in ("mainOptionGroups", "subOptionGroups") for group_id in piece[key]
                          if group_id not in groups["optionGroups"]})
    return Snapshot({"resVersion": version, "upstreamRevision": revision, "sha256": hashes,
                     "sourceProfile": "extended" if extended else "base",
                     "extensionRows": {"forms": len(forms), "groups": len(buff_groups),
                                       "tooltipGroups": len(tooltip_groups), "personalGift": len(personal)},
                     "unresolvedBuffCount": len(buff_export["unresolved"]),
                     "unresolvedOptionGroups": [[key, ident] for key, ident in diagnostics]},
                    {"characters": chars, "skills": raw_skills, "pieces": pieces, "buffs": buffs,
                     "trust": keyed(buff_export["trust"], "trust"), "unresolved": buff_export["unresolved"],
                     "publicCharacters": visible_chars, "publicSkills": visible_skills,
                     "forms": forms, "groups": buff_groups, "tooltipGroups": tooltip_groups,
                     **groups, **equipment_detail, **growth, "personalGift": personal}, slots, owners, form_owners)

def content_index(repo):
    pack = (repo / "content/packs/outerplane").resolve()
    registry = {}
    for file in sorted((pack / "registrations").glob("*.json")):
        data, _ = load_json(file)
        for row in data.get("entries", []):
            ident = row["id"]
            require(ident not in registry, file, f"duplicate content ID {ident}")
            path = (pack / row["file"]).resolve()
            require(path.is_relative_to(pack) and path.is_file(), file, "invalid content path")
            registry[ident] = row
    require(registry, pack, "BattleLab content manifest not found")
    result = {}
    mapping = pack / "observations/resource-audit-gv1.11.801.csv"
    with mapping.open(encoding="utf-8", newline="") as file:
        for row in csv.DictReader(file):
            if row["unit"] in registry and registry[row["unit"]]["kind"] == "unit":
                ident = raw_id(row["hero_id"], mapping)
                require(ident not in result, mapping, f"duplicate mapped source ID {ident}")
                result[ident] = {"contentId": "outerplane/" + row["unit"],
                                 "file": "content/packs/outerplane/" + registry[row["unit"]]["file"]}
    require(result, mapping, "BattleLab source ID mapping not found")
    return result

def changed(before, after, path=()):
    if isinstance(before, dict) and isinstance(after, dict):
        for key in sorted(before.keys() | after.keys()):
            if key not in before:
                yield (*path, key), None, after[key]
            elif key not in after:
                yield (*path, key), before[key], None
            else:
                yield from changed(before[key], after[key], (*path, key))
    elif (path and path[-1] == "burstAP" and type(before) is list and type(after) is list
          and len(before) == len(after) == 3 and all(type(value) is int for value in before + after)):
        # The fixed three-slot cost vector has explicit ordered identities.
        for index, (old, new) in enumerate(zip(before, after)):
            if old != new:
                yield (*path, str(index)), old, new
    elif type(before) is not type(after) or before != after or (
            isinstance(before, list) and json.dumps(before, sort_keys=True) != json.dumps(after, sort_keys=True)):
        # Arrays carry order (hits, DSL-sensitive effects). Never sort or align them heuristically.
        yield path, before, after

def without_display(node, keys):
    if isinstance(node, dict):
        return {key: without_display(value, keys) for key, value in node.items() if key not in keys}
    if isinstance(node, list):
        return [without_display(child, keys) for child in node]
    return node

def category(table, path, row, old, new):
    if table.startswith("public") and path and path[0] in RENDER:
        return "presentation"
    # A change to a whole ordered row/level array is display-only only when the
    # remaining structure is exactly equal, including any tooltip variables.
    if table.startswith("public") and not list(changed(without_display(old, RENDER), without_display(new, RENDER))):
        return "presentation"
    if table == "buffs" and not list(changed(without_display(old, {"noIcon", "tooltipId"}),
                                             without_display(new, {"noIcon", "tooltipId"}))):
        return "presentation"
    if table in EXTENSION_TABLES or table == "characters" and path == ("dailyGiftBuffId",):
        return "extended-source"
    if any(key in REFS for key in path):
        return "references"
    if path and path[-1] in {"active", "enabled", "isActive", "isEnabled", "disabled"}:
        return "availability"
    if table == "skills" and path and path[-1] in {"damageFactor"}:
        return "skill-coefficient"
    if table == "skills" and path and path[-1] in {"cool", "startCool"}:
        return "skill-cooldown"
    if table in {"skills", "publicSkills"} and path and path[-1] in {"wgReduce", "gainAP", "gainCP"}:
        return "skill-resource"
    if table in {"characters", "maxLevelSteps", "awakening", "archive", "guildMaxHp", "titleMaxHp", "monad"}:
        return "stats-growth" if table != "characters" or path and path[0] in {"baseStats", "evolution"} else "manual"
    if table == "publicCharacters" and path and path[0] == "stats":
        return "stats-growth"
    if table == "transcend":
        return "transcend"
    if (table == "pieces" and isinstance(row.get("subType"), str)
            and row["subType"] in {"ITS_EQUIP_EXCLUSIVE"}):
        return "exclusive-equipment"
    if table in {"buffs", "trust", "unresolved"}:
        return "effect"
    if table in {"optionGroups", "specialGroups", "enchant", "breakLimits", "singularity", "artifacts"}:
        return "equipment-effect"
    if "burstAP" in path:
        return "burst"
    return "manual"

def pointer(path):
    return "/" + "/".join(p.replace("~", "~0").replace("/", "~1") for p in path)

def report(before, after, mapping):
    missing = {tuple(group) for group in after.metadata["unresolvedOptionGroups"]} - {
        tuple(group) for group in before.metadata["unresolvedOptionGroups"]}
    require(not missing, "after/equipment", "new unresolved equipment option groups: " +
            ", ".join(f"{field}/{ident}" for field, ident in sorted(missing)))
    modifications, updates, registrations, remaps = [], [], [], []
    for hero in sorted(before.slots.keys() & after.slots.keys()):
        a, b = before.slots[hero], after.slots[hero]
        for slot in sorted(a.keys() & b.keys()):
            if a[slot] != b[slot]:
                remaps.append({"category": "source-id-replacement", "characterId": hero, "slot": slot,
                               "beforeId": a[slot], "afterId": b[slot], "content": mapping.get(hero),
                               "disposition": "manual; same slot, identity not inferred"})
    affected_skills = {entry[key] for entry in remaps for key in ("beforeId", "afterId")}
    pre_buffs, post_buffs = before.data["buffs"], after.data["buffs"]
    changed_buffs = {key for key in pre_buffs.keys() | post_buffs.keys()
                     if pre_buffs.get(key) != post_buffs.get(key)}
    for table in sorted(before.data):
        a, b = before.data[table], after.data[table]
        for path, old, new in changed(a, b):
            ident = path[0] if isinstance(a, dict) and path else None
            field = path[1:] if ident is not None else path
            kind = KINDS.get(table)
            existence = ("added" if ident is not None and ident not in a else
                         "removed" if ident is not None and ident not in b else "modified")
            cls = existence if existence != "modified" else category(
                table, field, b.get(ident, {}) if table == "pieces" else {}, old, new)
            # Avoid reporting localized prose or wholesale added rows as candidate data.
            item = {"table": table, "sourceId": ident, "path": pointer(field) if field else "",
                    "change": cls, "rowKind": kind}
            form_ids = sorted(before.formOwners.get(ident, set()) | after.formOwners.get(ident, set())) if table == "skills" else []
            if table in EXTENSION_TABLES or cls == "extended-source":
                item["reviewScope"] = "extension-table; manual, not playable registration"
            if form_ids:
                item["formOwnerIds"] = form_ids
                if not before.owners.get(ident) and not after.owners.get(ident):
                    item["reviewScope"] = "form-owned skill; manual, not playable registration"
            def scalar(value):
                # Retain exact raw symbols only where the field is a known reference or rule key.
                return (value is None or type(value) in (int, float, bool) or bool(
                    field and (field[-1] in REFS or field[-1] in {
                        "type", "subType", "rangeType", "targetTeamType", "element", "class", "subClass",
                        "applyingType", "conditionType", "createType", "optionType", "stat"
                    }) and isinstance(value, str) and re.fullmatch(r"[A-Za-z0-9_:.%\-]+", value)))
            ref_list = lambda v: isinstance(v, list) and all(isinstance(x, str) or (
                isinstance(x, dict) and x.keys() == {"slot", "id"} and type(x["slot"]) is int
                and isinstance(x["id"], str)) for x in v)
            if existence == "modified" and cls != "presentation" and (
                    scalar(old) and scalar(new) or cls == "references" and ref_list(old) and ref_list(new)):
                item.update(before=old, after=new)
            modifications.append(item)
            if (existence == "added" and table in {"characters", "skills", "pieces"}
                    and not (table == "skills" and form_ids and not after.owners.get(ident))):
                owners = (sorted(after.owners.get(ident, ())) if table == "skills" else
                          [b[ident]["characterLimit"]] if table == "pieces"
                          and isinstance(b[ident].get("characterLimit"), str) else [])
                related = [mapping[owner] for owner in owners if owner in mapping]
                direct = mapping.get(ident) if table == "characters" else None
                registrations.append({"rowKind": kind, "sourceId": ident, "table": table,
                                      "content": direct, "relatedContent": related, "ownerIds": owners,
                                      "disposition": ("mapped source ID; review against current definition" if direct else
                                                      "registered owner; verify its current skills or equipment" if related else
                                                      "manual registration review")})
            # A candidate is an isolated scalar source operand, not a namespace,
            # DSL mutation, characterization of combat semantics, or runtime stat.
            if type(old) is not int or type(new) is not int or existence != "modified":
                continue
            if (table == "characters" and ident in mapping and len(field) == 3
                    and field[0] == "baseStats" and field[-1] in {"min", "max"}):
                matched = [mapping[ident]]
            elif (table == "skills" and ident not in affected_skills and len(field) == 3
                    and field[0] == "levels" and field[-1] == "damageFactor"
                    and old > 0 and new > 0):
                # Don't propose coefficient-only review if target, hit/clip, roles,
                # level selection or effects changed on the same row.
                changes = changed(a[ident], b[ident])
                if any(len(delta) != 3 or delta[0] != "levels" or delta[-1] != "damageFactor"
                       for delta, _, _ in changes):
                    continue
                owners = before.owners.get(ident, set())
                if owners != after.owners.get(ident, set()) or len(owners) != 1 or form_ids:
                    continue
                matched = [mapping[hero] for hero in sorted(owners) if hero in mapping]
                if not matched:
                    continue
            else:
                continue
            update = {**item, "content": matched, "disposition": "numeric operand review only"}
            if table == "skills":
                refs = {buff for level in b[ident]["levels"].values() for buff in level["buffIds"]}
                update["relatedBuffChanges"] = sorted(refs & changed_buffs)
                from outerplane_static_update import reachable_buff_groups
                old_context = reachable_buff_groups(before, refs)
                new_context = reachable_buff_groups(after, refs)
                if old_context != new_context:
                    update["relatedGroupChanges"] = True
            updates.append(update)
    return {"schema": 1, "adapter": "outerpedia-generated-v2" if "extended" in {
                before.metadata["sourceProfile"], after.metadata["sourceProfile"]} else "outerpedia-generated-v1",
            "before": before.metadata, "after": after.metadata,
            "counts": dict(Counter(item["change"] for item in modifications)),
            "changes": modifications, "sourceIdReplacements": remaps, "updateCandidates": updates,
            "registrationCandidates": registrations,
            "notice": "No file changes; a source operand is not a validated DSL patch."}

def main(argv=None):
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("before", type=Path)
    parser.add_argument("after", type=Path)
    parser.add_argument("--before-ref", help="optional pinned upstream commit or label")
    parser.add_argument("--after-ref", help="optional pinned upstream commit or label")
    parser.add_argument("--repo", default=Path(__file__).resolve().parent.parent, type=Path,
                        help="BattleLab checkout used for content lookup and optional guarded worktree update")
    mode = parser.add_mutually_exclusive_group()
    mode.add_argument("--plan", action="store_true", help="show a guarded DSL patch without modifying files")
    mode.add_argument("--suggest-bindings", action="store_true", help="propose review-only mappings against the before snapshot; never apply them")
    mode.add_argument("--apply", action="store_true", help="apply only approved scalar bindings to the worktree")
    args = parser.parse_args(argv)
    try:
        old, new = snapshot(args.before, args.before_ref), snapshot(args.after, args.after_ref)
        repo = args.repo.resolve()
        mapping = content_index(repo)
        output = report(old, new, mapping)
        if args.plan or args.apply or args.suggest_bindings:
            from outerplane_static_update import refresh
            import subprocess
            rules, _ = load_json(repo / "scripts/outerplane-static-bindings.json")
            require(rules.get("schema") == 1 and isinstance(rules.get("bindings"), list),
                    "bindings", "unsupported binding schema")
            try:
                if args.suggest_bindings:
                    from outerplane_binding_candidates import proposals
                    output["bindingProposals"] = proposals(repo, old, mapping, rules["bindings"])
                else:
                    output["refresh"] = refresh(repo, old, new, output, mapping, rules["bindings"], args.apply)
            except (subprocess.CalledProcessError, KeyError, TypeError, ValueError) as exc:
                raise SourceError(f"static refresh refused: {exc}") from exc
            output["notice"] = "Review unmapped changes and run the reported CI bundles before committing."
        print(json.dumps(output, ensure_ascii=False, indent=2, sort_keys=True, allow_nan=False))
    except (OSError, SourceError) as exc:
        parser.exit(2, f"OUTERPLANE input error: {exc}\n")
    return 0

if __name__ == "__main__":
    sys.exit(main())
