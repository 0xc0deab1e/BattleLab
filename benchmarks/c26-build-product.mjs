import { spawnSync } from 'node:child_process';
import { cp, mkdir, readFile, readdir, writeFile } from 'node:fs/promises';
import { basename, resolve, sep } from 'node:path';

const root = resolve(process.argv[2] ?? '.local/c26-product');
if (!root.startsWith(resolve('.local') + sep)) throw new Error('Use a directory under .local.');
const variants = ['baseline', 'mask'];
const selected = process.argv[3] ?? 'both';
if (!variants.includes(selected) && selected !== 'both') throw new Error('Expected baseline, mask, or both.');
const read = file => readFile(file, 'utf8').then(value => value.replaceAll('\r\n', '\n'));
function replace(source, from, to) {
    if (source.split(from).length !== 2) throw new Error('Expected one source match for ' + from);
    return source.replace(from, to);
}
const engine = 'src/BattleLab.Engine/';
const unrelatedStores = '\n[<RequireQualifiedAccess>]\nmodule C10Units =';
const statusesStart = '\n[<RequireQualifiedAccess>]\nmodule C10Statuses =';
const c10 = await read('benchmarks/C10Stores.fs');
const stores = c10.slice(0, c10.indexOf(unrelatedStores))
    .replace('let mutable smallStatuses = false', 'let smallStatuses = true')
    .replace('let mutable masks = false', 'let masks = true')
    .replace(/    let configure variant =[\s\S]*?(?=    let count slot)/, '')
    + c10.slice(c10.indexOf(statusesStart), c10.indexOf('\ntype C10Pending'));

const probe = `
    member this.MeasureStorage(request: string) =
        let before = GC.GetAllocatedBytesForCurrentThread()
        let timer = Stopwatch.GetTimestamp()
        let response = this.Handle request
        let elapsed = Stopwatch.GetElapsedTime(timer).TotalMilliseconds
        let allocation = GC.GetAllocatedBytesForCurrentThread() - before
        Projection.obj ["allocatedBytes", Projection.str (string allocation); "ms", Projection.floatNode elapsed
                        "response", JsonNode.Parse response]
        |> _.ToJsonString()
`;

for (const variant of variants.filter(variant => selected === 'both' || variant === selected)) {
    const directory = resolve(root, variant);
    await mkdir(directory, { recursive: true });
    for (const folder of ['src', 'contracts']) {
        await cp(folder, resolve(directory, folder), {
            recursive: true, filter: source => !['bin', 'obj'].includes(basename(source))
        });
    }
    async function edit(file, rewrite) {
        const path = resolve(directory, file);
        await writeFile(path, rewrite(await read(path)));
    }
    if (variant === 'mask') {
        const files = [engine + 'BattleDomain.fs', engine + 'Battle.fs', engine + 'Damage.fs', engine + 'EffectEvaluator.fs',
            'src/BattleLab.Content/AnalysisAst.fs', 'src/BattleLab.Console/Program.fs'];
        for (const item of await readdir(engine)) {
            if (item.endsWith('.fs') && !files.includes(engine + item)
                && /\.Statuses\b/.test(await read(engine + item))) files.push(engine + item);
        }
        for (const file of files) {
            await edit(file, text => text
                .replace(/(\.Statuses\s*\|>\s*)Map\.(tryFind|toList|map)\b/g, '$1C10Statuses.$2')
                .replace(/Map\.(tryFind|containsKey|remove) ([\w.]+) ((?:[\w.]+|\w+\.Units\["[^"]+"\])\.Statuses)\b/g, 'C10Statuses.$1 $2 $3')
                .replace(/Map\.add ([\w.]+) ([\w.]+) ([\w.]+\.Statuses)\b/g, 'C10Statuses.add $1 $2 $3')
                .replace(/Map\.containsKey ("[^"]+") ([\w.]+(?:\["[^"]+"\])?\.Statuses)\b/g, 'C10Statuses.containsKey $1 $2'));
        }
        await edit(engine + 'BattleDomain.fs', source => {
            const marker = '[<RequireQualifiedAccess>]\nmodule StatusInstance =';
            let text = replace(source, marker, stores + '\n' + marker);
            text = replace(text, 'Statuses: Map<string, StatusInstance list>', 'Statuses: C10Table<StatusInstance list>');
            text = replace(text, 'Map.tryFind binding.Definition.Id statuses', 'C10Statuses.tryFind binding.Definition.Id statuses');
            return replace(text, 'let all statuses = statuses |> Map.values |> Seq.collect id',
                'let all (statuses: C10Table<StatusInstance list>) = statuses.Values |> Seq.collect id');
        });
        await edit(engine + 'Battle.fs', source => {
            const substitutions = [
                ['Statuses = Map.empty', 'Statuses = C10Statuses.empty ()'],
                ['Statuses = retained', 'Statuses = C10Statuses.ofMap retained'],
                ['unit.Statuses |> StatusInstance.all |> Seq.exists (fun status -> status.Definition.BlocksAction)', 'C10Statuses.has 1uy unit.Statuses'],
                ['state.Units[actor].Statuses |> StatusInstance.all |> Seq.exists (_.Definition.SelectBasicSkillOnly)', 'C10Statuses.has 2uy state.Units[actor].Statuses'],
                ['unit.Statuses |> StatusInstance.all |> Seq.exists (fun status -> status.Definition.BlocksReactionSkills)', 'C10Statuses.has 4uy unit.Statuses'],
                ['unit.Statuses |> StatusInstance.all |> Seq.exists (fun status -> status.Definition.BlocksHealing)', 'C10Statuses.has 8uy unit.Statuses']
            ];
            return substitutions.reduce((text, [from, to]) => replace(text, from, to), source);
        });
    }
    await edit('src/BattleLab.Runtime/Runtime.fs', source => source + probe);
    await edit('src/BattleLab.Console/Program.fs', source => replace(source, '(session.Handle line)', '(session.MeasureStorage line)'));
    await edit('src/BattleLab.Wasm/Program.cs', source => replace(source, 'Session.Handle(request)', 'Session.MeasureStorage(request)'));
    for (const [verb, project] of [['build', 'BattleLab.Console'], ['publish', 'BattleLab.Wasm']]) {
        if (project === 'BattleLab.Wasm' && process.argv.includes('--native-only')) continue;
        const build = spawnSync('dotnet', [verb, 'src/' + project, '-c', 'Release', '-p:NuGetAudit=false', '--ignore-failed-sources'],
            { cwd: directory, stdio: 'inherit' });
        if (build.status !== 0) process.exit(build.status ?? 1);
    }
}
