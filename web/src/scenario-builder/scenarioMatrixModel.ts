import { mergeDocuments } from '../content-library/manifest';
import { documentListSchema, type Catalog, type Document } from '../contracts/protocol';
import { generateFighter, type Draft } from './draft';

type Form = { start: number; end: number; words: string[]; children: Form[] };

/** Locate forms without normalizing the DSL. The Runtime remains the semantic validator. */
export function forms(source: string) {
    const root: Form = { start: 0, end: source.length, words: [], children: [] };
    const stack = [root];
    for (const match of source.matchAll(/;[^\r\n]*|[()]|[^\s();]+/gu)) {
        const token = match[0], at = match.index;
        if (token.startsWith(';')) continue;
        if (token === '(') {
            const form = { start: at, end: at, words: [], children: [] };
            stack.at(-1)!.children.push(form); stack.push(form);
        } else if (token === ')') {
            if (stack.length === 1) throw new Error('시나리오의 괄호가 맞지 않습니다.');
            stack.pop()!.end = at + 1;
        } else stack.at(-1)!.words.push(token);
    }
    if (stack.length !== 1 || root.words.length) throw new Error('시나리오 문서의 형태를 확인하세요.');
    return root.children;
}
const seedPattern = /^\d{1,20}$/;
export function validMatrixSeed(seed: string) {
    return seedPattern.test(seed) && BigInt(seed) <= 18446744073709551615n;
}
export function validTurns(raw: string) { return /^\d{1,3}$/.test(raw) && Number(raw) <= 250; }

export type Lineup = {
    name: string; team: string; draft: Draft; definitions: Document[];
    fighters: { id: string; source: string }[]; actions?: string[];
};
export function captureTeam(name: string, team: string, draft: Draft, catalog: Catalog, recorded?: Document[]): Lineup {
    const fighters = draft.participants.filter(actor => actor.team === team).map(actor =>
        ({ id: actor.id, source: generateFighter(actor, catalog) }));
    if (!fighters.length || fighters.length > 4 || new Set(fighters.map(fighter => fighter.id)).size !== fighters.length)
        throw new Error('같은 진영에서 중복 없는 아군 1~4명을 선택하세요.');
    const plan = recorded ? scenarioMetadata(recorded) : undefined;
    const actions = plan?.form.children.filter(row => row.words[0] === 'act' &&
        fighters.some(fighter => fighter.id === row.words[1])).map(row => plan.document.source.slice(row.start, row.end));
    if (recorded && !actions?.length) throw new Error('선택한 아군의 기록 행동을 먼저 작성하세요.');
    return { name, team, draft, definitions: catalog.documents, fighters, actions };
}
export function scenarioMetadata(documents: Document[]) {
    const matches = documents.flatMap(document => forms(document.source)
        .filter(form => form.words[0] === 'scenario').map(form => ({ document, form })));
    if (matches.length !== 1) throw new Error('전투 조건에는 시나리오 정의가 한 개 있어야 합니다.');
    const { document, form } = matches[0];
    const option = (name: string) => form.children.find(child => child.words[0] === name)?.words[1] ?? '';
    return { document, form, seed: option('seed'), turns: option('max_turns'),
        hasStageTurnLimit: form.children.some(child => child.words[0] === 'stage_turn_limit') };
}

// The goal-only Exact optimization omits stage settlement totals.
export function matrixConditionDetail(mode: 'seed' | 'exact', documents: Document[]): { conditionResult?: 'goal_only' } {
    return mode === 'exact' && !scenarioMetadata(documents).hasStageTurnLimit ? { conditionResult: 'goal_only' } : {};
}
// These fields belong to each scenario's initial battle state, not a growth or gear candidate.
const initial = new Set(['hp', 'gauge', 'ap', 'max_ap', 'weakness_gauge']);
export function withTeam(template: Document[], lineup: Lineup, seed: string, turns: string): Document[] {
    if (!validMatrixSeed(seed) || !validTurns(turns)) throw new Error('Seed 또는 턴 한도를 확인하세요.');
    const { document, form } = scenarioMetadata(template);
    const source = document.source;
    const fighters = form.children.filter(child => child.words[0] === 'fighter' && child.words[3] === lineup.team);
    const slots = new Set(fighters.map(fighter => fighter.words[1]));
    if (slots.size !== fighters.length || fighters.length !== lineup.fighters.length || lineup.fighters.some(row => !slots.has(row.id)))
        throw new Error('아군 진영 및 참가자 ID가 전투 조건과 다릅니다. 빌더에서 같은 자리를 사용하세요.');
    const edits = fighters.map(child => {
        const id = child.words[1];
        const candidate = lineup.fighters.find(row => row.id === id)!.source;
        const shape = forms(candidate)[0];
        const common = shape.children.filter(field => !initial.has(field.words[0])).map(field => candidate.slice(field.start, field.end));
        const retained = child.children.filter(field => initial.has(field.words[0])).map(field => source.slice(field.start, field.end));
        return { start: child.start, end: child.end, text: '(' + [...shape.words, ...common, ...retained].join(' ') + ')' };
    });
    if (lineup.actions) {
        const planned = form.children.filter(row => row.words[0] === 'act' && slots.has(row.words[1]));
        if (planned.length !== lineup.actions.length)
            throw new Error('기록된 아군 행동 수가 전투 조건과 다릅니다. 정책 후보는 같은 수의 기록 행동에만 적용합니다.');
        planned.forEach((row, i) => edits.push({ start: row.start, end: row.end, text: lineup.actions![i] }));
    }
    for (const [key, value] of [['seed', seed], ['max_turns', turns]]) {
        const option = form.children.find(child => child.words[0] === key);
        if (!option) throw new Error('전투 조건에 Seed와 턴 한도가 명시되어야 합니다.');
        edits.push({ start: option.start, end: option.end, text: '(' + key + ' ' + value + ')' });
    }
    let out = source;
    for (const edit of edits.sort((a, b) => b.start - a.start)) out = out.slice(0, edit.start) + edit.text + out.slice(edit.end);
    // If the editable source has a mixed definitions/scenario document, loadCatalog
    // can return the same definitions with the scenario span blanked out. Keep only
    // one copy when those definitions are demonstrably identical.
    return documentListSchema.parse(mergeDocuments(template.map(doc => doc === document ? { ...doc, source: out } : doc),
        lineup.definitions.filter(definition => {
            if (definition.file !== document.file) return true;
            const nonScene = (input: string) => forms(input).filter(row => row.words[0] !== 'scenario')
                .map(row => input.slice(row.start, row.end));
            if (JSON.stringify(nonScene(definition.source)) !== JSON.stringify(nonScene(source)))
                throw new Error('문서 충돌 · ' + definition.file);
            return false;
        })));
}


