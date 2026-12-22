import { encoded, infoSchema, safePayload, type Entry, type Info, type Payload } from './model';

export type StoredEntry = Entry & { revision?: string };
export type WorkspaceRow = Pick<Info, 'id' | 'name' | 'description' | 'updatedAt'> & { kind: Info['kind'] | 'archive' };

export interface WorkspaceRepository {
    list(): Promise<WorkspaceRow[]>;
    read(id: string): Promise<StoredEntry>;
    write(entry: Entry): Promise<StoredEntry>;
    edit(current: StoredEntry, info: Info, payload?: Payload): Promise<StoredEntry>;
    remove(current: StoredEntry): Promise<void>;
}
let database: Promise<IDBDatabase> | undefined;
function connect() {
    if (!database) database = new Promise<IDBDatabase>((resolve, reject) => {
        const open = indexedDB.open('battlelab.saved-workspace', 1);
        open.onupgradeneeded = () => {
            open.result.createObjectStore('index', { keyPath: 'id' });
            open.result.createObjectStore('payloads');
        };
        open.onsuccess = () => {
            open.result.onversionchange = () => { open.result.close(); database = undefined; };
            resolve(open.result);
        };
        open.onerror = () => reject(open.error);
        open.onblocked = () => reject(new Error('다른 탭에서 작업공간을 열고 있습니다.'));
    }).catch(error => { database = undefined; throw error; });
    return database;
}
const read = <T,>(request: IDBRequest<T>) => new Promise<T>((resolve, reject) => {
    request.onsuccess = () => resolve(request.result);
    request.onerror = () => reject(request.error);
});
const done = (tx: IDBTransaction) => new Promise<void>((resolve, reject) => {
    tx.oncomplete = () => resolve();
    tx.onabort = () => reject(tx.error ?? new Error('작업을 저장하지 못했습니다.'));
});

export const localWorkspace: WorkspaceRepository = {
    async list() {
        const db = await connect();
        const entries = await read(db.transaction('index').objectStore('index').getAll());
        return entries.map(row => infoSchema.parse(row)).sort((a, b) => b.updatedAt.localeCompare(a.updatedAt));
    },
    async read(id) {
        const db = await connect();
        const tx = db.transaction(['index', 'payloads']);
        const [info, value] = await Promise.all([
            read(tx.objectStore('index').get(id)), read(tx.objectStore('payloads').get(id))]);
        const metadata = infoSchema.parse(info);
        const content: Payload = safePayload(value);
        if (content.kind !== metadata.kind) throw new Error('작업 종류와 저장된 내용이 일치하지 않습니다.');
        return { info: metadata, payload: content };
    },
    async write({ info, payload }) {
        const content = safePayload(payload), metadata = infoSchema.parse(info);
        if (content.kind !== metadata.kind) throw new Error('작업 종류와 저장할 내용이 일치하지 않습니다.');
        encoded({ info: metadata, payload: content });
        const db = await connect();
        const tx = db.transaction(['index', 'payloads'], 'readwrite');
        const committed = done(tx);
        tx.objectStore('index').add(metadata);
        tx.objectStore('payloads').add(content, metadata.id);
        await committed;
        return { info: metadata, payload: content };
    },
    async edit(current, info, payload) {
        const db = await connect();
        const content = payload && safePayload(payload);
        if (content) encoded({ info, payload: content });
        const tx = db.transaction(['index', 'payloads'], 'readwrite');
        const committed = done(tx);
        const metadata = infoSchema.parse(info);
        const index = tx.objectStore('index');
        const existing = await read(index.get(current.info.id));
        if (existing) {
            index.put(metadata);
            if (content) tx.objectStore('payloads').put(content, metadata.id);
        }
        await committed;
        if (!existing) throw new Error('다른 탭에서 이미 삭제한 작업입니다.');
        return { ...current, info: metadata, payload: content ?? current.payload };
    },
    async remove(current) {
        const db = await connect();
        const tx = db.transaction(['index', 'payloads'], 'readwrite');
        const committed = done(tx);
        tx.objectStore('index').delete(current.info.id);
        tx.objectStore('payloads').delete(current.info.id);
        await committed;
    }
};
