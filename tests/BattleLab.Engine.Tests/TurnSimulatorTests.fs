module BattleLab.Engine.Tests.TurnSimulatorTests

open BattleLab.Engine
open NUnit.Framework

let private combatant id speed initialGauge =
    { Id = id
      Name = $"Combatant {id}"
      Speed = speed
      InitialGauge = initialGauge }

let private unwrap result =
    match result with
    | Ok value -> value
    | Error error -> failwithf "Expected success, received %A" error

let private assertEqual (expected: 'T) (actual: 'T) =
    Assert.That<'T>(actual, Is.EqualTo(box expected))

let private assertRatio numerator denominator (actual: Rational) =
    assertEqual (numerator, denominator) (actual.Numerator, actual.Denominator)

let private assertError expected result =
    match result with
    | Error actual -> assertEqual expected actual
    | Ok _ -> Assert.Fail($"Expected error {expected}.")

let private order (turns: Turn list) =
    turns |> List.map _.ActorId

let private gauges (snapshots: GaugeSnapshot list) =
    snapshots |> List.map _.Gauge

[<Test>]
let ``one combatant acts repeatedly with the same interval`` () =
    let turns = TurnSimulator.simulate 3 [ combatant "A" 50m 0m ] |> unwrap

    assertEqual [ "A"; "A"; "A" ] (order turns)
    assertEqual [ 1L; 2L; 3L ] (turns |> List.map _.Number)
    assertEqual (List.map Rational.ofInt [ 2; 4; 6 ]) (turns |> List.map _.Time)
    assertEqual (List.replicate 3 (Rational.ofInt 2)) (turns |> List.map _.Elapsed)
    assertEqual "Combatant A" turns[0].ActorName

[<Test>]
let ``two speeds reach a shared time and act in input order`` () =
    let turns =
        TurnSimulator.simulate 6 [ combatant "A" 200m 0m; combatant "B" 100m 0m ]
        |> unwrap

    assertEqual [ "A"; "A"; "B"; "A"; "A"; "B" ] (order turns)
    assertRatio 1I 1I turns[1].Time
    assertEqual turns[1].Time turns[2].Time
    assertRatio 0I 1I turns[2].Elapsed

[<Test>]
let ``three different speeds produce the expected recurring order`` () =
    let turns =
        TurnSimulator.simulate 9 [ combatant "A" 200m 0m; combatant "B" 150m 0m; combatant "C" 100m 0m ]
        |> unwrap

    assertEqual [ "A"; "B"; "A"; "C"; "B"; "A"; "A"; "B"; "C" ] (order turns)
    assertRatio 2I 3I turns[1].Time
    assertRatio 4I 3I turns[4].Time
    assertRatio 2I 1I turns[8].Time

[<Test>]
let ``eight equal speeds retain input order for simultaneous turns`` () =
    let ids = [ "H"; "G"; "F"; "E"; "D"; "C"; "B"; "A" ]
    let turns = ids |> List.map (fun id -> combatant id 100m 0m) |> TurnSimulator.simulate 9 |> unwrap

    assertEqual (ids @ [ "H" ]) (order turns)
    assertEqual (List.map Rational.ofInt [ 1; 0; 0; 0; 0; 0; 0; 0; 1 ]) (turns |> List.map _.Elapsed)

[<Test>]
let ``the initial gauge can let a slower combatant act first`` () =
    let turns =
        TurnSimulator.simulate 2 [ combatant "A" 100m 0m; combatant "B" 50m 75m ]
        |> unwrap

    assertEqual [ "B"; "A" ] (order turns)
    assertRatio 1I 2I turns[0].Time
    assertEqual (List.map Rational.ofInt [ 50; 100 ]) (gauges turns[0].Before)
    assertEqual (List.map Rational.ofInt [ 50; 0 ]) (gauges turns[0].After)

[<Test>]
let ``ready actors use highest gauge then input order and discard overshoot`` () =
    let actors =
        [ combatant "Z" 100m 100m
          combatant "Y" 1m 110m
          combatant "A" 200m 110m ]

    let turns = TurnSimulator.simulate 4 actors |> unwrap

    assertEqual [ "Y"; "A"; "Z"; "A" ] (order turns)
    assertEqual (List.map Rational.ofInt [ 100; 110; 110 ]) (gauges turns[0].Before)
    assertEqual (List.map Rational.ofInt [ 100; 0; 110 ]) (gauges turns[0].After)
    assertEqual (List.replicate 3 (Rational.ofInt 0)) (turns |> List.take 3 |> List.map _.Elapsed)
    assertRatio 1I 2I turns[3].Elapsed