// Public PvE models provide only opponent/start conditions. Replacing the team
// never carries scripted attacks or synthetic stats from the reference allies.
export function publicPveTeam(template: Document[], lineup: Lineup, turns: string, policy: 'free' | 'boss' | 'draft') {
    if (!validTurns(turns) || +turns < 1) throw new Error('턴 한도는 1~250이어야 합니다.');
    const { document, form, seed } = scenarioMetadata(template);
    const raw = (row: Form) => document.source.slice(row.start, row.end);
    const enemies = form.children.filter(row => row.words[0] === 'fighter' && row.words[3] === 'red');
    const boss = enemies[0]?.words[1];
    if (!boss || !validMatrixSeed(seed)) throw new Error('공개 모델의 상대 또는 Seed를 찾을 수 없습니다.');
    const plain = (value: string) => {
        if (!/^[^\s();]+$/u.test(value)) throw new Error('행동 식별자를 확인하세요.');
        return value;
    };
    const alliedIds = new Set(lineup.fighters.map(row => row.id));
    const enemyIds = new Set(enemies.map(row => row.words[1]));
    if ([...alliedIds].some(id => enemyIds.has(id)))
        throw new Error('아군 ID와 공개 모델 상대 ID가 같습니다. 빌더에서 아군 ID를 변경하세요.');
    const allies = lineup.fighters.map(row => {
        const shape = forms(row.source)[0];
        return '(' + [...shape.words.slice(0, 3), 'blue', ...shape.children.map(f => row.source.slice(f.start, f.end))].join(' ') + ')';
    });
    const originalEnemies = lineup.draft.participants.filter(row => row.team !== lineup.team);
    // The builder's opponent slots map left-to-right to the visible public model.
    // No selected target is silently discarded if the public model lacks that slot.
    const mapActor = (id: string) => {
        if (alliedIds.has(id)) return plain(id);
        const slot = originalEnemies.findIndex(row => row.id === id);
        if (slot >= 0 && enemies[slot]) return plain(enemies[slot].words[1]);
        throw new Error(id + '의 공개 모델 대상 자리가 없습니다.');
    };
    const acts = policy === 'free' ? [] : policy === 'boss'
        ? form.children.filter(row => row.words[0] === 'act' && enemyIds.has(row.words[1])).map(row => {
            if (row.words.slice(3).some(id => !enemyIds.has(id)))
                throw new Error('모델 기록이 예시 아군을 지정합니다. 현재 행동 계획으로 직접 지정하세요.');
            return raw(row);
        })
        : lineup.draft.actions.map(row => {
            const burst = row.burst === '0' ? [] : ['(burst ' + row.burst + ')'];
            const targets = row.targets.trim().split(/\s+/).filter(Boolean).map(mapActor);
            return '(act ' + [mapActor(row.actor), plain(row.skill), ...burst, ...targets].join(' ') + ')';
        });
    if (policy !== 'free' && !acts.length) throw new Error('선택한 방식으로 가져올 행동 계획이 없습니다.');
    const options = form.children.filter(row => !['fighter', 'act', 'max_turns'].includes(row.words[0])).map(raw);
    const scene = '(scenario\n  ' + [...options, '(max_turns ' + turns + ')', ...allies, ...enemies.map(raw), ...acts].join('\n  ') + '\n)';
    const replaced = { ...document, source: document.source.slice(0, form.start) + scene + document.source.slice(form.end) };
    const documents = documentListSchema.parse(mergeDocuments(template.map(doc => doc === document ? replaced : doc), lineup.definitions));
    return { documents, boss };
}
