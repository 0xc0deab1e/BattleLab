import assert from 'node:assert/strict';
import { test } from 'node:test';
import { AnalysisTextError, formatAnalysisText, parseAnalysisText } from '../src/scenario-builder/analysisText.ts';

const actors = [
    { id: 'santa', name: '산타 걸프렌드 루나', team: 'blue', skills: [{ id: 'gifty-holiday' }, { id: 'santa-cannon' }] },
    { id: 'delta', name: '델타', team: 'blue', skills: [{ id: 'forbidden-technique' }] },
    { id: 'foe', name: '상대', team: 'red', skills: [] }
];
const refs = { actors, statusIds: ['santa-luna-gift-boxes'] };
const skill = { kind: 'skill_used', actorId: 'santa', skillId: 'gifty-holiday', actionKind: 'selected' };
const santa = { event: skill, number: 2 };
const foe = { event: { kind: 'skill_used', actorId: 'foe' }, number: 1 };
const status = { actorId: 'santa', statusId: 'santa-luna-gift-boxes' };
const occurs = event => ({ kind: 'occurs', event });
const compare = (metric, operator = 'gte', value = 1) => ({ kind: 'compare', metric, operator, value });
const state = (field, fields, value) => compare({ kind: 'state', field, ...fields }, 'eq', value);
const count = range => compare({ kind: 'count', event: skill, ...(range ? { range } : {}) });
const parse = text => parseAnalysisText(text, refs);
const goal = expression => 'GOAL "목표" AT FINAL: ' + expression;

