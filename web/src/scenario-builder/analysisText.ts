// This is a text representation of the wire AST, not a second evaluator.
import type { GoalActor, GoalRequest } from './GoalAnalysis';

type Named = GoalRequest['goals'][number];
type Expression = Named['condition'];
type Compare = Extract<Expression, { kind: 'compare' }>;
type Metric = Compare['metric'];
type State = Extract<Metric, { kind: 'state' }>;
type Occurrence = NonNullable<Named['checkpointAfter']>;
type Event = Occurrence['event'];
type EventRange = NonNullable<Extract<Metric, { kind: 'count' }>['range']>;

export type AnalysisConditions = { goals: Named[]; constraints: Named[] };
type References = { actors: GoalActor[]; statusIds: readonly string[] };
export const maxAnalysisText = 32_768;
const maxInteger = 2_147_483_647;
const maxInstance = 9_223_372_036_854_775_807n;

const eventWords = {
    skill_used: 'SKILL', status_applied: 'STATUS_APPLIED', status_removed: 'STATUS_REMOVED',
    status_stacks_changed: 'STATUS_STACKS_CHANGED', hp_changed: 'HP_CHANGED',
    break_entered: 'BREAK_ENTERED', break_recovered: 'BREAK_RECOVERED', unquantified_contact: 'UNQUANTIFIED_CONTACT'
} as const;
const actionKinds = ['selected', 'invoked', 'follow_up', 'counter', 'revenge', 'swift_response', 'reaction',
    'death_reaction', 'assist', 'chain_member'];
const statFields = ['attack', 'defense', 'speed', 'critical_rate', 'critical_damage', 'penetration', 'damage_increase',
    'damage_reduction', 'critical_damage_reduction', 'final_damage_increase', 'final_damage_reduction',
    'effectiveness', 'resilience', 'gauge_gain_rate'];
const operators = { eq: '=', lt: '<', lte: '<=', gt: '>', gte: '>=' } as const;
function keyFor<T extends string>(values: Record<T, string>, word: string) {
    return (Object.keys(values) as T[]).find(key => values[key] === word);
}

