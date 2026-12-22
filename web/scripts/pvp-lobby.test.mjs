import test from 'node:test';
import assert from 'node:assert/strict';
import { lobbyFixture } from './pvp-lobby-fixture.mjs';
import { lobbyImport, lobbyStaticTables, parsePvpLobby } from '../src/scenario-builder/pvpLobby.ts';

test('three team order, synthetic identities, explicit assumptions and no account data',()=>{
    const {lobby,tables}=lobbyFixture();
    const teams=parsePvpLobby(JSON.stringify(lobby));
    assert.equal(teams.length,3);
    for(const [index,team] of teams.entries()){
        assert.equal(team.slot,index+1);
        assert.deepEqual(team.characters.map(c=>c.CharUID),['1','2','3','4']);
        assert.equal(team.problem,undefined);
        assert.equal(team.items.length,lobby.PVPMatchInfo.MatchList[index].ItemList.flat().length);
        const request=lobbyImport(team,[...tables,{file:'user_gift.json',source:'SECRET'}],5);
        const payload=JSON.stringify(request.files);
        assert(!payload.includes('9007199254741000'));
        assert(!payload.includes('9107199254741000'));
        assert(!payload.includes('SECRET'));
        assert(!payload.includes('synthetic-private-name'));
        assert(!payload.includes('Authentication'));
        assert(!request.files.some(f=>f.file==='user_gift.json'));
        const chars=JSON.parse(request.files.find(f=>f.file==='user_character.json').source).CharList;
        assert(chars.every(c=>c.First===5&&c.Second===5&&c.Ultimate===5&&!('TrustExp' in c)));
        assert.equal(request.includeInventory,false);
        const partial=lobbyImport(team,tables);
        const unassumed=JSON.parse(partial.files.find(f=>f.file==='user_character.json').source).CharList;
        assert(unassumed.every(c=>!('First' in c)&&!('Second' in c)&&!('Ultimate' in c)));
    }
});

test('mismatch, duplicate, and blind teams remain unassessable; other teams still usable',()=>{
    const {lobby}=lobbyFixture();
    const m=lobby.PVPMatchInfo.MatchList;
    m[0].ItemList[0][0].CharUID=m[0].CharList[1];
    m[1].CharList[1]=m[1].CharList[0];
    m[2].BlindDeck[0]=1;
    const teams=parsePvpLobby(JSON.stringify(lobby));
    assert(teams.every(t=>t.problem&&t.characters.length===0));
    assert.throws(()=>lobbyImport(teams[0],[],1),/유효/);
    assert.throws(()=>parsePvpLobby('{}'));
    const other=lobbyFixture().lobby;
    other.PVPMatchInfo.MatchList[0].CharList[0]='9999999999';
    const result=parsePvpLobby(JSON.stringify(other));
    assert(result[0].problem&&!result[1].problem&&!result[2].problem);
});
