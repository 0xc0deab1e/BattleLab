#r "nuget: Microsoft.Diagnostics.Tracing.TraceEvent, 3.1.21"

open System
open System.IO
open System.Text.Json
open Microsoft.Diagnostics.Tracing.Etlx
open Microsoft.Diagnostics.Tracing.Parsers.Clr

let arguments = fsi.CommandLineArgs |> Array.skip 1
if arguments.Length = 0 then failwith "Usage: dotnet fsi benchmarks/runtime-profile-trace.fsx FILE.nettrace [FILE.nettrace ...]"

let rec frames (stack: TraceCallStack) = seq {
    if not (isNull stack) then
        let method = stack.CodeAddress.Method
        if not (isNull method) then yield method.FullMethodName
        yield! frames stack.Caller
}

let top limit (rows: seq<string * int64>) =
    rows |> Seq.groupBy fst
    |> Seq.map (fun (name, values) -> {| Name = name; Weight = Seq.sumBy snd values |})
    |> Seq.sortBy (fun row -> -row.Weight, row.Name)
    |> Seq.truncate limit |> Seq.toArray

let summarize file =
    let converted = TraceLog.CreateFromEventPipeDataFile file
    use trace = TraceLog.OpenOrConvert converted
    let cpu = ResizeArray<string array>()
    let allocation = ResizeArray<string array * string * int64>()
    let mutable cpuOutside = 0
    let mutable allocationOutside = 0
    for event in trace.Events do
        let sample = event.ProviderName = "Microsoft-DotNETCore-SampleProfiler"
        let alloc = event :? GCAllocationTickTraceData
        if sample || alloc then
            let stack = trace.GetCallStackForEvent event |> frames |> Seq.toArray
            // Skip FSI startup, fixture generation, and warmup on the same thread.
            if stack |> Array.exists (fun name -> name.Contains ".profileLoop(") then
                if sample then cpu.Add stack
                else
                    let tick = event :?> GCAllocationTickTraceData
                    allocation.Add(stack, tick.TypeName, tick.AllocationAmount64)
            elif sample then cpuOutside <- cpuOutside + 1
            else allocationOutside <- allocationOutside + 1
    if cpu.Count = 0 || allocation.Count = 0 then
        failwithf "No usable workload stacks: CPU %d/%d, allocation %d/%d, lost %d"
            cpu.Count cpuOutside allocation.Count allocationOutside trace.EventsLost
    let product (stack: string array) =
        stack |> Array.tryFind _.StartsWith("BattleLab.") |> Option.defaultValue "(unresolved or harness)"
    let families (stack: string array) =
        stack
        |> Array.filter _.StartsWith("BattleLab.")
        |> Array.map (fun name ->
            let signature = name.IndexOf '('
            if signature < 0 then name else name.Substring(0, signature))
        |> Array.distinct
    {| File = Path.GetFileName file; Lost = trace.EventsLost
       CpuSamples = cpu.Count; CpuOutsideWorkload = cpuOutside; AllocationTicks = allocation.Count
       AllocationOutsideWorkload = allocationOutside
       CpuInnermostProduct = cpu |> Seq.map (fun stack -> product stack, 1L) |> top 16
       CpuInclusiveProduct = cpu |> Seq.collect (fun stack -> families stack |> Seq.map (fun name -> name, 1L)) |> top 40
       AllocationInnermostProduct = allocation |> Seq.map (fun (stack, _, bytes) -> product stack, bytes) |> top 16
       AllocationTypes = allocation |> Seq.map (fun (_, name, bytes) -> name, bytes) |> top 16
       AllocationWeight = allocation |> Seq.sumBy (fun (_, _, bytes) -> bytes) |}

printfn "%s" (JsonSerializer.Serialize(Array.map summarize arguments, JsonSerializerOptions(WriteIndented = true)))
