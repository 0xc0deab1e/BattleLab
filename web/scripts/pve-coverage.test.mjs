import test from 'node:test';
import assert from 'node:assert/strict';
import { pveVictorySummary, quantifiedVictoryGoal } from '../src/scenario-builder/pveVictoryModel.ts';
import { captureComparisonCoverage, comparisonSideCoverageSchema, captureAllyCoverage } from '../src/scenario-builder/pvpCoverage.ts';
const stats = (successPaths, options={}) => ({statistics:{complete:true,visited:'9',completedPaths:5,incompletePaths:0,policyRejectedPaths:0,pathsWithUnquantifiedDamage:1,successPaths,...options}});
test('losses are proven opposing victories, not failures of the ally goal',()=>{
    assert.deepEqual(pveVictorySummary(stats(2),stats(1)),{wins:2,losses:1,unresolved:2,incomplete:0,rejected:0,unquantified:1,complete:true});
    assert.equal(pveVictorySummary(stats(2),stats(1,{visited:'8'})),undefined);
    assert.equal(pveVictorySummary(stats(3),stats(3)),undefined);
    assert.equal(pveVictorySummary(stats(0),undefined),undefined);
    assert.deepEqual(pveVictorySummary(stats(0,{complete:false,incompletePaths:2}),stats(0,{complete:false,incompletePaths:2})),{wins:0,losses:0,unresolved:5,incomplete:2,rejected:0,unquantified:1,complete:false});
    assert.deepEqual(quantifiedVictoryGoal('red').condition.items[0],{kind:'victory',teamId:'red'});
});
const actor = {id:'private-character-123456789123456',team:'blue',stats:{growth:'3'},
    imported:{complete:true,progress:{displayStars:3},version:{resource:'1.11.903'},unsupported:['equipment-passive/754','trust-combat-effects','bad private text','equipment-passive/123456789123456'],diagnostics:['missing-skill-level'], gear:[{private:'secret'}]}};
test('coverage captures the evaluated side only, redacts identifiers and preserves historical snapshots',()=>{
    const a=structuredClone(actor), control={...a,imported:{...a.imported,unsupported:[],diagnostics:[]}}, manual={team:'red',id:'private-other'};
    const one=captureComparisonCoverage([a,manual],'blue'),two=captureComparisonCoverage([control,manual],'blue');
    assert.deepEqual(one.allies[0].unsupported,['equipment-passive/754','trust-combat-effects']);
    assert.equal(one.allies[0].metadataIncomplete,true);
    assert.deepEqual(two.allies[0].unsupported,[]);
    assert.deepEqual(one.opponents,[{position:1,source:'manual'}]);
    assert(!JSON.stringify(one).includes('private'));
    assert(!JSON.stringify(one).includes('secret'));
    a.imported.unsupported.length=0;
    assert.equal(one.allies[0].unsupported.length,2);
    assert.deepEqual(comparisonSideCoverageSchema.parse(JSON.parse(JSON.stringify(one))),one);
    assert.equal(captureComparisonCoverage([actor],'blue',true).publicOpponent,true);
    assert(!captureAllyCoverage([actor],'pvp')[0].unsupported.includes('trust-combat-effects'));
    assert(!captureComparisonCoverage([actor],'blue',false,'pvp').allies[0].unsupported.includes('trust-combat-effects'));
    assert(captureComparisonCoverage([actor],'blue',true,'pvp').allies[0].unsupported.includes('trust-combat-effects'));
});
test('partial growth, legacy metadata and unreassembled equipment do not certify support',()=>{
    const growth={...actor,stats:{growth:'4'},imported:{...actor.imported,unsupported:[],diagnostics:[]}};
    assert.equal(captureComparisonCoverage([growth],'blue').allies[0].incomplete,true);
    const virtual={...growth,equipmentBaseline:{equipment:[]}};
    assert.equal(captureComparisonCoverage([virtual],'blue').allies[0].virtualEquipment,true);
    assert.equal(captureComparisonCoverage([virtual],'blue').allies[0].metadataIncomplete,true);
    const legacy={...actor,imported:undefined};
    assert.deepEqual(captureComparisonCoverage([legacy],'blue').allies,[{position:1,source:'manual'}]);
    assert.equal(captureComparisonCoverage([],'blue').allies,undefined);
});
