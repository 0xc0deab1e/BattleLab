import { useRef, useState } from 'react';
import { Button } from '../shared/ui';
import { profileInput, type Profiles, type SlotProfile, type AccountProfile } from './pvpProfiles';
import type { LobbyTeam } from './pvpLobby';

function NumberSetting({label,value,min,max,change}:{label:string;value?:number;min:number;max:number;change:(value?:number)=>void}){
    return <label>{label}<input type="number" min={min} max={max} step="1" value={value??''}
        placeholder="공개값/미확인 유지" onChange={e=>change(e.target.value===''?undefined:Number(e.target.value))}/></label>;
}
function SlotFields({profile,change,remove,canRemove}:{profile:SlotProfile;change:(p:SlotProfile)=>void;remove:()=>void;canRemove:boolean}){
    return <div className="builder-fields">
        <label>후보 ID<input value={profile.id} maxLength={64} onChange={e=>change({...profile,id:e.target.value})}/></label>
        <NumberSetting label="유효 레벨 가정" value={profile.effectiveLevel} min={1} max={120} change={effectiveLevel=>change({...profile,effectiveLevel})}/>
        <NumberSetting label="초월 가정" value={profile.transcendence} min={0} max={100} change={transcendence=>change({...profile,transcendence})}/>
        {(['first','second','ultimate'] as const).map((key,i)=><NumberSetting key={key} label={'S'+(i+1)+' 스킬 가정'} min={1} max={5}
            value={profile.skills?.[key]} change={value=>{const skills={...profile.skills,[key]:value};
                change({...profile,skills:Object.values(skills).every(v=>v===undefined)?undefined:skills});}}/>)}
        <Button type="button" size="compact" disabled={!canRemove} onClick={remove}>자리 후보 삭제</Button>
    </div>;
}
function AccountFields({profile,change,remove,canRemove}:{profile:AccountProfile;change:(p:AccountProfile)=>void;remove:()=>void;canRemove:boolean}){
    const [giftId,setGiftId]=useState('');
    const [giftLevel,setGiftLevel]=useState('');
    const gifts=profile.gifts??{};
    return <div>
        <div className="builder-fields">
            <label>계정 후보 ID<input value={profile.id} maxLength={64} onChange={e=>change({...profile,id:e.target.value})}/></label>
            <NumberSetting label="도감 레벨 가정" value={profile.archiveLevel} min={0} max={10000} change={archiveLevel=>change({...profile,archiveLevel})}/>
            <Button type="button" size="compact" disabled={!canRemove} onClick={remove}>계정 후보 삭제</Button>
        </div>
        <label><input type="checkbox" checked={profile.gifts!==undefined} onChange={e=>change({...profile,gifts:e.target.checked?{}:undefined})}/>기아스 가정 사용 (빈 목록은 미적용)</label>
        {profile.gifts!==undefined&&<>{Object.entries(gifts).map(([id,level])=><div key={id} className="builder-fields">
            <NumberSetting label={'기아스 노드 '+id+' 단계'} min={1} max={100} value={level} change={value=>{
                if(value!==undefined)change({...profile,gifts:{...gifts,[id]:value}});
            }}/>
            <Button type="button" size="compact" onClick={()=>{const next={...gifts};delete next[id];change({...profile,gifts:next});}}>기아스 가정 삭제</Button>
        </div>)}
        <div className="builder-fields">
            <label>기아스 노드 ID<input value={giftId} onChange={e=>setGiftId(e.target.value)}/></label>
            <label>기아스 단계<input type="number" min={1} max={100} value={giftLevel} onChange={e=>setGiftLevel(e.target.value)}/></label>
            <Button type="button" size="compact" disabled={!/^[1-9]\d*$/.test(giftId)||Number(giftId)>2147483647||Object.keys(gifts).length>=128||giftId in gifts||!/^[1-9]\d*$/.test(giftLevel)||Number(giftLevel)>100}
                onClick={()=>{change({...profile,gifts:{...gifts,[giftId]:Number(giftLevel)}});setGiftId('');setGiftLevel('');}}>기아스 가정 추가</Button>
        </div></>}
    </div>;
}
export function PvpProfileEditor({value,change,skill,teams,disabled}:{value:string;change:(value:string)=>void;skill:string;teams:LobbyTeam[];disabled:boolean}){
    const [editing,setEditing]=useState<Profiles>();
    const [problem,setProblem]=useState('');
    const counter=useRef(0);
    const unique=(rows:{id:string}[],prefix:string)=>{
        let id:string;do{id=prefix+' '+ ++counter.current;}while(rows.some(row=>row.id===id));return id;
    };
    const load=()=>{
        try{setEditing(value.trim()?profileInput.parse(JSON.parse(value)):{});setProblem('');}
        catch(err){setEditing(undefined);setProblem(err instanceof Error?'JSON 가설을 확인하세요: '+err.message:'JSON 가설 오류');}
    };
    const update=(next:Profiles)=>{setEditing(next);change(JSON.stringify(next,null,2));};
    const config=editing??(()=>{try{return value.trim()?profileInput.parse(JSON.parse(value)):{};}catch{return undefined;}})();
    const valid=config&&profileInput.safeParse(config).success;
    const count=config?(config.slots?.reduce((n,rows)=>n*rows.length,1)??(skill?1:0))*(config.accountProfiles?.length??1):undefined;
    return <details><summary>자리별 성장·계정 후보</summary>
        <p>빈 가정 필드는 공개 입력 또는 기존 미확인 상태를 유지합니다. 일괄 Lv1/Lv5를 사용하거나 자리별 후보를 구성하세요.</p>
        <p>자리·계정 조합 수 {valid?count:'확인 불가'} · 상대 정책별 가설 한도는 별도 설정됩니다.</p>
        <Button type="button" size="compact" disabled={disabled} onClick={load}>가설 폼 열기</Button>
        {problem&&<p role="alert">{problem}</p>}
        {editing&&<fieldset disabled={disabled} aria-label="가설 후보 폼">
            <label><input type="checkbox" checked={!!editing.slots} onChange={e=>update({...editing,slots:e.target.checked
                ?Array.from({length:4},(_,i)=>[{id:'자리 '+(i+1)+' 후보 1'}]):undefined})}/>자리별 가설 사용 (일괄 스킬 가정 대신)</label>
            {editing.slots?.map((rows,index)=><fieldset key={index} aria-label={'상대 자리 '+(index+1)}><legend>상대 자리 {index+1}</legend>
                <p className="muted">{teams.map(t=>{const c=t.characters[index];return c?'상대 '+t.slot+': 공개 캐릭터 '+c.CharID+' · 경험치 '+c.Exp+' · 초월 원본 '+c.TransStar:'상대 '+t.slot+': 확인 불가';}).join(' / ')}</p>
                {rows.map((p,i)=><SlotFields key={i} profile={p} canRemove={rows.length>1}
                    change={next=>update({...editing,slots:editing.slots!.map((group,j)=>j===index?group.map((item,k)=>k===i?next:item):group)})}
                    remove={()=>update({...editing,slots:editing.slots!.map((group,j)=>j===index?group.filter((_,k)=>k!==i):group)})}/>)}
                <Button type="button" size="compact" disabled={rows.length>=12} onClick={()=>update({...editing,slots:editing.slots!.map((group,j)=>
                    j===index?[...group,{id:unique(group,'자리 후보')}]:group)})}>자리 후보 추가</Button>
            </fieldset>)}
            <label><input type="checkbox" checked={!!editing.accountProfiles} onChange={e=>update({...editing,accountProfiles:e.target.checked
                ?[{id:'계정 후보 1'}]:undefined})}/>계정 보정 후보 사용</label>
            {editing.accountProfiles&&<fieldset aria-label="공통 계정 후보"><legend>공통 계정 후보 (네 자리 모두)</legend>
                {editing.accountProfiles.map((p,i)=><AccountFields key={i} profile={p} canRemove={editing.accountProfiles!.length>1}
                    change={next=>update({...editing,accountProfiles:editing.accountProfiles!.map((item,j)=>i===j?next:item)})}
                    remove={()=>update({...editing,accountProfiles:editing.accountProfiles!.filter((_,j)=>i!==j)})}/>)}
                <Button type="button" size="compact" disabled={editing.accountProfiles.length>=12}
                    onClick={()=>update({...editing,accountProfiles:[...editing.accountProfiles!,{id:unique(editing.accountProfiles!,'계정 후보')}]})}>계정 후보 추가</Button>
            </fieldset>}
            {!valid&&<p role="alert">가설 필드의 허용 범위와 후보 ID를 확인하세요.</p>}
        </fieldset>}
        <label>가설 후보 JSON<textarea aria-label="가설 후보 JSON" value={value} disabled={disabled} onChange={e=>{setEditing(undefined);setProblem('');change(e.target.value);}}
            placeholder={'{"accountProfiles":[{"id":"도감 1","archiveLevel":1}]}'}/></label>
    </details>;
}
