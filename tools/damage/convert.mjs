import { readFile, writeFile, rename, realpath, unlink } from 'node:fs/promises';
import { resolve, dirname, join, basename } from 'node:path';
import { randomUUID } from 'node:crypto';
import { pathToFileURL } from 'node:url';

const normalSlots = new Set([1, 2, 3]);
const burstSlots = new Set([19, 20, 21]);
const supportedRateTypes = new Set([
    'BT_DMG_OWNER_STAT', 'BT_DMG_TARGET_STAT', 'BT_DMG_CASTER_STAT', 'BT_DMG_ENEMY_TEAM_DECREASE',
]);
const pendingTypes = /DMG|DAMAGE|PIERCE|DOT|MARKING|INVINCIBLE|SWAP_STAT_ATTACK|RECOVER|REVERSE_HEAL/;
const damageStats = /PIERCE|CRITICAL|AVOID|DMG|DAMAGE|HP|ATK|DEF/;

function sorted(value) {
    if (Array.isArray(value)) return value.map(sorted);
    if (value && typeof value === 'object') {
        return Object.fromEntries(Object.keys(value).sort().map(key => [key, sorted(value[key])]));
    }
    return value;
}

function damageBuff(row) {
    return pendingTypes.test(row.type ?? '') || damageStats.test(row.stat ?? '');
}

function inspectBuff(type) {
    if (supportedRateTypes.has(type)) return 'rate-expression';
    if (type === 'BT_SWAP_STAT_ATTACK') return 'attack-basis-expression';
    if (type === 'BT_DMG_REDUCE_FINAL') return 'final-reduction-expression';
    if (type === 'BT_MARKING') return 'marked-input';
    if (type.startsWith('BT_DOT_')) return 'dot-formula-only';
    return 'unresolved';
}

