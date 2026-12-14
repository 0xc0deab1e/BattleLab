import { assembledCardSchema, maxAssembledCardBytes, parseAssembledCard, type AssembledCard } from './assembledCard';

const storeName = 'cards';
const accountStoreName = 'account-slots';
const refreshed = 'battlelab-card-registry-change';
export const maxCards = 100;
export const maxBatchBytes = 4 * 1024 * 1024;
type AccountOrigin = { id: string; label: string };
export type SavedCard = { id: string; card: AssembledCard; account?: AccountOrigin };
export type AccountSlot = AccountOrigin & { count: number };
type StoredSlot = AccountOrigin & { cards: SavedCard[] };
const maxAccountSlots = 10, maxAccountCards = 256;
const accountCardPrefix = 'account:';
export type CardFile = Pick<File, 'name' | 'size' | 'text'>;

const reason = (error: unknown) => error instanceof Error ? error.message : '조립 카드를 읽을 수 없습니다.';
/** Supports the original single-card JSON and an explicitly versioned envelope. */
export async function readCardFiles(files: readonly CardFile[]) {
    const cards: { source: string; card: AssembledCard }[] = [], failed: string[] = [];
    if (files.length > maxCards || files.reduce((bytes, file) => bytes + file.size, 0) > maxBatchBytes)
        throw new Error('한 번에 JSON 파일 100개, 합계 4 MiB까지 가져올 수 있습니다.');
    for (const file of files) {
        try {
            const source = await file.text();
            let value: unknown;
            try { value = JSON.parse(source); } catch { /* The original parser gives the user-facing diagnostic. */ }
            if (value && typeof value === 'object' && 'format' in value && value.format === 'battlelab-outerplane-assembled-card-bundle') {
                if (!('version' in value) || value.version !== 1) throw new Error('지원하지 않는 조립 카드 묶음 버전입니다.');
                if (!('cards' in value) || !Array.isArray(value.cards) || !value.cards.length || value.cards.length > maxCards ||
                    Object.keys(value).some(key => !['format', 'version', 'cards'].includes(key)))
                    throw new Error('조립 카드 묶음은 카드 1~100개만 담을 수 있습니다.');
                for (const [index, row] of value.cards.entries()) {
                    const label = file.name + ' #' + (index + 1);
                    try { cards.push({ source: label, card: parseAssembledCard(JSON.stringify(row)) }); }
                    catch (error) { failed.push(label + ': ' + reason(error)); }
                }
            } else {
                if (file.size > maxAssembledCardBytes) throw new Error('조립 카드는 32 KiB 이하의 JSON 파일이어야 합니다.');
                cards.push({ source: file.name, card: parseAssembledCard(source) });
            }
        } catch (error) { failed.push(file.name + ': ' + reason(error)); }
    }
    if (cards.length > maxCards) throw new Error('묶음을 포함해 한 번에 카드 100개까지 가져올 수 있습니다.');
    return { cards, failed };
}

function canonical(value: unknown): unknown {
    if (Array.isArray(value)) return value.map(canonical);
    if (value && typeof value === 'object') return Object.fromEntries(Object.entries(value)
        .sort(([a], [b]) => a < b ? -1 : a > b ? 1 : 0).map(([key, v]) => [key, canonical(v)]));
    return value;
}
const keyOf = (card: AssembledCard) => JSON.stringify(canonical({ ...card, effects: [...card.effects].sort((a, b) => a.id.localeCompare(b.id)) }));

let connection: Promise<IDBDatabase> | undefined;
function connect() {
    connection ??= new Promise<IDBDatabase>((resolve, reject) => {
        const open = indexedDB.open('battlelab.assembled-cards', 2);
        let abandoned = false;
        open.onupgradeneeded = () => {
            const db = open.result;
            if (!db.objectStoreNames.contains(storeName)) db.createObjectStore(storeName, { keyPath: 'id' });
            if (!db.objectStoreNames.contains(accountStoreName)) db.createObjectStore(accountStoreName, { keyPath: 'id' });
        };
        open.onsuccess = () => {
            if (abandoned) { open.result.close(); return; }
            open.result.onversionchange = () => { open.result.close(); connection = undefined; };
            resolve(open.result);
        };
        open.onerror = () => reject(open.error);
        open.onblocked = () => {
            abandoned = true; // The upgrade may complete after the caller has already retried.
            reject(new Error('다른 탭에서 카드 목록을 열고 있습니다.'));
        };
    }).catch(error => { connection = undefined; throw error; });
    return connection;
}

function checked(value: unknown): SavedCard[] {
    if (!Array.isArray(value)) return [];
    return value.flatMap(row => {
        const card = assembledCardSchema.safeParse(row?.card);
        return typeof row?.id === 'string' && card.success ? [{ id: row.id, card: card.data }] : [];
    });
}

function checkedSlots(value: unknown): StoredSlot[] {
    if (!Array.isArray(value)) return [];
    return value.flatMap(row => typeof row?.id === 'string' && typeof row?.label === 'string' && Array.isArray(row?.cards)
        ? [{ id: row.id, label: row.label, cards: checked(row.cards).filter(c => c.id.startsWith(accountCardPrefix + row.id + ':')) }]
        : []);
}

