import type { GearOptimizationResult, ImportRequest } from '../contracts/protocol';

export type GearCandidate = GearOptimizationResult['candidates'][number];

/** Change only validated item owner fields, keeping uint64 ID text exact.
 * JSON string tokens are consumed whole before considering a property/value pair. */
export function assignedInventory(input: ImportRequest, candidate: Pick<GearCandidate, 'changes' | 'assignment'>): ImportRequest {
    const source = input.files.find(doc => doc.file === 'user_item.json');
    if (!source) throw new Error('배정에 필요한 user_item.json이 없습니다.');
    const idFields = /"((?:[^"\\]|\\.)*)"(\s*:\s*)(\d+)(?=\s*[,}])|"(?:[^"\\]|\\.)*"/g;
    const raw = JSON.parse(source.source.replace(idFields, (full, key, separator, id) =>
        key !== undefined && ['ItemUID', 'CharUID'].includes(JSON.parse('"' + key + '"')) ?
            full.slice(0, -(id as string).length) + '"' + id + '"' : full));
    if (!Array.isArray(raw.ItemList)) throw new Error('장비 목록 형식을 확인하세요.');
    const changed = new Map<string, string>();
    for (const row of candidate.changes) if (row.before) changed.set(row.before, '0');
    for (const row of candidate.assignment) if (row.itemId) changed.set(row.itemId, row.characterId);
    for (const row of raw.ItemList) {
        if (!row || typeof row !== 'object') continue;
        const owner = typeof row.ItemUID === 'string' ? changed.get(row.ItemUID.replace(/^0+(?=\d)/, '')) : undefined;
        if (owner !== undefined) { row.CharUID = owner; changed.delete(row.ItemUID.replace(/^0+(?=\d)/, '')); }
    }
    if (changed.size) throw new Error('추천 장비의 인스턴스를 원본에서 찾지 못했습니다.');
    return { ...input, includeInventory: false, files: input.files.map(doc =>
        doc === source ? { ...doc, source: JSON.stringify(raw) } : doc) };
}
