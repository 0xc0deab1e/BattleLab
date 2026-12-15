import { useRef, useState } from 'react';
import { z } from 'zod';
import { Button } from '../shared/ui';
import { assembledCardSchema, maxAssembledCardBytes, type AssembledCard } from './assembledCard';
import type { CardBatch } from './AssembledCards';

const lineupSchema = z.strictObject({
    format: z.literal('battlelab-outerplane-opponent-lineup'),
    version: z.literal(1),
    participants: z.array(z.strictObject({ slot: z.int().min(1).max(4), card: assembledCardSchema })).min(1).max(4)
}).superRefine((lineup, context) => {
    if (lineup.participants.map(row => row.slot).sort((a, b) => a - b).some((slot, index) => slot !== index + 1))
        context.addIssue({ code: 'custom', path: ['participants'], message: '자리는 1번부터 빈칸이나 중복 없이 지정하세요.' });
});

const maxBytes = 4 * maxAssembledCardBytes + 1024;
export function parseOpponentLineup(text: string): AssembledCard[] {
    if (new TextEncoder().encode(text).byteLength > maxBytes) throw new Error('상대 편성 파일이 너무 큽니다.');
    let value: unknown;
    try { value = JSON.parse(text); } catch { throw new Error('상대 편성 JSON을 읽지 못했습니다.'); }
    const parsed = lineupSchema.safeParse(value);
    if (!parsed.success) {
        const issue = parsed.error.issues[0];
        throw new Error('BattleLab 상대 편성 v1의 형식, 자리 또는 카드 필드를 확인하세요: ' + (issue?.path.join('.') || '파일 형식'));
    }
    return parsed.data.participants.sort((a, b) => a.slot - b.slot).map(row => row.card);
}

export function OpponentLineup({ team, canAdd, addBatch, nameOf }: {
    team: string; canAdd: boolean; addBatch: CardBatch; nameOf: (id: string) => string
}) {
    const [cards, setCards] = useState<AssembledCard[]>([]);
    const [busy, setBusy] = useState(false);
    const [message, setMessage] = useState('');
    const selection = useRef(0);
    return <details className="builder-tools">
        <summary>정제된 상대 편성 가져오기</summary>
        <p>원본 게임 응답 대신 공개 정의와 조립 카드만 들어 있는 상대 편성 JSON을 사용합니다.
            스킬 강화가 비어 있으면 콘텐츠 기본값으로 실행하며, 추가한 뒤 참가 객체 설정에서 바꿀 수 있습니다.</p>
        <label>정제된 상대 편성 JSON <input type="file" accept=".json,application/json" disabled={busy}
            onChange={async event => {
                const file = event.currentTarget.files?.[0];
                event.currentTarget.value = '';
                if (!file) return;
                const token = ++selection.current;
                setCards([]); setMessage('');
                try {
                    const parsed = parseOpponentLineup(file.size > maxBytes ? '' : await file.text());
                    if (selection.current === token) setCards(parsed);
                } catch (error) {
                    if (selection.current === token) setMessage(file.size > maxBytes ? '상대 편성 파일이 너무 큽니다.'
                        : error instanceof Error ? error.message : '상대 편성 파일을 열지 못했습니다.');
                }
            }}/></label>
        {!!cards.length && <ol>{cards.map((card, index) => <li key={index}>
            {nameOf(card.content.definition)} · 속도 {card.stats.speed}
            {!card.complete && ' · 부분 계산'}{card.skillLevels.some(level => level === null) && ' · 미확인 강화: 콘텐츠 기본값'}
        </li>)}</ol>}
        <Button type="button" size="compact" variant="outline" disabled={!canAdd || busy || !cards.length}
            onClick={async () => {
                setBusy(true); setMessage('');
                try {
                    const result = await addBatch(cards, team);
                    if (result.failures.length) setMessage(result.failures.join(' / '));
                    else if (result.added.length) setCards([]);
                } catch {
                    setMessage('현재 콘텐츠를 확인하지 못했습니다. 기존 편성은 유지됩니다.');
                } finally { setBusy(false); }
            }}>미리 본 상대 편성을 적군에 추가</Button>
        {!canAdd && !!cards.length && <p>편성의 자리 순서를 보존하려면 적군이 비어 있어야 합니다.</p>}
        {message && <p role="alert">{message}</p>}
    </details>;
}
