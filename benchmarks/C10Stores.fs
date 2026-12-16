// Inserted into the isolated engine immediately before StatusInstance's module.
// The product source tree is never edited by this experiment.
[<RequireQualifiedAccess>]
module C10Mode =
    let mutable indexedUnits = false
    let mutable smallStatuses = false
    let mutable recordStatuses = false
    let mutable rings = false
    let mutable masks = false
    let mutable counting = false
    let private operations = Array.zeroCreate<int64> 10
    let internal ticks = Array.zeroCreate<int64> 10
    let configure variant =
        indexedUnits <- variant = "units" || variant = "combined"
        smallStatuses <- variant = "statuses" || variant = "mask" || variant = "combined"
        recordStatuses <- variant = "status-record"
        rings <- variant = "queue" || variant = "combined"
        masks <- variant = "mask" || variant = "combined"
    let count slot amount =
        if counting then operations[slot] <- operations[slot] + amount
    let inline internal measure slot execute =
        if counting then
            let started = System.Diagnostics.Stopwatch.GetTimestamp()
            let result = execute ()
            ticks[slot] <- ticks[slot] + System.Diagnostics.Stopwatch.GetTimestamp() - started
            result
        else execute ()
    let reset () =
        System.Array.Clear operations
        System.Array.Clear ticks
    let counts () = Array.copy operations
    let milliseconds () = ticks |> Array.map (fun value -> 1000. * float value / float System.Diagnostics.Stopwatch.Frequency)

type private C10StatusRow<'Value> = { Key: string; Value: 'Value }

