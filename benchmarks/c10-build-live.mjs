import { spawnSync } from 'node:child_process';
import { cp, mkdir, readFile, writeFile } from 'node:fs/promises';
import { basename, resolve } from 'node:path';

const destination = resolve(process.argv[2] ?? '.local/c10-live');
const root = resolve('.');
if (destination === root || !destination.startsWith(resolve('.local') + (process.platform === 'win32' ? '\\' : '/'))) {
    throw new Error('The isolated build must be inside .local.');
}
const files = new Map();
const read = path => readFile(path, 'utf8').then(text => text.replaceAll('\r\n', '\n'));
async function edit(path, change) {
    const source = files.get(path) ?? await read(path);
    files.set(path, change(source));
}
function replace(source, from, to) {
    if (source.split(from).length !== 2) throw new Error('Expected exactly one ' + from);
    return source.replace(from, to);
}
const engine = 'src/BattleLab.Engine/';
const content = 'src/BattleLab.Content/';
const runtime = 'src/BattleLab.Runtime/';
const stores = await read('benchmarks/C10Stores.fs');
const probe = await read('benchmarks/C10LiveProbe.fs');
const stateFiles = [engine + 'BattleDomain.fs', engine + 'Battle.fs', engine + 'Damage.fs',
    engine + 'EffectEvaluator.fs', engine + 'TriggerEvaluator.fs', content + 'Search.fs',
    content + 'Content.fs', content + 'AnalysisAst.fs', 'src/BattleLab.Console/AnalysisExamples.fs',
    'src/BattleLab.Console/Program.fs'];
for (const file of stateFiles) {
    await edit(file, text => text
        .replace(/(\.Units\s*\|>\s*)Map\.(tryFind|exists|values|change|toSeq|map|filter)\b/g, '$1C10Units.$2')
        .replace(/Map\.(tryFind|containsKey) ([\w.]+) ([\w.]+\.Units)\b/g, 'C10Units.$1 $2 $3')
        .replace(/(\.Statuses\s*\|>\s*)Map\.(tryFind|toList|map)\b/g, '$1C10Statuses.$2')
        .replace(/Map\.(tryFind|containsKey|remove) ([\w.]+) ([\w.]+\.Statuses)\b/g, 'C10Statuses.$1 $2 $3')
        .replace(/Map\.add ([\w.]+) ([\w.]+) ([\w.]+\.Statuses)\b/g, 'C10Statuses.add $1 $2 $3'));
}
await edit(engine + 'BattleDomain.fs', text => {
    text = replace(text, '[<RequireQualifiedAccess>]\nmodule StatusInstance =', stores + '\n[<RequireQualifiedAccess>]\nmodule StatusInstance =');
    text = replace(text, 'Units: Map<string, BattleUnit>', 'Units: C10Table<BattleUnit>');
    text = replace(text, 'Statuses: Map<string, StatusInstance list>', 'Statuses: C10Table<StatusInstance list>');
    text = replace(text, 'Map.tryFind binding.Definition.Id statuses', 'C10Statuses.tryFind binding.Definition.Id statuses');
    return replace(text, 'let all statuses = statuses |> Map.values |> Seq.collect id',
        'let all (statuses: C10Table<StatusInstance list>) = statuses.Values |> Seq.collect id');
});
await edit(engine + 'Damage.fs', text =>
    replace(text, 'Units = Map.add target.Id (applyChanges main target) state.Units',
        'Units = C10Units.add target.Id (applyChanges main target) state.Units'));
