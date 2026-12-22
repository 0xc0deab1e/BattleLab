import { readFileSync } from 'node:fs';
import { lobbyStaticTables } from '../src/scenario-builder/pvpLobby.ts';

// Based on the existing synthetic gear fixture, never on a real opponent record.
export function lobbyFixture() {
    const {inventory}=JSON.parse(readFileSync(new URL('../../examples/analysis/gear-request.json',import.meta.url),'utf8'));
    const files=inventory.files;
    const chars=JSON.parse(files.find(f=>f.file==='user_character.json').source).CharList;
    const items=JSON.parse(files.find(f=>f.file==='user_item.json').source).ItemList;
    const delta=chars.find(c=>c.CharID===2000099);
    const match={MatchList:[],ExCharInfo:[]};
    for(let team=0;team<3;team++){
        const row={CharList:[],ItemList:[],DefenderBattlePower:10000+team*100,BlindDeck:[0,0,0,0],Nickname:'synthetic-private-name'};
        for(let slot=0;slot<4;slot++){
            const uid=(9007199254741000n+BigInt(team*4+slot)).toString();
            row.CharList.push(uid);
            const {First,Second,Ultimate,ChainPassive,...publicFields}=delta;
            match.ExCharInfo.push({...publicFields,CharUID:uid});
            row.ItemList.push(items.filter(item=>item.CharUID===delta.CharUID).map((item,i)=>({
                ...item,CharUID:uid,ItemUID:(9107199254741000n+BigInt(team*1000+slot*100+i)).toString()})));
        }
        match.MatchList.push(row);
    }
    match.ExCharInfo.reverse(); // positional order is the team's CharList, not the external table.
    return {lobby:{PVPMatchInfo:match,Authentication:'not a combat field'},tables:lobbyStaticTables(files)};
}
