import { useRef, useState, type ChangeEvent } from 'react';
import type { OuterplaneImport, OwnedCharacter } from '../contracts/protocol';
import { Button } from '../shared/ui';
import { compareStat, readObservation, observationFields, type Observation, type ObservationDraft } from './statObservation';

type Props = {
    character: OwnedCharacter;
    version: OuterplaneImport['version'];
    observation: ObservationDraft;
    change: (value: ObservationDraft) => void;
};

export function StatComparison({ character, version, observation, change }: Props) {
    const [error, setError] = useState('');
    const [reading, setReading] = useState(false);
    const load = useRef(0);
    const identity = { definitionId: character.definitionId, effectiveDefinitionId: character.effectiveDefinitionId };
    const displayPower = character.displayPower;
    const rows = observationFields.map(([key, label, ratio]) => ({ key, label, ratio,
        ...compareStat(observation.stats[key],
            key === 'battle_power' ? displayPower?.value.toString() : (character.displayStats ?? character.stats)?.[key], ratio) }));
    const compared = rows.filter(row => row.equal !== undefined);
    const exact = compared.filter(row => row.equal).length;
    const versionMessage = !observation.gameVersion.trim() ? '관측 버전 미확인'
        : observation.gameVersion.trim() === version.resource ? '리소스 버전 표기 일치' : '리소스 버전 표기 불일치';

    async function upload(event: ChangeEvent<HTMLInputElement>) {
        const file = event.currentTarget.files?.[0];
        event.currentTarget.value = '';
        if (!file) return;
        const sequence = ++load.current;
        setReading(true);
        setError('');
        try {
            if (file.size > 32 * 1024) throw new Error('관측 JSON은 32 KiB 이하여야 합니다. 계정 원본은 지원하지 않습니다.');
            const contents = await file.text();
            let parsed: unknown;
            try { parsed = JSON.parse(contents); }
            catch { throw new Error('관측 JSON을 읽을 수 없습니다.'); }
            const selected = readObservation(parsed, identity);
            if (sequence === load.current) change(selected);
        } catch (cause) {
            if (sequence === load.current) setError(cause instanceof Error ? cause.message : '관측 파일을 읽지 못했습니다.');
        } finally {
            if (sequence === load.current) setReading(false);
        }
    }
    function template() {
        const example: Observation = { format: 'battlelab-outerplane-stat-observation', version: 1,
            source: 'in-game-display', character: identity, gameVersion: null, stats: {} };
        const url = URL.createObjectURL(new Blob([JSON.stringify(example, null, 2)], { type: 'application/json' }));
        const link = document.createElement('a');
        link.href = url; link.download = 'battlelab-stat-observation.json'; link.click();
        setTimeout(() => URL.revokeObjectURL(url), 1000);
    }

    return <details>
        <summary>게임 화면 스탯 대조</summary>
        <section aria-label="게임 화면 스탯 대조">
            <p>같은 유효 레벨·초월·장비 상태에서 전투 전 캐릭터 상세 화면에 표시된 수치만 입력하세요.
                Gear Solver 계산값과 전투 중 보정은 게임 화면 관측값이 아닙니다. 이 입력은 계정 파일에 합치거나 자동 저장하지 않습니다.</p>
            <div className="builder-tools">
                <label>관측 출처<select aria-label="관측 출처" disabled={reading} value={observation.source}
                    onChange={e => change({ ...observation, source: e.target.value as ObservationDraft['source'] })}>
                    <option value="in-game-display">직접 입력한 게임 화면 수치</option>
                    <option value="synthetic-fixture">합성 검증 자료</option>
                </select></label>
                <label>관측 리소스 버전<input aria-label="관측 리소스 버전" disabled={reading} value={observation.gameVersion}
                    maxLength={80} placeholder="모르면 비워 두세요" onChange={e => change({ ...observation, gameVersion: e.target.value })}/></label>
                <label className="builder-file">관측 JSON<input type="file" accept=".json,application/json" disabled={reading}
                    aria-label="관측 JSON" onChange={event => void upload(event)}/></label>
                <Button type="button" size="compact" variant="outline" onClick={template}>관측 JSON 빈 양식</Button>
            </div>
            {error && <p role="alert">{error}</p>}
            <p>BattleLab 정적 데이터 {version.resource} · 해시 {version.hash} · 스키마 {version.schema} · {versionMessage}</p>
            <p role="status">{character.stats ? character.complete ? '지원한 계산 입력: 완전' : '스탯 조립: 부분 결과' : '스탯 조립: 계산 불가'}
                {' · 비교 '}{compared.length}개 중 수치 일치 {exact}개. 수치 일치는 게임 정합성이나 입력 완전성의 증명이 아닙니다.</p>
            <div className="overflow-auto"><table aria-label="스탯 대조 결과">
                <thead><tr><th scope="col">스탯</th><th scope="col">화면 수치</th><th scope="col">BattleLab 계산</th>
                    <th scope="col">절대 오차</th><th scope="col">상대 오차</th></tr></thead>
                <tbody>{rows.map(row => <tr key={row.key}>
                    <th scope="row">{row.label}{row.ratio && ' (%)'}</th>
                    <td><input aria-label={'관측 ' + row.label} inputMode="decimal" maxLength={40} disabled={reading}
                        aria-invalid={row.invalid || undefined} value={observation.stats[row.key] ?? ''}
                        onChange={e => change({ ...observation, stats: { ...observation.stats, [row.key]: e.target.value } })}/>
                        {row.invalid && <small>쉼표 없는 수치를 입력하세요.</small>}</td>
                    <td>{row.calculated === undefined ? '미산정' : row.calculated + (row.ratio ? '%' : '')}</td>
                    <td>{row.absolute === undefined ? '—' : row.absolute + (row.ratio ? '%p' : '')}</td>
                    <td>{row.relative === undefined ? '—' : row.relative + '%'}</td>
                </tr>)}</tbody>
            </table></div>
            {displayPower && <p>전투력은 Gear Solver를 참고한 전투 전 표시값 추정치입니다. 전투 성능 점수가 아닙니다.
                {!displayPower.complete && ' 미확인 성장·장비 또는 부분 스탯 조립을 제외한 계산값입니다.'}</p>}
            <p>상대 오차는 절대 오차 ÷ 관측값의 절댓값입니다. 관측값이 0이거나 한쪽 값이 없으면 표시하지 않습니다.
                화면 표시 정밀도에 맞춰 BattleLab 값에 임의 보정을 적용하지 않습니다.</p>
            {character.progress && <p>비교 기준: 유효 Lv.{character.progress.effectiveLevel} · 표시 {character.progress.displayStars}성
                {'+'.repeat(character.progress.plusSteps)} · 내부 초월 {character.progress.transcendence}</p>}
            <p>장착 내역 {character.gear.length}개. 장비 강화·돌파·특이점과 계산 가정은 아래 계산 근거에서 확인할 수 있습니다.
                스탯별 출처의 가산 전후 수치는 현재 Import 응답에서 제공하지 않습니다.</p>
            <p>차이가 나면 화면/자료 버전과 장착 상태부터 맞춘 뒤, 미해석 옵션과 서로 다른 단위·절삭 시점을 확인하세요.
                이 표는 원인을 자동으로 판정하지 않습니다.</p>
        </section>
    </details>;
}
