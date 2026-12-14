import { type OuterplaneImport } from '../contracts/protocol';
import { readIndex } from '../content-library/library';
import { assembleCard } from './assembledCard';
import { saveAccountCards, type AccountSlot } from './cardRegistry';

export async function registerAccountCards(account: OuterplaneImport, selection = 'new'):
    Promise<{ saved: number; skipped: number; slot: AccountSlot }> {
    const pack = (await readIndex()).packs.find(row => row.id === 'outerplane');
    const definitions = new Set(pack?.entries.filter(row => row.kind === 'unit').map(row => row.id));
    const cards = account.characters.flatMap(row => {
        if (!pack || !row.contentId || !definitions.has(row.contentId)) return [];
        try { return [assembleCard(row, account.version, pack.version)]; }
        catch { return []; }
    });
    const slot = await saveAccountCards(cards, selection);
    return { saved: slot.count, skipped: account.characters.length - slot.count, slot };
}