async function access<R, T>(name: string, mode: IDBTransactionMode, check: (value: unknown) => R,
    action: (store: IDBObjectStore, rows: R) => T): Promise<T> {
    const db = await connect();
    return new Promise((resolve, reject) => {
        const tx = db.transaction(name, mode), store = tx.objectStore(name);
        let result: T;
        let error: unknown;
        tx.oncomplete = () => resolve(result);
        tx.onabort = () => reject(error ?? tx.error ?? new Error('카드 목록에 접근하지 못했습니다.'));
        const request = store.getAll();
        request.onsuccess = () => {
            try { result = action(store, check(request.result)); } catch (caught) { error = caught; tx.abort(); }
        };
    });
}

const transaction = <T>(mode: IDBTransactionMode, action: (store: IDBObjectStore, rows: SavedCard[]) => T) =>
    access(storeName, mode, checked, action);
const accountTransaction = <T>(mode: IDBTransactionMode, action: (store: IDBObjectStore, slots: StoredSlot[]) => T) =>
    access(accountStoreName, mode, checkedSlots, action);

export const listAccountSlots = () => accountTransaction('readonly', (_, slots) =>
    slots.map(({id, label, cards}): AccountSlot => ({id, label, count: cards.length})).sort((a,b) => a.label.localeCompare(b.label,'ko',{numeric:true})));

export async function listCards(): Promise<SavedCard[]> {
    const [manual, accounts] = await Promise.all([
        transaction('readonly', (_, rows) => rows),
        accountTransaction('readonly', (_, slots) => slots.flatMap(({id,label,cards}) =>
            cards.map(row => ({...row, account: {id,label}})))),
    ]);
    return [...manual, ...accounts];
}

/** Account identity is never inferred from file names, contents, hashes, or character IDs. */
export async function saveAccountCards(input: readonly AssembledCard[], selection = 'new'): Promise<AccountSlot> {
    const cards = input.map(card => assembledCardSchema.parse(card));
    if (!cards.length) throw new Error('저장할 수 있는 보유 캐릭터가 없어 기존 목록은 변경하지 않았습니다.');
    if (cards.length > maxAccountCards) throw new Error('계정 목록 한 개에는 카드 256장까지 저장할 수 있습니다.');
    const slot = await accountTransaction('readwrite', (store, existing) => {
        const selected = selection === 'new' ? undefined : existing.find(row => row.id === selection);
        if (selection !== 'new' && !selected) throw new Error('갱신할 계정 목록을 다시 선택하세요.');
        if (!selected && existing.length >= maxAccountSlots) throw new Error('계정 목록은 최대 10개입니다. 기존 목록을 선택하거나 정리하세요.');
        const id = selected?.id ?? crypto.randomUUID();
        let index = 1;
        while (existing.some(row => row.label === '계정 목록 ' + index)) index++;
        const label = selected?.label ?? '계정 목록 ' + index;
        const rows = cards.map(card => ({id: accountCardPrefix + id + ':' + crypto.randomUUID(), card}));
        store.put({id, label, cards: rows});
        return {id, label, count: rows.length};
    });
    notify();
    return slot;
}

export async function removeAccountSlot(id: string) {
    await accountTransaction('readwrite', (store, rows) => {
        if (rows.some(row => row.id === id)) store.delete(id);
    });
    notify();
}
export const watchCards = (refresh: () => void) => {
    window.addEventListener(refreshed, refresh);
    window.addEventListener('focus', refresh);
    return () => { window.removeEventListener(refreshed, refresh); window.removeEventListener('focus', refresh); };
};
function notify() { window.dispatchEvent(new Event(refreshed)); }

export async function saveCards(input: readonly AssembledCard[], replaceId?: string) {
    // Never persist caller objects, private identity, account files, or inventory.
    const cards = input.map(card => assembledCardSchema.parse(card));
    const outcome = await transaction('readwrite', (store, existing) => {
        const target = existing.find(row => row.id === replaceId);
        if (replaceId && (!target || cards.length !== 1 || target.card.content.definition !== cards[0].content.definition))
            throw new Error('같은 캐릭터의 카드 한 장으로만 갱신할 수 있습니다.');
        const values = new Map(existing.map(row => [keyOf(row.card), row.id]));
        const ids: string[] = [];
        let saved = 0, duplicates = 0, overflow = 0;
        for (const card of cards) {
            const key = keyOf(card), duplicate = values.get(key);
            if (duplicate) { ids.push(duplicate); duplicates++; continue; }
            if (!target && values.size >= maxCards) { overflow++; continue; }
            const id = target?.id ?? crypto.randomUUID();
            values.set(key, id); ids.push(id);
            store.put({ id, card });
            saved++;
        }
        return { saved, duplicates, overflow, ids };
    });
    if (outcome.saved) notify();
    return outcome;
}

export async function removeCard(id: string) {
    if (id.startsWith(accountCardPrefix)) {
        await accountTransaction('readwrite', (store, slots) => {
            const slot = slots.find(row => row.cards.some(card => card.id === id));
            if (slot) store.put({...slot, cards: slot.cards.filter(card => card.id !== id)});
        });
    } else await transaction('readwrite', store => { store.delete(id); });
    notify();
}