const q = JSON.stringify;
const arg = (value: string | undefined, prefix = '') => value === undefined ? '' : ' ' + prefix + q(value);
function formatEvent(event: Event) {
    return eventWords[event.kind] + arg(event.actorId) + arg(event.skillId, 'USING ') +
        (event.actionKind === undefined ? '' : ' AS ' + event.actionKind) + arg(event.statusId) +
        arg(event.sourceId, 'FROM ') + (event.instanceId === undefined ? '' : ' INSTANCE ' + event.instanceId) +
        (event.before === undefined ? '' : ' WAS ' + event.before) + (event.after === undefined ? '' : ' NOW ' + event.after);
}
const formatOccurrence = ({ event, number }: Occurrence) => number + ' OF ' + formatEvent(event);
function formatRange(range: EventRange | undefined) {
    if (!range || range.kind === 'through_checkpoint') return '';
    const fallback = 'fallback' in range && range.fallback ? ' OR BATTLE_END' : '';
    if (range.kind === 'between') return ' BETWEEN ' + formatOccurrence(range.first) + ' AND ' + formatOccurrence(range.last) + fallback;
    return ' ' + range.kind.toUpperCase() + ' ' + formatOccurrence(range.anchor) + fallback;
}
function formatMetric(metric: Metric) {
    if (metric.kind === 'damage') {
        const label = (participant: NonNullable<(typeof metric)['source']>) =>
            'actorId' in participant ? q(participant.actorId) : 'TEAM ' + q(participant.teamId);
        return 'DAMAGE' + (metric.source ? ' FROM ' + label(metric.source) : '') +
            (metric.target ? ' TO ' + label(metric.target) : '') + formatRange(metric.range);
    }
    if (metric.kind === 'count') return  'COUNT ' + formatEvent(metric.event) + formatRange(metric.range);
    return metric.field.toUpperCase() + arg(metric.actorId ?? metric.teamId) + arg(metric.skillId) +
        arg(metric.statusId) + (metric.stat === undefined ? '' : ' ' + metric.stat) + arg(metric.sourceId, 'FROM ') +
        (metric.instanceId === undefined ? '' : ' INSTANCE ' + metric.instanceId);
}
function formatNumber(value: Compare['value']) {
    if (typeof value !== 'number') return value.numerator + '/' + value.denominator;
    const text = String(value);
    if (!text.includes('e')) return text;
    // Exact text of the JSON number, with an explicit rational when JS uses exponent notation.
    const [coefficient, exponent] = text.split('e');
    const [whole, fraction = ''] = coefficient.split('.');
    const shift = Number(exponent) - fraction.length;
    return whole + fraction + (shift < 0 ? '/1' + '0'.repeat(-shift) : '0'.repeat(shift));
}
function formatExpression(expr: Expression): string {
    switch (expr.kind) {
        case 'victory': return 'VICTORY ' + q(expr.teamId);
        case 'and': return 'ALL OF (' + expr.items.map(formatExpression).join('; ') + ')';
        case 'or': return 'ANY OF (' + expr.items.map(formatExpression).join('; ') + ')';
        case 'not': return 'NOT (' + formatExpression(expr.item) + ')';
        case 'occurs': return 'HAPPENS ' + formatEvent(expr.event);
        case 'action_prefix': return 'ACTION_PREFIX (' + expr.actions.map(action =>
            q(action.actorId) + ' USING ' + q(action.skillId)).join('; ') + ')';
        case 'precedes': return formatOccurrence(expr.first) + ' PRECEDES ' + formatOccurrence(expr.last);
        case 'compare': return formatMetric(expr.metric) + ' ' + operators[expr.operator] + ' ' + formatNumber(expr.value);
    }
}
export function formatAnalysisText({ goals, constraints }: AnalysisConditions) {
    const row = (role: string, condition: Named) => role + ' ' + q(condition.name) + ' ' +
        (condition.checkpointAfter ? 'AFTER ' + formatOccurrence(condition.checkpointAfter) : 'AT ' + (condition.scope ?? 'final').toUpperCase()) +
        ': ' + formatExpression(condition.condition);
    return [...goals.map(x => row('GOAL', x)), ...constraints.map(x => row('REQUIRE', x))].join('\n');
}

