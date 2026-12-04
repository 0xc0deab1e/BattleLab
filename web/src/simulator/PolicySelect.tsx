import { effectiveMode, type Settings } from './kifu';

export type PolicyScope = 'teams' | 'actors';
export type PolicyValue = 'manual' | 'auto' | '';
export type SetPolicy = (scope: PolicyScope, id: string, value: PolicyValue) => void;

export function PolicySelect({ scope, id, team, settings, setPolicy, label }: {
    scope: PolicyScope; id: string; team: string; settings: Settings; setPolicy: SetPolicy; label: string;
}) {
    const selected = Object.hasOwn(settings[scope], id) ? settings[scope][id] : '';
    const inherited = scope === 'teams' ? settings.battle : effectiveMode({ ...settings, actors: {} }, id, team);
    return <select className="policy-select" aria-label={label} value={selected}
        onChange={event => setPolicy(scope, id, event.target.value as PolicyValue)}>
        <option value="">상속 · {inherited === 'auto' ? '자동' : '수동'}</option>
        <option value="manual">수동 · 직접 설정</option>
        <option value="auto">자동 · 직접 설정</option>
    </select>;
}