test('AST ↔ canonical text covers all event, occurrence, comparison, range and scope forms', () => {
    const rows = {
        goals: [{ name: '산타 "재사용"\\스택', condition: { kind: 'and', items: [
            { kind: 'action_prefix', actions: [
                { actorId: 'santa', skillId: 'gifty-holiday' }, { actorId: 'delta', skillId: 'forbidden-technique' }
            ] },
            occurs(skill), occurs({ kind: 'unquantified_contact' }),
            { kind: 'or', items: ['hp_changed', 'break_entered', 'break_recovered'].map(kind => occurs({ kind, actorId: 'foe' })) },
            occurs({ ...status, kind: 'status_applied' }), occurs({ ...status, kind: 'status_removed' }),
            occurs({ ...status, kind: 'status_stacks_changed', sourceId: 'santa', instanceId: '9223372036854775807', before: 0, after: 5 }),
            { kind: 'not', item: { kind: 'precedes', first: foe, last: santa } },
            compare({ kind: 'damage', source: { actorId: 'santa' }, target: { teamId: 'red' },
                range: { kind: 'between', first: foe, last: santa } }),
            count({ kind: 'between', first: foe, last: santa }), count({ kind: 'before', anchor: foe }),
            count({ kind: 'after', anchor: santa }), count(),
            state('status_count', status, 1), state('status_stacks', { ...status, sourceId: 'santa' }, 5),
            state('status_value', { ...status, instanceId: '1' }, { numerator: '3', denominator: '5' })
        ] } }],
        constraints: [
            { name: '정산 후', checkpointAfter: santa, condition: state('cooldown', { actorId: 'santa', skillId: 'gifty-holiday' }, 0) },
            { name: '항상', scope: 'always', condition: { kind: 'and', items: [
                state('ap', { actorId: 'delta' }, 50), state('cp', { teamId: 'blue' }, 10),
                compare({ kind: 'state', field: 'gauge', actorId: 'santa' }, 'lt', { numerator: '-75', denominator: '100' })
            ] } },
            { name: '한 번', scope: 'ever', condition: { kind: 'or', items: [
                compare({ kind: 'state', field: 'hp', actorId: 'foe' }, 'gt', 1),
                compare({ kind: 'state', field: 'stat', actorId: 'delta', stat: 'speed' }, 'lte', 220)
            ] } }
        ]
    };
    const text = formatAnalysisText(rows);
    assert.deepEqual(parse(text), rows);
    assert.equal(formatAnalysisText(parse(text)), text);
});
test('display names resolve exactly and normalize to IDs; decimals preserve exact rational value', () => {
    assert.equal(formatAnalysisText(parse(goal('GAUGE NAMED "산타 걸프렌드 루나" >= 0.125'))),
        goal('GAUGE "santa" >= 125/1000'));
    assert.equal(formatAnalysisText(parse(goal('GAUGE "santa" >= 9007199254740993'))),
        goal('GAUGE "santa" >= 9007199254740993/1'));
    const numericAst = { goals: [{ name: '목표', condition: compare({ kind: 'state', field: 'ap', actorId: 'santa' }, 'eq', 1e-7) }], constraints: [] };
    assert.equal(formatAnalysisText(numericAst), goal('AP "santa" = 1/10000000'));
});
test('nullish/explicit default range/scope normalize to their equivalent AST', () => {
    const row = parse(goal('COUNT SKILL "santa" = 1')).goals[0];
    const redundant = { ...row, scope: 'final', checkpointAfter: null,
        condition: { ...row.condition, metric: { ...row.condition.metric, range: { kind: 'through_checkpoint' } } } };
    assert.deepEqual(parse(formatAnalysisText({ goals: [redundant], constraints: [] })).goals, [row]);
});
test('unknown actor, wrong actor skill, missing status/team and ambiguous name point at reference', () => {
    for (const [condition, message] of [
        ['HP "missing" = 1', /없는 참가자/], ['HAPPENS SKILL "santa" USING "forbidden-technique"', /스킬 목록에 없는/],
        ['STATUS_STACKS "santa" "wrong" = 1', /없는 상태 ID/], ['CP "green" = 1', /없는 팀/]
    ]) assert.throws(() => parse(goal(condition)), message);
    assert.throws(() => parseAnalysisText(goal('HP NAMED "델타" = 1'), { ...refs, actors: [...actors, { ...actors[1], id: 'second' }] }), /모호.*delta, second/);
    assert.throws(() => parse(goal('HP "santa" > 0') + '\nGOAL "두 번째" AT FINAL: HP "missing" = 1'),
        error => error instanceof AnalysisTextError && error.line === 2 && error.column === 26);
});
test('unsupported syntax and semantics fail instead of silently changing meaning', () => {
    for (const expression of ['santa twice', 'HAPPENS UNQUANTIFIED_CONTACT "santa"', 'HAPPENS SKILL "santa" AS all',
        'HAPPENS STATUS_APPLIED "santa" "santa-luna-gift-boxes" FROM "santa"',
        'STATUS_VALUE "santa" "santa-luna-gift-boxes" FROM "delta" INSTANCE 1 = 1',
        'STATUS_VALUE "santa" "santa-luna-gift-boxes" INSTANCE 9223372036854775808 = 1',
        'GAUGE "santa" = 1/0', 'AP "santa" > 0 OR HP "santa" > 0 AND HP "foe" > 0',
        '0 OF SKILL "santa" PRECEDES 1 OF SKILL "foe"', 'AP "unterminated = 1', 'HAPPENS ADDED_TURN "santa"']) {
        assert.throws(() => parse(goal(expression)), AnalysisTextError, expression);
    }
    assert.throws(() => parse('GOAL "x" AT EVER AFTER 1 OF SKILL "santa": AP "santa" = 0'), /':'/);
    assert.throws(() => parse(goal('AP "santa" = 1') + '\nREQUIRE "목표" AT FINAL: CP "blue" > 0'), /중복/);
    assert.throws(() => parse('REQUIRE "제약" AT FINAL: CP "blue" > 0'), /GOAL/);
});
test('size, depth and per-group limits fail before running analysis', () => {
    assert.throws(() => parse(' '.repeat(32769)), /너무 깁니다/);
    assert.throws(() => parse(goal('NOT ('.repeat(33) + 'AP "santa" = 1' + ')'.repeat(33))), /32단계/);
    assert.throws(() => parse(goal('ALL OF (' + Array(33).fill('AP "santa" = 1').join('; ') + ')')), /32개/);
    assert.throws(() => parse(Array.from({ length: 17 }, (_, i) => `GOAL "${i}" AT FINAL: AP "santa" = 1`).join('\n')), /16개/);
});
test('normal battle-end fallback roundtrips for both event metrics and leaves strict defaults unchanged', () => {
    for (const [metric, range] of [
        ['COUNT SKILL "santa"', 'BEFORE 1 OF SKILL "foe"'],
        ['DAMAGE FROM "santa"', 'BETWEEN 1 OF SKILL "santa" AND 1 OF SKILL "foe"']
    ]) {
        const strict = goal(metric + ' ' + range + ' = 1');
        const fallback = goal(metric + ' ' + range + ' OR BATTLE_END = 1');
        assert.equal(parse(strict).goals[0].condition.metric.range.fallback, undefined);
        assert.equal(parse(fallback).goals[0].condition.metric.range.fallback, 'battle_end');
        assert.equal(formatAnalysisText(parse(fallback)), fallback);
    }
    assert.throws(() => parse(goal('COUNT SKILL "santa" AFTER 1 OF SKILL "foe" OR BATTLE_END = 1')), AnalysisTextError);
});
