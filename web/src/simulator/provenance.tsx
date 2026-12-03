import type { Snapshot } from './model';

export function ExecutionSource({ snapshot }: { snapshot: Snapshot }) {
    const info = snapshot.provenance;
    if (!info) return <p className="muted">이 결과에 실행 원본이 보존되지 않았습니다.</p>;
    const limited = info.library?.entries.filter(row => row.implementation !== 'Implemented' || row.limitations.length > 0) ?? [];
    return <>
    {limited.length > 0 && <p className="library-warning" role="note">콘텐츠 구현 제약 · {limited.map(row => row.name).join(', ')}</p>}
    <details className="execution-source">
        <summary>실행 원본 · {info.mode === 'batch' ? '일괄' : '단계별'} · Seed {info.seed} · {info.limit}턴 · JSON v{info.protocol}</summary>
        {info.library && <details><summary>패키지 버전 및 구현 범위</summary>
            {info.library.engineDigest && <p>WASM 부팅 자산 SHA-256 <code>{info.library.engineDigest}</code></p>}
            {info.library.entries.map(row => <div className="definition-detail" key={row.pack + '/' + row.id}>
                <strong>{row.name}</strong> · <code>{row.pack}@{row.version}/{row.id}</code> · {row.implementation} · {row.verification}
                {row.limitations.map(note => <p key={note}>{note}</p>)}
                {row.omissions.map(omission => <p key={omission.subject}>{omission.subject} · {omission.impact}</p>)}
            </div>)}
        </details>}
        {!info.documents ? <p className="muted">저장 한도로 실행 문서가 보존되지 않았습니다.</p> :
            info.documents.map(doc => <details key={doc.file}><summary>{doc.file}</summary><pre>{doc.source}</pre></details>)}
        {info.mode === 'step' && (
            info.actions ? <details><summary>실제 제출 행동 {info.actions.length}개</summary>
                <ol>{info.actions.map((action, index) => <li key={index}><code>{action.turn}턴 · {action.actor} → {action.skill}{action.burstLevel ? ' · 버스트 ' + action.burstLevel : ''}{action.targets.length ? ' · ' + action.targets.join(', ') : ''}</code></li>)}</ol>
            </details> : <p className="muted">저장 한도로 실제 제출 행동이 보존되지 않았습니다.</p>
        )}
        {!!snapshot.eventOffset && <p className="muted">원래 사건 #{snapshot.eventOffset + 1}~#{snapshot.eventOffset + snapshot.events.length}만 보존했습니다.</p>}
    </details></>;
}