export function convertDamageData({ source, buffs, config, animations, overrides = {}, commit }) {
    if (!/^[a-f0-9]{40}$/.test(commit ?? '')) throw new Error('Expected a full source commit SHA');
    if (!source.resVersion || source.resVersion !== buffs.resVersion || source.resVersion !== config.resVersion) {
        throw new Error('Resource versions disagree');
    }
    const diagnostics = [];
    const diagnose = (kind, id, details = {}) => diagnostics.push({ kind, id, ...details });
    const coverage = {
        characters: 0, skills: 0, damageSkills: 0, damageSkillsWithHits: 0,
        positivePrimarySlots: 0, primarySlotsWithHits: 0, primarySlotsWithClips: 0,
        linkedSlots: 0, unlinkedSlots: 0, zeroLevels: 0, unknownLevels: 0, damageBuffs: 0,
    };
    const skills = Object.create(null);
    for (const [id, skill] of Object.entries(source.skills)) {
        const { levels = [], hits = [], variants = [], ...metadata } = skill;
        const hitIds = new Set(hits.map(hit => hit.id));
        if (skill.hitsUnresolved) diagnose('unresolved-hit-definitions', id);
        if (skill.clipsUnresolvedChains?.length) diagnose('unresolved-clip-chains', id, { chains: skill.clipsUnresolvedChains });
        const convertedLevels = levels.map(level => {
            const { damageFactor, ...fields } = level;
            const originalFactor = Number.isSafeInteger(damageFactor) ? damageFactor : null;
            if (originalFactor === null) {
                coverage.unknownLevels++;
                diagnose('unknown-skill-factor', id, { level: level.level });
            } else if (originalFactor === 0) coverage.zeroLevels++;
            for (const buffId of level.buffIds ?? []) {
                if (!Object.hasOwn(buffs.buffs, buffId)) diagnose('missing-buff', id, { level: level.level, buffId });
            }
            const factor = overrides.skillFactors?.[id]?.[level.level] ?? originalFactor;
            if (factor !== null && (!Number.isSafeInteger(factor) || factor < 0)) {
                throw new Error(`Invalid factor for skill ${id}, level ${level.level}`);
            }
            return { ...fields, originalFactor, factor };
        });
        const convertClip = clip => {
            const events = clip.events.map(event => {
                if (!Number.isSafeInteger(event.count) || event.count < 0 ||
                    !Number.isSafeInteger(event.factor) || event.factor < 0) {
                    throw new Error(`Invalid clip event ${event.id} in skill ${id}`);
                }
                const kind = hitIds.has(event.id) ? 'hit-definition' : 'unresolved-event';
                if (kind === 'unresolved-event') diagnose(kind, id, { clip: clip.name, event: event.id });
                return { ...event, kind, repetitions: Math.max(1, event.count) };
            });
            const totalFactor = events.reduce((sum, event) => sum + event.factor * event.repetitions, 0);
            return { ...clip, events, totalFactor };
        };
        const clips = variants.map(variant => {
            if (!variant.clip) diagnose('variant-without-clip', id, { variant: variant.key });
            return {
                ...variant,
                ...(variant.clip && { clip: convertClip(variant.clip) }),
                ...(variant.additive?.clip && {
                    additive: { ...variant.additive, clip: convertClip(variant.additive.clip) },
                }),
            };
        });
        const isDamage = convertedLevels.some(level => level.originalFactor > 0);
        coverage.skills++;
        if (isDamage) {
            coverage.damageSkills++;
            if (hits.length) coverage.damageSkillsWithHits++;
        }
        skills[id] = { ...metadata, levels: convertedLevels, hits, variants: clips };
    }
    for (const [id, levels] of Object.entries(overrides.skillFactors ?? {})) {
        for (const level of Object.keys(levels)) {
            if (!skills[id]?.levels.some(row => String(row.level) === level)) {
                diagnose('unmatched-factor-override', id, { level });
            }
        }
    }

    const characters = Object.create(null);
    for (const [id, character] of Object.entries(source.characters)) {
        coverage.characters++;
        const mapping = overrides.characters?.[id];
        const slots = character.skills.map(slot => {
            const skill = Object.hasOwn(skills, slot.id) ? skills[slot.id] : undefined;
            if (!skill) diagnose('missing-skill', id, { slot: slot.slot, skillId: slot.id });
            const burstLevel = burstSlots.has(slot.slot) ? slot.slot - 18 : null;
            const skillId = mapping?.slots?.[slot.slot] ?? null;
            if (normalSlots.has(slot.slot) || burstLevel !== null) {
                if (mapping?.unitId && skillId) coverage.linkedSlots++;
                else {
                    coverage.unlinkedSlots++;
                    diagnose('unmapped-slot', id, { slot: slot.slot, skillId: slot.id });
                }
            }
            if (normalSlots.has(slot.slot) && skill?.levels.some(level => level.originalFactor > 0)) {
                coverage.positivePrimarySlots++;
                if (skill.hits.length) coverage.primarySlotsWithHits++;
                if (skill.variants.some(variant => variant.clip)) coverage.primarySlotsWithClips++;
                else diagnose('primary-slot-without-clip', id, { slot: slot.slot, skillId: slot.id });
            }
            const clipNames = skill?.variants.flatMap(variant => [variant.clip?.name, variant.additive?.clip?.name].filter(Boolean)) ?? [];
            const animationClips = [...new Set(clipNames)].filter(name => Object.hasOwn(animations[id]?.clips ?? {}, name));
            return { ...slot, burstLevel, battleLabSkillId: skillId, animationClips };
        });
        for (const slot of Object.keys(mapping?.slots ?? {})) {
            if (!slots.some(row => String(row.slot) === slot)) diagnose('unmatched-slot-override', id, { slot });
        }
        characters[id] = { id: character.id, element: character.element, battleLabUnitId: mapping?.unitId ?? null, slots };
    }
    for (const id of Object.keys(overrides.characters ?? {})) {
        if (!Object.hasOwn(characters, id)) diagnose('unmatched-character-override', id);
    }

    const damageBuffs = Object.create(null);
    for (const [id, levels] of Object.entries(buffs.buffs)) {
        const selected = levels.filter(damageBuff).map(row => ({ ...row, interpretation: inspectBuff(row.type) }));
        if (!selected.length) continue;
        coverage.damageBuffs++;
        damageBuffs[id] = selected;
        for (const row of selected) {
            diagnose(row.interpretation === 'unresolved' ? 'unresolved-buff' : 'manual-buff-binding',
                id, { level: row.level, type: row.type });
        }
    }
    for (const id of Object.keys(buffs.unresolved ?? {})) diagnose('source-unresolved-buff', id);
    diagnostics.sort((left, right) => {
        const a = JSON.stringify(left);
        const b = JSON.stringify(right);
        return a < b ? -1 : a > b ? 1 : 0;
    });
    return sorted({
        schemaVersion: 1, source: { commit, resVersion: source.resVersion, repository: 'Sevih/outerpedia',
            configFile: 'data/generated/damage/config.json', animationFile: 'datagen/damage/anim-events.json' },
        characters, skills, buffs: damageBuffs, config: config.config, coverage, diagnostics,
    });
}

async function run([sourcePath, commit, overridePath, outputPath, ...extra]) {
    if (!outputPath || extra.length) {
        throw new Error('Usage: node tools/damage/convert.mjs SOURCE_DIR SOURCE_COMMIT OVERRIDES_JSON|- OUTPUT_JSON');
    }
    const read = async file => JSON.parse(await readFile(file, 'utf8'));
    const inputFiles = ['characters', 'buffs', 'config', 'anim-events'].map(name => join(sourcePath, `${name}.json`));
    if (overridePath !== '-') inputFiles.push(overridePath);
    const output = join(await realpath(dirname(outputPath)), basename(outputPath));
    const existingOutput = await realpath(output).catch(error => {
        if (error.code === 'ENOENT') return output;
        throw error;
    });
    const inputPaths = await Promise.all(inputFiles.map(file => realpath(file)));
    const comparePath = process.platform === 'win32' ? file => file.toLowerCase() : file => file;
    if (inputPaths.map(comparePath).includes(comparePath(existingOutput))) {
        throw new Error('Output file must be separate from source and overrides');
    }
    const [source, buffs, config, animations, overrides] = await Promise.all(inputFiles.map(read));
    const converted = convertDamageData({ source, buffs, config, animations, overrides, commit });
    const temporary = `${output}.${randomUUID()}.tmp`;
    await writeFile(temporary, `${JSON.stringify(converted, null, 2)}\n`, { flag: 'wx' });
    try {
        await rename(temporary, output);
    } catch (error) {
        await unlink(temporary);
        throw error;
    }
    console.log(JSON.stringify(converted.coverage));
}

if (process.argv[1] && import.meta.url === pathToFileURL(resolve(process.argv[1])).href) {
    await run(process.argv.slice(2));
}
