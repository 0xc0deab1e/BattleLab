import { useRef, useState } from 'react';
import { growthTable, type GrowthTable } from './growthCost';

export const growthTableSource = 'https://raw.githubusercontent.com/Sevih/outerpedia/a7143c1f85c3c0032a07f34e13ef245a4f821bd9/data/generated/hero-growth.json';

export function useGrowthTable() {
    const [table, setTable] = useState<GrowthTable>();
    const [fileName, setFileName] = useState('');
    const [error, setError] = useState('');
    const load = useRef(0);
    async function readGrowthTable(file?: File) {
        if (!file) return;
        const ticket = ++load.current;
        setError(''); setTable(undefined); setFileName('');
        try {
            if (file.size > 512 * 1024) throw new Error();
            const parsed = growthTable.parse(JSON.parse(await file.text()));
            if (ticket === load.current) { setTable(parsed); setFileName(file.name); }
        } catch {
            if (ticket === load.current) setError('성장 표를 읽지 못했습니다. 파일 형식과 크기를 확인하세요.');
        }
    }
    return { table, fileName, error, readGrowthTable };
}