// Single lookahead; scan quoted references without interpreting free text or splitting on spaces.
type Token = { text: string; offset: number; value?: string };
export class AnalysisTextError extends Error {
    readonly line: number;
    readonly column: number;
    constructor(text: string, offset: number, message: string) {
        super(message);
        const prefix = text.slice(0, offset);
        this.line = prefix.split('\n').length;
        this.column = offset - prefix.lastIndexOf('\n');
    }
}
const tokenPattern = /\s+|"(?:[^"\\\u0000-\u001f]|\\(?:["\\/bfnrt]|u[0-9a-fA-F]{4}))*"|[A-Za-z][A-Za-z_0-9]*|-?\d+(?:\.\d+|\/\d+)?|<=|>=|[=<>:();]/y;
const signedDigits = /^-?\d+$/;

class Reader {
    private offset = 0;
    private lookahead: Token;
    private readonly scanPattern = new RegExp(tokenPattern);
    private readonly input: string;
    private readonly refs: References;
    constructor(input: string, refs: References) {
        this.input = input;
        this.refs = refs;
        if (input.length > maxAnalysisText) this.fail({ text: '', offset: maxAnalysisText }, '입력이 너무 깁니다.');
        this.lookahead = this.scan();
    }
    private fail(token: Token, message: string): never { throw new AnalysisTextError(this.input, token.offset, message); }
    private scan(): Token {
        while (this.offset < this.input.length) {
            const offset = this.offset;
            this.scanPattern.lastIndex = offset;
            const text = this.scanPattern.exec(this.input)?.[0];
            if (!text) this.fail({ text: '', offset }, this.input[offset] === '"' ?
                '문자열을 닫았는지, 따옴표와 역슬래시의 이스케이프가 올바른지 확인하세요.' : '지원하지 않는 문자입니다.');
            this.offset += text.length;
            if (text.trim() === '') continue;
            return { text, offset, ...(text[0] === '"' ? { value: JSON.parse(text) as string } : {}) };
        }
        return { text: '', offset: this.offset };
    }
    private take() {
        const token = this.lookahead;
        this.lookahead = this.scan();
        return token;
    }
    private accept(word: string) { if (this.lookahead.text !== word) return false; this.take(); return true; }
    private expect(word: string) {
        if (!this.accept(word)) this.fail(this.lookahead, `'${word}'이(가) 필요합니다.`);
    }
    private choice<T extends string>(words: readonly T[], description: string): T {
        const token = this.lookahead;
        const word = words.find(x => x === token.text);
        if (word === undefined) this.fail(token, description + ': ' + words.join(', '));
        this.take();
        return word;
    }
    private quoted(description: string) {
        const token = this.lookahead;
        if (!token.value?.trim()) this.fail(token, description + '을(를) 비어 있지 않은 큰따옴표 문자열로 입력하세요.');
        this.take();
        return { ...token, value: token.value };
    }
    private actor() {
        const named = this.accept('NAMED');
        const token = this.quoted(named ? '참가자 표시 이름' : '참가자 ID');
        const matches = this.refs.actors.filter(a => (named ? a.name : a.id) === token.value);
        if (matches.length > 1) this.fail(token, '참가자 참조가 모호합니다. 고유 참가자 ID를 지정하세요: ' + matches.map(a => a.id).join(', '));
        if (!matches.length) this.fail(token, '현재 편성에 없는 참가자입니다: ' + token.value);
        return matches[0];
    }
    private skill(actor: GoalActor) {
        const token = this.quoted('스킬 ID');
        if (!actor.skills.some(skill => skill.id === token.value)) {
            this.fail(token, `'${actor.id}'의 스킬 목록에 없는 ID입니다: ${token.value}`);
        }
        return token.value;
    }
    private status() {
        const token = this.quoted('상태 ID');
        if (!this.refs.statusIds.includes(token.value)) this.fail(token, '검증한 콘텐츠에 없는 상태 ID입니다: ' + token.value);
        return token.value;
    }
    private boundedInteger(minimum: number) {
        const token = this.lookahead;
        const number = Number(token.text);
        if (!signedDigits.test(token.text) || number < minimum || number > maxInteger)
            this.fail(token, `정수 ${minimum}~${maxInteger}을(를) 입력하세요.`);
        this.take();
        return number;
    }
    private instance() {
        const token = this.lookahead;
        if (!/^\d{1,19}$/.test(token.text) || BigInt(token.text) < 1n || BigInt(token.text) > maxInstance)
            this.fail(token, '인스턴스 ID는 양의 64비트 정수여야 합니다.');
        this.take();
        return BigInt(token.text).toString();
    }
    private value(): Compare['value'] {
        const token = this.lookahead;
        if (!/^-?\d+(?:\.\d+|\/[1-9]\d*)?$/.test(token.text)) this.fail(token, '정수, 소수 또는 양의 분모를 가진 분수가 필요합니다.');
        let [numerator, denominator = '1'] = token.text.split('/');
        if (numerator.includes('.')) {
            const [whole, fraction] = numerator.split('.');
            numerator = whole + fraction;
            denominator = '1' + '0'.repeat(fraction.length);
        } else if (!token.text.includes('/') && Number.isSafeInteger(Number(numerator))) {
            this.take();
            return Number(numerator) || 0;
        }
        if (numerator.length > 128 || denominator.length > 128) this.fail(token, '분자와 분모는 각각 최대 128자입니다.');
        this.take();
        return { numerator: BigInt(numerator).toString(), denominator };
    }
    private event(): Event {
        const word = this.lookahead;
        const kind = keyFor(eventWords, word.text);
        if (!kind) this.fail(word, '지원하는 사건 이름이 필요합니다: ' + Object.values(eventWords).join(', '));
        this.take();
        if (kind === 'unquantified_contact') return { kind };
        const actor = this.actor();
        const event: Event = { kind, actorId: actor.id };
        if (kind === 'skill_used') {
            if (this.accept('USING')) event.skillId = this.skill(actor);
            if (this.accept('AS')) event.actionKind = this.choice(actionKinds, '지원하는 행동 종류를 지정하세요');
        } else if (kind === 'status_applied' || kind === 'status_removed' || kind === 'status_stacks_changed') {
            event.statusId = this.status();
            if (kind === 'status_stacks_changed') {
                if (this.accept('FROM')) event.sourceId = this.actor().id;
                if (this.accept('INSTANCE')) event.instanceId = this.instance();
                if (this.accept('WAS')) event.before = this.boundedInteger(0);
                if (this.accept('NOW')) event.after = this.boundedInteger(0);
            }
        }
        return event;
    }
    private occurrence(): Occurrence {
        const number = this.boundedInteger(1);
        this.expect('OF');
        return { event: this.event(), number };
    }
    private range(): EventRange | undefined {
        const optionalFallback = () => {
            if (!this.accept('OR')) return {};
            this.expect('BATTLE_END');
            return { fallback: 'battle_end' as const };
        };
        if (this.accept('BEFORE')) return { kind: 'before', anchor: this.occurrence(), ...optionalFallback() };
        if (this.accept('AFTER')) return { kind: 'after', anchor: this.occurrence() };
        if (this.accept('BETWEEN')) {
            const first = this.occurrence();
            this.expect('AND');
            return { kind: 'between', first, last: this.occurrence(), ...optionalFallback() };
        }
    }
    private damageParticipant() {
        if (!this.accept('TEAM')) return { actorId: this.actor().id };
        const team = this.quoted('팀 ID');
        if (!this.refs.actors.some(actor => actor.team === team.value)) this.fail(team, '현재 편성에 없는 팀입니다: ' + team.value);
        return { teamId: team.value };
    }
    private metric(): Metric {
        if (this.accept('DAMAGE')) {
            const source = this.accept('FROM') ? this.damageParticipant() : undefined;
            const target = this.accept('TO') ? this.damageParticipant() : undefined;
            const range = this.range();
            return { kind: 'damage', ...(source ? { source } : {}), ...(target ? { target } : {}), ...(range ? { range } : {}) };
        }
        if (this.accept('COUNT')) {
            const event = this.event(), range = this.range();
            return { kind: 'count', event, ...(range ? { range } : {}) };
        }
        const field = this.choice(['AP', 'CP', 'GAUGE', 'COOLDOWN', 'HP', 'STATUS_COUNT', 'STATUS_STACKS', 'STATUS_VALUE', 'STAT'], '지원하는 지표가 필요합니다');
        if (field === 'CP') {
            const team = this.quoted('팀 ID');
            if (!this.refs.actors.some(a => a.team === team.value)) this.fail(team, '현재 편성에 없는 팀입니다: ' + team.value);
            return { kind: 'state', field: 'cp', teamId: team.value };
        }
        const actor = this.actor();
        const metric: State = { kind: 'state', field: field.toLowerCase(), actorId: actor.id };
        if (field === 'COOLDOWN') metric.skillId = this.skill(actor);
        if (field === 'STAT') metric.stat = this.choice(statFields, '지원하는 유효 스탯을 지정하세요');
        if (field === 'STATUS_COUNT' || field === 'STATUS_STACKS' || field === 'STATUS_VALUE') {
            metric.statusId = this.status();
            if (this.accept('FROM')) metric.sourceId = this.actor().id;
            if (field === 'STATUS_VALUE' && this.lookahead.text === 'INSTANCE') {
                if (metric.sourceId !== undefined) this.fail(this.lookahead, 'STATUS_VALUE에는 FROM 또는 INSTANCE 중 하나만 지정하세요.');
                this.take();
                metric.instanceId = this.instance();
            }
        }
        return metric;
    }
    private expression(depth = 0): Expression {
        if (depth > 32) this.fail(this.lookahead, '논리식은 최대 32단계까지 중첩할 수 있습니다.');
        if (this.accept('NOT')) {
            this.expect('(');
            const item = this.expression(depth + 1);
            this.expect(')');
            return { kind: 'not', item };
        }
        const group = this.accept('ALL') ? 'and' : this.accept('ANY') ? 'or' : undefined;
        if (group) {
            this.expect('OF'); this.expect('(');
            const items = [this.expression(depth + 1)];
            while (this.accept(';')) {
                if (items.length >= 32) this.fail(this.lookahead, '한 논리 그룹은 최대 32개 조건을 가질 수 있습니다.');
                items.push(this.expression(depth + 1));
            }
            this.expect(')');
            return { kind: group, items };
        }
        if (this.accept('VICTORY')) {
            const team = this.quoted('팀 ID');
            if (!this.refs.actors.some(actor => actor.team === team.value)) this.fail(team, '현재 편성에 없는 팀입니다: ' + team.value);
            return { kind: 'victory', teamId: team.value };
        }
        if (this.accept('ACTION_PREFIX')) {
            this.expect('(');
            const action = () => {
                const actor = this.actor();
                this.expect('USING');
                return { actorId: actor.id, skillId: this.skill(actor) };
            };
            const actions = [action()];
            while (this.accept(';')) {
                if (actions.length >= 32) this.fail(this.lookahead, '행동 순서는 최대 32개까지 지정할 수 있습니다.');
                actions.push(action());
            }
            this.expect(')');
            return { kind: 'action_prefix', actions };
        }
        if (this.accept('HAPPENS')) return { kind: 'occurs', event: this.event() };
        if (signedDigits.test(this.lookahead.text)) {
            const first = this.occurrence();
            this.expect('PRECEDES');
            return { kind: 'precedes', first, last: this.occurrence() };
        }
        const metric = this.metric();
        const op = this.lookahead;
        const operator = keyFor(operators, op.text);
        if (!operator) this.fail(op, '비교 연산자가 필요합니다: =, <, <=, >, >=');
        this.take();
        return { kind: 'compare', metric, operator, value: this.value() };
    }
    read(): AnalysisConditions {
        const goals: Named[] = [], constraints: Named[] = [];
        const names = new Set<string>();
        while (this.lookahead.text !== '') {
            const role = this.choice(['GOAL', 'REQUIRE'], '새 조건은 GOAL 또는 REQUIRE로 시작합니다. 논리 그룹에는 ALL OF 또는 ANY OF를 사용하세요');
            const label = this.quoted('조건 이름');
            const name = label.value.trim();
            const rows = role === 'GOAL' ? goals : constraints;
            if (rows.length >= 16) this.fail(label, '목표와 제약은 각각 16개까지 작성할 수 있습니다.');
            if (name.length > 100) this.fail(label, '조건 이름은 최대 100자입니다.');
            if (names.has(name)) this.fail(label, '목표와 제약의 이름은 중복할 수 없습니다: ' + name);
            names.add(name);
            let boundary: Pick<Named, 'scope' | 'checkpointAfter'> = {};
            if (this.accept('AFTER')) boundary = { checkpointAfter: this.occurrence() };
            else {
                this.expect('AT');
                const scope = this.choice(['FINAL', 'EVER', 'ALWAYS'], '평가 범위를 지정하세요');
                if (scope !== 'FINAL') boundary = { scope: scope === 'EVER' ? 'ever' : 'always' };
            }
            this.expect(':');
            rows.push({ name, ...boundary, condition: this.expression() });
        }
        if (goals.length === 0) this.fail(this.lookahead, 'GOAL 조건을 한 개 이상 입력하세요.');
        return { goals, constraints };
    }
}

export function parseAnalysisText(input: string, references: References): AnalysisConditions {
    return new Reader(input, references).read();
}
