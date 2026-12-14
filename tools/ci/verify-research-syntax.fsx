#r "FSharp.Compiler.Service.dll"
open FSharp.Compiler.CodeAnalysis
open FSharp.Compiler.Text
open System
open System.IO

let checker = FSharpChecker.Create()
let options = { FSharpParsingOptions.Default with SourceFiles = [||]; IsInteractive = true }
let files = fsi.CommandLineArgs |> Array.skip 1
let mutable errors = 0
for file in files do
    let parsed =
        checker.ParseFile(file, SourceText.ofString(File.ReadAllText file), { options with SourceFiles = [|file|] })
        |> Async.RunSynchronously
    if parsed.ParseHadErrors then
        for diagnostic in parsed.Diagnostics do
            eprintfn "%O" diagnostic
        errors <- errors + 1
if errors > 0 then exit 1
printfn "Syntax checked %d F# scripts." files.Length