[<Test>]
let ``equal fractional readiness is resolved exactly even across different speeds`` () =
    let turns =
        TurnSimulator.simulate 2 [ combatant "B" 7m 99m; combatant "A" 21m 97m ]
        |> unwrap

    assertEqual [ "B"; "A" ] (order turns)
    assertRatio 1I 7I turns[0].Elapsed
    assertEqual (List.map Rational.ofInt [ 100; 100 ]) (gauges turns[0].Before)
    assertRatio 0I 1I turns[1].Elapsed

[<Test>]
let ``a gauge just below the threshold still requires positive time`` () =
    let almostReady = 99.99999999999999999999999999m
    let turns =
        TurnSimulator.simulate 2 [ combatant "A" 1m almostReady; combatant "B" 1m 100m ]
        |> unwrap

    assertEqual [ "B"; "A" ] (order turns)
    assertRatio 0I 1I turns[0].Elapsed
    assertRatio 1I (pown 10I 26) turns[1].Elapsed
    assertRatio 100I 1I turns[1].Before[0].Gauge

[<Test>]
let ``smallest positive decimal speed advances time without overflow`` () =
    let turn = TurnSimulator.simulate 1 [ combatant "A" 0.0000000000000000000000000001m 0m ] |> unwrap |> List.head
    assertRatio (pown 10I 30) 1I turn.Time

[<Test>]
let ``maximum initial gauge stays exact until the ready actor resets it`` () =
    let turns =
        TurnSimulator.simulate 2 [ combatant "B" 1m 100m; combatant "A" 1m System.Decimal.MaxValue ]
        |> unwrap

    assertEqual [ "A"; "B" ] (order turns)
    assertRatio 79228162514264337593543950335I 1I turns[0].Before[1].Gauge
    assertRatio 0I 1I turns[0].After[1].Gauge

[<Test>]
let ``zero turns returns an empty history for valid inputs`` () =
    assertEqual ([]: Turn list) (TurnSimulator.simulate 0 [ combatant "A" 1m 0m ] |> unwrap)

[<Test>]
let ``invalid counts and combatant fields return specific errors`` () =
    let valid = combatant "A" 50m 0m
    assertError (InvalidTurnCount -1) (TurnSimulator.simulate -1 [ valid ])
    assertError (InvalidCombatantCount 0) (TurnSimulator.simulate 0 [])
    assertError (InvalidCombatantCount 9) (TurnSimulator.initialize (List.replicate 9 valid))
    assertError (MissingCombatantId 2) (TurnSimulator.initialize [ valid; { valid with Id = " " } ])
    assertError (MissingCombatantName "A") (TurnSimulator.initialize [ { valid with Name = "" } ])
    assertError (DuplicateCombatantId "A") (TurnSimulator.initialize [ valid; valid ])
    assertError (InvalidSpeed("A", 0m)) (TurnSimulator.initialize [ { valid with Speed = 0m } ])
    assertError (InvalidSpeed("A", -1m)) (TurnSimulator.initialize [ { valid with Speed = -1m } ])
    assertError (InvalidInitialGauge("A", -1m)) (TurnSimulator.initialize [ { valid with InitialGauge = -1m } ])

[<Test>]
let ``stepping and simulation preserve the input and produce deterministic turns`` () =
    let actors = [ combatant "A" 7m 11m; combatant "B" 11m 13m ]
    let initial = TurnSimulator.initialize actors |> unwrap
    let first, next = TurnSimulator.step initial |> unwrap
    let second, _ = TurnSimulator.step next |> unwrap
    let firstAgain, nextAgain = TurnSimulator.step initial |> unwrap
    let turns = TurnSimulator.simulate 100 actors |> unwrap

    assertEqual first firstAgain
    assertEqual next nextAgain
    assertEqual [ first; second ] (List.take 2 turns)
    assertEqual turns (TurnSimulator.simulate 100 actors |> unwrap)
    assertEqual [ 11m; 13m ] (actors |> List.map _.InitialGauge)

    for turn in turns do
        for before, after in List.zip turn.Before turn.After do
            assertEqual before.CombatantId after.CombatantId
            let expected = if before.CombatantId = turn.ActorId then Rational.ofInt 0 else before.Gauge
            assertEqual expected after.Gauge

    let isNondecreasing (previous: Turn, next: Turn) =
        previous.Time.Numerator * next.Time.Denominator <= next.Time.Numerator * previous.Time.Denominator

    Assert.That(List.pairwise turns |> List.forall isNondecreasing, Is.True)

[<Test>]
let ``a long simulation returns the requested number of turns`` () =
    let turns = TurnSimulator.simulate 25000 [ combatant "A" 3m 0m ] |> unwrap
    assertEqual 25000 (List.length turns)
    let last = List.last turns
    assertEqual 25000L last.Number
    assertRatio 2500000I 3I last.Time
