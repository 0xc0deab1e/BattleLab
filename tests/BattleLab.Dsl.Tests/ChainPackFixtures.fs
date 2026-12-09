module BattleLab.Dsl.ChainPackFixtures

open System.IO
open System.Text.RegularExpressions
open BattleLab.Dsl

let private pack = Path.Combine(__SOURCE_DIRECTORY__, "../../content/packs/outerplane")
let private declaration = Regex(@"(?m)^\s*\(status ([^\s()]+)")
let private dependencies = Regex(@"(?m)^\s*; chain-dependencies: ([a-z0-9 -]+)\r?$")

// Pack manifests resolve these production dependencies. Small unit-test bundles
// historically load named files directly, so fill only the chain dependencies
// the authored unit declares. Preserve intentionally supplied test definitions.
let load (documents: (string * string) list) =
    let known =
        documents
        |> List.collect (fun (_, text) ->
            [ for m in declaration.Matches text -> m.Groups[1].Value ])
        |> Set.ofList
    let missing =
        documents
        |> List.collect (fun (_, text) ->
            [ for m in dependencies.Matches text do
                  yield! m.Groups[1].Value.Split(' ') |> Array.filter ((<>) "") ])
        |> Set.ofList
        |> Set.filter (fun id -> not (Set.contains id known))
        |> Set.toList
        |> List.map (fun id ->
            let path = Path.Combine(pack, "statuses", id + ".battle")
            path, File.ReadAllText path)
    Dsl.loadMany (documents @ missing)