type C10Table<'Value> =
    private
    | Tree of Map<string, 'Value>
    | Indexed of Map<string, int> * string array * 'Value array
    | Small of struct (string * 'Value) array * byte
    | WithRecords of C10StatusRow<'Value> array
    member table.TryFind key =
        match table with
        | Tree rows -> Map.tryFind key rows
        | Indexed(index, _, values) -> Map.tryFind key index |> Option.map (fun offset -> values[offset])
        | Small(rows, _) ->
            rows |> Array.tryPick (fun struct (id, value) -> if id = key then Some value else None)
        | WithRecords rows -> rows |> Array.tryPick (fun row -> if row.Key = key then Some row.Value else None)
    member table.Item
        with get key =
            match table with
            | Tree rows -> rows[key]
            | Indexed(index, _, values) -> values[index[key]]
            | Small _ | WithRecords _ -> table.TryFind key |> Option.get
    member table.ContainsKey key = table.TryFind key |> Option.isSome
    member table.Count =
        match table with
        | Tree rows -> rows.Count
        | Indexed(_, keys, _) -> keys.Length
        | Small(rows, _) -> rows.Length
        | WithRecords rows -> rows.Length
    member table.Pairs =
        match table with
        | Tree rows -> Map.toSeq rows
        | Indexed(_, keys, values) -> keys |> Seq.mapi (fun offset key -> key, values[offset])
        | Small(rows, _) -> rows |> Seq.map (fun struct (id, value) -> id, value)
        | WithRecords rows -> rows |> Seq.map (fun row -> row.Key, row.Value)
    member table.Keys = table.Pairs |> Seq.map fst
    member table.Values = table.Pairs |> Seq.map snd
    interface System.Collections.Generic.IEnumerable<System.Collections.Generic.KeyValuePair<string,'Value>> with
        member table.GetEnumerator() =
            (table.Pairs |> Seq.map (fun (id, value) -> System.Collections.Generic.KeyValuePair(id, value))).GetEnumerator()
    interface System.Collections.IEnumerable with
        member table.GetEnumerator() =
            ((table :> seq<System.Collections.Generic.KeyValuePair<string,'Value>>).GetEnumerator()
             :> System.Collections.IEnumerator)

[<RequireQualifiedAccess>]
module C10Units =
    let ofMap rows = Tree rows
    let ofList rows =
        let ordered = Map.ofList rows
        if C10Mode.indexedUnits then
            let keys, values = Map.toArray ordered |> Array.unzip
            Indexed(keys |> Array.mapi (fun offset key -> key, offset) |> Map.ofArray, keys, values)
        else Tree ordered
    let tryFind key (table: C10Table<_>) =
        C10Mode.count 0 1L
        C10Mode.measure 0 (fun () -> table.TryFind key)
    let item key (table: C10Table<_>) =
        C10Mode.count 0 1L
        C10Mode.measure 0 (fun () -> table[key])
    let containsKey key table = tryFind key table |> Option.isSome
    let toSeq (table: C10Table<_>) = table.Pairs
    let values (table: C10Table<_>) = table.Values
    let exists predicate table = toSeq table |> Seq.exists (fun (id, item) -> predicate id item)
    let filter predicate table = toSeq table |> Seq.filter (fun (id, item) -> predicate id item) |> Map.ofSeq
    let map mapping table =
        match table with
        | Tree rows -> Tree(Map.map mapping rows)
        | Indexed(index, keys, values) ->
            Indexed(index, keys, values |> Array.mapi (fun i value -> mapping keys[i] value))
        | Small _ | WithRecords _ -> invalidOp "Expected unit storage."
    let private addCore key value table =
        C10Mode.count 1 1L
        match table with
        | Tree rows -> Tree(Map.add key value rows)
        | Indexed(index, keys, values) ->
            C10Mode.count 2 (int64 values.Length)
            let replaced = C10Mode.measure 2 (fun () -> Array.copy values)
            replaced[index[key]] <- value
            Indexed(index, keys, replaced)
        | Small _ | WithRecords _ -> invalidOp "Expected unit storage."
    let add key value table = C10Mode.measure 1 (fun () -> addCore key value table)
    let change key update (table: C10Table<_>) =
        match table with
        | Tree rows ->
            C10Mode.count 1 1L
            C10Mode.measure 1 (fun () -> Tree(Map.change key update rows))
        | _ ->
            match update (tryFind key table) with
            | Some value -> add key value table
            | None -> table
    let updateMany key update entries table =
        match table with
        | Indexed(index, keys, values) ->
            C10Mode.count 2 (int64 values.Length)
            let replaced = C10Mode.measure 2 (fun () -> Array.copy values)
            C10Mode.measure 1 (fun () ->
                for entry in entries do
                    let offset = index[key entry]
                    replaced[offset] <- update entry replaced[offset]
                    C10Mode.count 1 1L)
            Indexed(index, keys, replaced)
        | _ -> (table, entries) ||> List.fold (fun prior entry ->
            let id = key entry
            add id (update entry prior[id]) prior)

[<RequireQualifiedAccess>]
module C10Statuses =
    let private maskOf status =
        let definition = status.Definition
        (if definition.BlocksAction then 1uy else 0uy) |||
        (if definition.SelectBasicSkillOnly then 2uy else 0uy) |||
        (if definition.BlocksReactionSkills then 4uy else 0uy) |||
        (if definition.BlocksHealing then 8uy else 0uy)
    let private small rows =
        let mask =
            if C10Mode.masks then
                rows |> Array.fold (fun value (struct (_, instances)) ->
                    instances |> List.fold (fun acc status -> acc ||| maskOf status) value) 0uy
            else 0uy
        Small(rows, mask)
    let canonical map = Tree map
    let ofMap (map: Map<string, StatusInstance list>) =
        if C10Mode.smallStatuses then map |> Map.toArray |> Array.map (fun (id, row) -> struct (id, row)) |> small
        elif C10Mode.recordStatuses then map |> Map.toArray |> Array.map (fun (id, row) -> { Key = id; Value = row }) |> WithRecords
        else Tree map
    let empty () = ofMap Map.empty
    let tryFind key (table: C10Table<StatusInstance list>) =
        C10Mode.count 3 1L
        C10Mode.measure 3 (fun () -> table.TryFind key)
    let containsKey key table = tryFind key table |> Option.isSome
    let toList (table: C10Table<StatusInstance list>) = table.Pairs |> Seq.toList
    let map mapping (table: C10Table<StatusInstance list>) =
        match table with
        | Tree rows -> Map.map mapping rows
        | _ -> table.Pairs |> Seq.map (fun (id, value) -> id, mapping id value) |> Map.ofSeq
    let private updateRows keyOf key value rows =
        match Array.tryFindIndex (fun item -> keyOf item = key) rows with
        | Some index ->
            let copy = Array.copy rows
            copy[index] <- value
            copy
        | None ->
            let copy = Array.append rows [|value|]
            copy |> Array.sortInPlaceBy keyOf
            copy
    let private addCore key value table =
        C10Mode.count 4 1L
        match table with
        | Tree rows -> Tree(Map.add key value rows)
        | Small(rows, _) ->
            let replaced = C10Mode.measure 5 (fun () -> updateRows (fun struct (id, _) -> id) key (struct (key, value)) rows)
            C10Mode.count 5 (int64 replaced.Length)
            small replaced
        | WithRecords rows ->
            let replaced = C10Mode.measure 5 (fun () -> updateRows _.Key key { Key = key; Value = value } rows)
            C10Mode.count 5 (int64 replaced.Length)
            WithRecords replaced
        | Indexed _ -> invalidOp "Expected status storage."
    let add key value table = C10Mode.measure 4 (fun () -> addCore key value table)
    let private removeCore key table =
        C10Mode.count 4 1L
        match table with
        | Tree rows -> Tree(Map.remove key rows)
        | Small(rows, _) ->
            let replaced = C10Mode.measure 5 (fun () -> rows |> Array.filter (fun struct (id, _) -> id <> key))
            C10Mode.count 5 (int64 replaced.Length)
            small replaced
        | WithRecords rows ->
            let replaced = C10Mode.measure 5 (fun () -> rows |> Array.filter (fun row -> row.Key <> key))
            C10Mode.count 5 (int64 replaced.Length)
            WithRecords replaced
        | Indexed _ -> invalidOp "Expected status storage."
    let remove key table = C10Mode.measure 4 (fun () -> removeCore key table)
    let private hasCore flag (table: C10Table<StatusInstance list>) =
        C10Mode.count 6 1L
        match table with
        | Small(_, mask) when C10Mode.masks -> mask &&& flag <> 0uy
        | _ ->
            let hasFlag status =
                match flag with
                | 1uy -> status.Definition.BlocksAction
                | 2uy -> status.Definition.SelectBasicSkillOnly
                | 4uy -> status.Definition.BlocksReactionSkills
                | 8uy -> status.Definition.BlocksHealing
                | _ -> invalidArg (nameof flag) "Unknown status eligibility flag."
            table.Values |> Seq.collect id |> Seq.exists hasFlag
    let has flag table = C10Mode.measure 6 (fun () -> hasCore flag table)

type C10Pending<'T> =
    private
    | Linked of 'T list
    | Ring of 'T array * int * int

[<RequireQualifiedAccess>]
module C10Pending =
    let empty () = if C10Mode.rings then Ring([||], 0, 0) else Linked []
    let private ringIndex start length offset = (start + offset) % length
    let asSeq = function
        | Linked rows -> Seq.ofList rows
        | Ring(data, start, count) ->
            seq { for offset in 0 .. count - 1 do yield data[ringIndex start data.Length offset] }
    let private prependCore value queue =
        C10Mode.count 7 1L
        match queue with
        | Linked rows -> Linked(value :: rows)
        | Ring(data, start, count) when count < data.Length ->
            let copy = C10Mode.measure 9 (fun () -> Array.copy data)
            let offset = (start + data.Length - 1) % data.Length
            copy[offset] <- value
            C10Mode.count 9 (int64 data.Length)
            Ring(copy, offset, count + 1)
        | Ring(data, start, count) ->
            let copy = Array.zeroCreate (max 4 (2 * count))
            copy[0] <- value
            C10Mode.measure 9 (fun () ->
                for i in 0 .. count - 1 do copy[i + 1] <- data[ringIndex start data.Length i])
            C10Mode.count 9 (int64 count)
            Ring(copy, 0, count + 1)
    let prepend value queue = C10Mode.measure 7 (fun () -> prependCore value queue)
    let exists predicate = function
        | Linked rows -> List.exists predicate rows
        | queue -> asSeq queue |> Seq.exists predicate
    let indexed = function
        | Linked rows -> List.indexed rows
        | queue -> asSeq queue |> Seq.indexed |> Seq.toList
    let reverse = function
        | Linked rows -> List.rev rows
        | Ring(data, start, count) ->
            [for offset in count - 1 .. -1 .. 0 -> data[ringIndex start data.Length offset]]
    let private removeCore index queue =
        C10Mode.count 8 1L
        match queue with
        | Linked rows -> Linked(List.removeAt index rows)
        | Ring(data, start, count) ->
            let copy = C10Mode.measure 9 (fun () -> Array.copy data)
            for offset in index .. count - 2 do
                copy[ringIndex start copy.Length offset] <- copy[ringIndex start copy.Length (offset + 1)]
            copy[ringIndex start copy.Length (count - 1)] <- Unchecked.defaultof<_>
            C10Mode.count 9 (int64 copy.Length)
            Ring(copy, start, count - 1)
    let removeAt index queue = C10Mode.measure 8 (fun () -> removeCore index queue)
