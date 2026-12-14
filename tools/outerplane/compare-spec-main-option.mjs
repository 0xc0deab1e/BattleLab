// Node 24+ / .NET SDK 11. Executes an external, locally checked out Gear Solver
// revision, not vendored source. No account data or gear option corpus is needed.
import { execFileSync } from 'node:child_process';
import { mkdtempSync, readFileSync, realpathSync, rmSync, writeFileSync } from 'node:fs';
import { registerHooks } from 'node:module';
import { tmpdir } from 'node:os';
import { join, resolve } from 'node:path';
import { fileURLToPath, pathToFileURL } from 'node:url';
import assert from 'node:assert/strict';

if (process.argv.length !== 3) throw new Error('Usage: node tools/outerplane/compare-spec-main-option.mjs <Gear Solver checkout>');
const upstream = realpathSync(process.argv[2]);
const git = args => execFileSync('git', ['-C', upstream, ...args], {encoding:'utf8'}).trim();
const commit = 'abbd3d93ac816b162ebfa28b929e51757c11aa44';
assert.equal(git(['rev-parse','HEAD']), commit);
assert.equal(git(['status','--porcelain','--untracked-files=no']), '', 'Use the clean pinned checkout.');
const {schema,resVersion,hash} = JSON.parse(readFileSync(join(upstream,'data/derived/version.json'),'utf8'));
assert.deepEqual([schema,resVersion,hash],[2,'1.11.802','9e04e03d6be5']);
const enhance = JSON.parse(readFileSync(join(upstream,'data/derived/enhance.json'),'utf8'));
const prefix = pathToFileURL(join(upstream,'packages/core/src/')).href;
const hooks = registerHooks({ resolve(specifier, context, next) {
    if (context.parentURL?.startsWith(prefix) && /^\.\/[^/]+\.js$/.test(specifier))
        return next(specifier.slice(0, -3) + '.ts', context);
    return next(specifier, context);
} });
const { scaleMain } = await import(prefix + 'parse.ts');
hooks.deregister();
const rows = [];
for (const raw of [3, 20, 41, 89, 203, 997]) {
    for (let tier = 0; tier <= 4; tier++) {
        for (let level = 0; level <= enhance.maxEnhanceLevel; level++)
            rows.push({raw,level,tier,extra:[],activation:0,result:scaleMain(raw,false,'weapon',level,tier,false,0,enhance)});
        for (let n = 0; n <= enhance.singularity.steps.length; n++)
            rows.push({raw,level:enhance.maxEnhanceLevel,tier,extra:enhance.singularity.steps.slice(0,n),
                activation:enhance.singularity.activation,
                result:scaleMain(raw,false,'weapon',enhance.maxEnhanceLevel+n,tier,true,n,enhance)});
    }
}
const tmp = mkdtempSync(join(tmpdir(),'battlelab-spec-parity-'));
try {
    const reference=fileURLToPath(new URL('../../src/BattleLab.Outerplane/BattleLab.Outerplane.csproj',import.meta.url));
    const xml=s=>s.replaceAll('&','&amp;').replaceAll('"','&quot;').replaceAll('<','&lt;');
    writeFileSync(join(tmp,'probe.csproj'),`<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><OutputType>Exe</OutputType><TargetFramework>net11.0</TargetFramework></PropertyGroup><ItemGroup><ProjectReference Include="${xml(reference)}" /></ItemGroup></Project>`);
    writeFileSync(join(tmp,'Program.cs'),`using System;
using System.IO;
using System.Text.Json;
using BattleLab.Outerplane;
var input = JsonDocument.Parse(File.ReadAllText(args[0])).RootElement;
var failures = 0;
foreach(var r in input.GetProperty("rows").EnumerateArray()) {
    var extra = r.GetProperty("extra").Deserialize<float[]>()!;
    var got = StatMath.MainOption(r.GetProperty("raw").GetDecimal(), r.GetProperty("level").GetInt32(),
        input.GetProperty("factor").GetSingle(), r.GetProperty("tier").GetInt32(),
        input.GetProperty("tierFactor").GetSingle(), r.GetProperty("activation").GetSingle(), extra);
    if (got != r.GetProperty("result").GetDecimal()) { failures++; Console.Error.WriteLine(r + ": BattleLab=" + got); }
}
return failures == 0 ? 0 : 1;
`);
    const input=join(tmp,'input.json');
    writeFileSync(input, JSON.stringify({rows,factor:enhance.enhanceFactor,tierFactor:enhance.tierFactor}));
    execFileSync(process.env.DOTNET ?? 'dotnet',['run','--project',resolve(tmp,'probe.csproj'),'--',input],{stdio:'inherit'});
    console.log(`${rows.length} synthetic flat main-option cases match Gear Solver ${commit.slice(0,8)} (GV ${resVersion}).`);
} finally {rmSync(tmp,{recursive:true,force:true});}
