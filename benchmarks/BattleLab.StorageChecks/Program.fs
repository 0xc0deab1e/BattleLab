open System
open System.Diagnostics
open System.IO
open System.Text.Json
open Microsoft.Data.Sqlite

type Aggregate =
    { Battles: int64
      Wins: int64
      Modeled: int64
      MissingBattles: int64
      ProbeBattles: int64
      WinsWithProbe: int64
      ReachedDeath: int64 }

let empty =
    { Battles = 0L; Wins = 0L; Modeled = 0L; MissingBattles = 0L
      ProbeBattles = 0L; WinsWithProbe = 0L; ReachedDeath = 0L }

let elapsed fn =
    let start = Stopwatch.GetTimestamp()
    let before = GC.GetAllocatedBytesForCurrentThread()
    let result = fn ()
    result, {| Ms = Stopwatch.GetElapsedTime(start).TotalMilliseconds
               AllocatedBytes = GC.GetAllocatedBytesForCurrentThread() - before |}

let measure file facts =
    let settings = SqliteConnectionStringBuilder(DataSource = file, Mode = SqliteOpenMode.ReadOnly)
    use connection = new SqliteConnection(settings.ToString())
    connection.Open()

    let run query read =
        use command = connection.CreateCommand()
        command.CommandText <- query
        use reader = command.ExecuteReader()
        read reader

    let functional () =
        run facts (fun reader ->
            let won = reader.GetOrdinal "won"
            let modeled = reader.GetOrdinal "modeled"
            let total = reader.GetOrdinal "total"
            let probe = reader.GetOrdinal "probe"
            let death = reader.GetOrdinal "firstDeath"
            let mutable sum = empty
            while reader.Read() do
                let victory, probed = reader.GetInt64 won, reader.GetInt64 probe > 0L
                sum <-
                    { Battles = sum.Battles + 1L; Wins = sum.Wins + victory
                      Modeled = sum.Modeled + reader.GetInt64 modeled
                      MissingBattles = sum.MissingBattles + (if reader.IsDBNull total then 1L else 0L)
                      ProbeBattles = sum.ProbeBattles + (if probed then 1L else 0L)
                      WinsWithProbe = sum.WinsWithProbe + (if probed then victory else 0L)
                      ReachedDeath = sum.ReachedDeath + (if reader.GetInt64 death >= 0L then 1L else 0L) }
            sum)

    let sql () =
        run ($"""select count(*), sum(won), sum(modeled), sum(total is null),
                        sum(probe > 0), sum(case when probe > 0 then won else 0 end), sum(firstDeath >= 0)
                 from ({facts})""") (fun reader ->
            if not (reader.Read()) then failwith "The benchmark must contain battles."
            { Battles = reader.GetInt64 0; Wins = reader.GetInt64 1; Modeled = reader.GetInt64 2
              MissingBattles = reader.GetInt64 3; ProbeBattles = reader.GetInt64 4
              WinsWithProbe = reader.GetInt64 5; ReachedDeath = reader.GetInt64 6 })

    let expected = sql ()
    if functional () <> expected then failwith "F# fold and SQL rollup disagree."
    let timings =
        [| for step in 0 .. 4 do
            let (left, a), (right, b) =
                if step % 2 = 0 then
                    let first = elapsed functional
                    first, elapsed sql
                else
                    let first = elapsed sql
                    elapsed functional, first
            if left <> expected || right <> expected then failwith "The measured queries changed."
            yield {| Functional = a; Sql = b |} |]
    let version = run "select sqlite_version()" (fun reader -> reader.Read() |> ignore; reader.GetString 0)
    {| Input = Path.GetFileName(Path.GetDirectoryName(Path.GetFullPath file)) + "/" + Path.GetFileName file; QueryResult = expected; Sqlite = version; Samples = timings |}

let inputs = Environment.GetCommandLineArgs() |> Array.skip 1
if inputs.Length = 0 then invalidArg "files" "Provide SQLite files produced by db01-compare.mjs."
let results =
    inputs |> Array.map (fun file ->
        let facts = File.ReadAllText(Path.Combine(Path.GetDirectoryName(Path.GetFullPath file), "db01-facts.sql"))
        measure file facts)
printfn "%s" (JsonSerializer.Serialize(
    {| Runtime = Environment.Version.ToString(); OS = Environment.OSVersion.ToString(); Runs = results |},
    JsonSerializerOptions(WriteIndented = true)))