await edit(engine + 'Battle.fs', text => {
    const patches = [
        ['Statuses = Map.empty', 'Statuses = C10Statuses.empty ()'],
        ['Units = Map.ofList units', 'Units = C10Units.ofList units'],
        ['Map.add target (Damage.applyChanges resolved latest) current.State.Units', 'C10Units.add target (Damage.applyChanges resolved latest) current.State.Units'],
        ['unit.Statuses |> StatusInstance.all |> Seq.exists (fun status -> status.Definition.BlocksAction)', 'C10Statuses.has 1uy unit.Statuses'],
        ['state.Units[actor].Statuses |> StatusInstance.all |> Seq.exists (_.Definition.SelectBasicSkillOnly)', 'C10Statuses.has 2uy state.Units[actor].Statuses'],
        ['unit.Statuses |> StatusInstance.all |> Seq.exists (fun status -> status.Definition.BlocksReactionSkills)', 'C10Statuses.has 4uy unit.Statuses'],
        ['unit.Statuses |> StatusInstance.all |> Seq.exists (fun status -> status.Definition.BlocksHealing)', 'C10Statuses.has 8uy unit.Statuses'],
        ['Statuses = retained', 'Statuses = C10Statuses.ofMap retained'],
        ['FollowUps: PendingReaction list', 'FollowUps: C10Pending<PendingReaction>'],
        ['Reactions: PendingReaction list', 'Reactions: C10Pending<PendingReaction>'],
        ['{ Action = action; ParentAction = origin\n                                                 QueuedWeakness = []; Trigger = None; Invocation = None } :: current.Reactions',
            'C10Pending.prepend { Action = action; ParentAction = origin; QueuedWeakness = []; Trigger = None; Invocation = None } current.Reactions'],
        ['reaction :: reserved.Reactions', 'C10Pending.prepend reaction reserved.Reactions'],
        ['execution.FollowUps |> List.exists', 'execution.FollowUps |> C10Pending.exists'],
        ['execution.Reactions\n        |> List.indexed', 'execution.Reactions\n        |> C10Pending.indexed'],
        ['List.rev current.FollowUps', 'C10Pending.reverse current.FollowUps'],
        ['List.removeAt index settled.Reactions', 'C10Pending.removeAt index settled.Reactions'],
        ['scheduled\n                    |> List.fold (fun (units: Map<string, BattleUnit>) entry ->\n                        Map.add entry.Id { units[entry.Id] with Gauge = entry.Gauge } units) next.Units',
            'C10Units.updateMany (fun (entry: CombatantState) -> entry.Id)\n                        (fun entry (unit: BattleUnit) -> { unit with Gauge = entry.Gauge }) scheduled next.Units']
    ];
    for (const [from, to] of patches) text = replace(text, from, to);
    return text.replaceAll('pending :: execution.FollowUps', 'C10Pending.prepend pending execution.FollowUps')
        .replaceAll('pending :: execution.Reactions', 'C10Pending.prepend pending execution.Reactions')
        .replaceAll('FollowUps = []', 'FollowUps = C10Pending.empty ()')
        .replaceAll('Reactions = []', 'Reactions = C10Pending.empty ()');
});
for (const file of stateFiles) {
    await edit(file, text => text.replace(/([\w.]+\.Units)\[([^\]\n]+)\]/g, '(C10Units.item ($2) $1)'));
}
await edit(runtime + 'BattleLab.Runtime.fsproj', text =>
    replace(text, '<Compile Include="Runtime.fs" />', '<Compile Include="C10LiveProbe.fs" />\n    <Compile Include="Runtime.fs" />'));
await edit(runtime + 'Runtime.fs', text => replace(text, '                    | "ping" ->',
    '                    | "research_c10" -> C10LiveProbe.run (load request) request\n                    | "ping" ->'));
await edit('src/BattleLab.Console/Program.fs', text =>
    text.replace(/Map\.containsKey (\w+|"\w+") (\(C10Units\.item [^\n]+\)\.Statuses)/g, 'C10Statuses.containsKey $1 $2'));
files.set(runtime + 'C10LiveProbe.fs', probe);

await mkdir(destination, { recursive: true });
for (const folder of ['src', 'contracts']) {
    await cp(folder, resolve(destination, folder), {
        recursive: true, filter: source => !['bin', 'obj'].includes(basename(source))
    });
}
for (const [path, text] of files) await writeFile(resolve(destination, path), text);
for (const project of ['src/BattleLab.Console/BattleLab.Console.fsproj', 'src/BattleLab.Wasm/BattleLab.Wasm.csproj']) {
    if (project.includes('.Wasm') && process.argv.includes('--native-only')) continue;
    const [verb, app] = project.includes('.Wasm') ? ['publish', project] : ['build', project];
    const child = spawnSync('dotnet', [verb, app, '-c', 'Release', '-p:NuGetAudit=false'], {
        cwd: destination, stdio: 'inherit'
    });
    if (child.status !== 0) process.exit(child.status ?? 1);
}
