module BattleLab.Engine.Tests.BattleTests

open BattleLab.Engine
open NUnit.Framework

let private equal (expected: 'T) (actual: 'T) =
    Assert.That<'T>(actual, Is.EqualTo(box expected))

let private unwrap = function
    | Ok value -> value
    | Error error -> failwithf "Expected success, received %A" error

let private decision = function
    | AwaitAction value -> value
    | progress -> failwithf "Expected a decision, received %A" progress

let private completed = function
    | TurnCompleted(state, events, outcome) -> state, events, outcome
    | progress -> failwithf "Expected a completed turn, received %A" progress

let private participant id team gauge =
    { Combatant = { Id = id; Name = id; Speed = 100m; InitialGauge = gauge }
      Team = team
      MaxHp = 10; BattleType = None }

let private battle a b =
    Battle.initialize [ participant "a" "red" a; participant "b" "blue" b ] |> unwrap

[<Test>]
let battleAcceptsArbitraryTeamIdsAndRejectsThreeSides () =
    let left = participant "a" "expedition" 0m
    let right = participant "b" "sentinels" 0m
    equal (Error(InvalidTeamCount 3)) (Battle.initialize [left; right; participant "c" "rivals" 0m])
    equal Ongoing (Battle.initialize [left; right] |> unwrap |> Battle.outcome)
    equal (Victory "expedition") (Battle.initialize [left] |> unwrap |> Battle.outcome)

let private skill id targets = { SkillId = id; BurstLevel = 0; Targets = targets }
let private basic = skill "basic" []
let private other = skill "other" []
let private gauge = Rational.ofInt
let private effect operations : EffectStep = fun _ _ -> operations

let private noRules =
    { Choices = fun _ _ -> [ basic ]
      Effects = fun _ -> []
      ResolveTargets = fun _ action -> Some action.Choice.Targets
      OnEvent = fun _ _ _ -> [] }

let private start rules state =
    Battle.advance rules state |> unwrap |> decision

let private choose choice pending =
    Battle.resume choice pending |> unwrap |> completed

let private skillAction actor kind choice = PendingAction.create actor kind choice (UseSkill FromSkillEffect)
let private effectAction actor kind choice = PendingAction.create actor kind choice ExecuteEffect

let private actions events =
    events |> List.choose (function ActionStarted pending -> Some pending | _ -> None)

let private status turns blocks damage =
    { RemainingTurns = turns; BlocksAction = blocks; TurnStartDamage = damage }

[<Test>]
let restoringZeroGaugeOnlyReportsRecoveryAfterActiveBreak () =
    let initial = battle 100m 0m
    let rules = { noRules with Effects = fun _ -> [effect [RestoreWeaknessGauge "b"]] }
    for active in [false; true] do
        let target = { initial.Units["b"] with WeaknessGauge = Some { Current = 0; Maximum = 5 }; IsBreakActive = active }
        let restored = { initial with Units = Map.add "b" target initial.Units }
        let after, events, _ = restored |> start rules |> choose basic
        equal (Some { Current = 5; Maximum = 5 }, false) (after.Units["b"].WeaknessGauge, after.Units["b"].IsBreakActive)
        equal (if active then ["b"] else []) (events |> List.choose (function BreakRecovered id -> Some id | _ -> None))

[<Test>]
let boundedWeaknessRecoveryEmitsOnlyActualChanges () =
    let initial = battle 100m 0m
    let rules =
        { noRules with
            Effects = fun _ ->
                [ effect [ RecoverWeaknessGauge("b", 0)
                           RecoverWeaknessGauge("b", 3)
                           RecoverWeaknessGauge("b", System.Int32.MaxValue)
                           RecoverWeaknessGauge("b", 1) ] ] }
    let target = { initial.Units["b"] with WeaknessGauge = Some { Current = 2; Maximum = 8 } }
    let setup = { initial with Units = Map.add "b" target initial.Units }
    let after, events, _ = setup |> start rules |> choose basic
    equal (Some { Current = 8; Maximum = 8 }) after.Units["b"].WeaknessGauge
    equal [(2, 5); (5, 8)] (events |> List.choose (function
        | WeaknessGaugeChanged("b", before, after, Some _) -> Some(before, after)
        | _ -> None))
    equal [] (events |> List.choose (function BreakRecovered id -> Some id | _ -> None))

[<Test>]
let breakActivatesAfterEndEventsAndBeforeTheExtraTurn () =
    let initial = battle 100m 0m
    let target = { initial.Units["b"] with WeaknessGauge = Some { Current = 2; Maximum = 2 } }
    let setup = { initial with Units = Map.add "b" target initial.Units }
    let read (state: BattleState) = state.Units["b"].WeaknessGauge.Value.Current, state.Units["b"].IsBreakActive
    let rules =
        { noRules with
            Effects = fun _ ->
                [ fun state _ ->
                    if state.TurnsConsumed = 0L then
                        equal (2, false) (read state)
                        [ ReduceWeaknessGauge("b", 2); GrantExtraTurn "a" ]
                    else
                        equal (0, true) (read state)
                        [ RestoreWeaknessGauge "b" ]
                  fun state _ ->
                    if state.TurnsConsumed = 0L then equal (0, false) (read state)
                    [] ] }
    let next, events, _ = setup |> start rules |> choose basic
    let boundary = events |> List.choose (function
        | WeaknessGaugeChanged("b", 2, 0, Some _) -> Some "zero"
        | TurnEnded _ -> Some "turn ended"
        | BreakEntered "b" -> Some "break"
        | _ -> None)
    equal ["zero"; "turn ended"; "break"] boundary
    equal (0, true) (read next)
    let extra = start rules next
    equal Extra extra.Turn.Source
    let resumed, recovered, _ = choose basic extra
    equal (2, false) (read resumed)
    equal ["b"] (recovered |> List.choose (function BreakRecovered id -> Some id | _ -> None))

[<Test>]
let ``ordered hit results settle Luna gauges before the next normal turn`` () =
    let enemies = [ "b"; "c"; "d"; "e" ]
    let aoe = skill "aoe" enemies
    let initial =
        participant "a" "red" 100m
        :: (enemies |> List.map (fun id -> participant id "blue" (if id = "b" then 64m else 0m)))
        |> Battle.initialize
        |> unwrap

    let rules =
        { noRules with
            Choices = fun _ id -> if id = "a" then [ aoe ] else [ basic ]
            Effects = fun pending ->
                [ effect (pending.Choice.Targets |> List.map (fun id -> Damage(id, 1)))
                  fun state events ->
                      equal (gauge 100) state.Units["a"].Gauge
                      equal (gauge 64) state.Units["b"].Gauge
                      equal 9 state.Units["b"].Hp
                      let hits = events |> List.choose (function Hit(id, 1, 1) -> Some id | _ -> None)
                      equal enemies hits
                      [ ModifyGauge("a", gauge (25 * hits.Length)); ModifyGauge("b", gauge 50) ] ] }

    let next, events, outcome = initial |> start rules |> choose aoe
    equal Ongoing outcome
    equal [ skillAction "a" Selected aoe ] (actions events)
    equal (gauge 100) next.Units["a"].Gauge
    equal (gauge 114) next.Units["b"].Gauge
    let following = start rules next
    equal "b" following.Turn.ActorId
    equal (gauge 0) following.State.Time
    equal (gauge 114) following.State.Units["b"].Gauge

[<Test>]
let ``extra turns outrank gauge and can renew the single extra turn slot`` () =
    let rules =
        { noRules with
            Effects = fun _ ->
                [ fun state _ ->
                    match state.TurnsConsumed with
                    | 0L ->
                        [ ApplyStatus("a", "dot", status 3 false 2)
                          SetCooldown("a", "reserve", 4)
                          ModifyGauge("b", gauge 200)
                          GrantExtraTurn "a"
                          GrantExtraTurn "a" ]
                    | 1L -> [ GrantExtraTurn "a" ]
                    | _ -> [] ] }

    let first, _, _ = battle 0m 0m |> start rules |> choose basic
    let extra1 = start rules first
    equal { ActorId = "a"; Source = Extra } extra1.Turn
    equal (gauge 300) extra1.State.Units["b"].Gauge
    let second, _, _ = extra1 |> choose basic
    equal 2 second.Units["a"].Cooldowns["reserve"]
    equal (Some 1) second.Units["a"].Statuses["dot"].Head.RemainingTurns
    equal 8 second.Units["a"].Hp
    let extra2 = start rules second
    equal { ActorId = "a"; Source = Extra } extra2.Turn
    let third, _, _ = extra2 |> choose basic
    equal 3L third.Units["a"].TurnsConsumed
    equal 3L third.TurnsConsumed
    equal first.Time third.Time
    equal 6 third.Units["a"].Hp
    equal Map.empty third.Units["a"].Statuses
    equal None third.ExtraTurn
    equal "b" (start rules third).Turn.ActorId

[<Test>]
let ``blocked extra turn still consumes timers and notifies passives`` () =
    let passive = effectAction "b" Reaction (skill "passive" [])
    let rules =
        { noRules with
            Choices = fun _ id ->
                if id = "a" then [ basic ] else failwith "Unexpected decision"
            Effects = fun pending ->
                match pending.Kind with
                | Selected ->
                    [ effect
                        [ SetCooldown("a", "reserve", 3)
                          ApplyStatus("a", "stun", status 2 true 1)
                          GrantExtraTurn "a"
                          ApplyStatus("b", "buff", status 3 false 0) ] ]
                | Reaction -> [ effect [ SetCooldown("b", "passive", 4) ] ]
                | _ -> []
            OnEvent = fun state _ event ->
                match event with
                | TurnConsumed { Source = Extra } when state.TurnsConsumed = 2L -> [ passive ]
                | _ -> [] }

    let first, _, _ = battle 100m 99m |> start rules |> choose basic
    let after, events, _ = Battle.advance rules first |> unwrap |> completed
    equal [ passive ] (actions events)
    equal 2L after.Units["a"].TurnsConsumed
    equal 0L after.Units["b"].TurnsConsumed
    equal 9 after.Units["a"].Hp
    equal 1 after.Units["a"].Cooldowns["reserve"]
    equal Map.empty after.Units["a"].Statuses
    equal (gauge 0) after.Units["a"].Gauge
    equal (Some 3) after.Units["b"].Statuses["buff"].Head.RemainingTurns
    equal 4 after.Units["b"].Cooldowns["passive"]

[<Test>]
let ``follow-ups precede reactions and registered reactions recheck eligibility`` () =
    let follow = skillAction "a" FollowUp (skill "assist" [])
    let first = effectAction "a" Reaction (skill "disable" [])
    let cancelled = skillAction "b" Counter (skill "counter" [])
    let rules =
        { noRules with
            Effects = fun pending ->
                match pending.Kind with
                | Selected -> [ effect [ Damage("b", 1); QueueFollowUp("a", follow.Choice) ] ]
                | Reaction -> [ effect [ ApplyStatus("b", "stun", status 1 true 0) ] ]
                | _ -> []
            OnEvent = fun _ _ -> function Hit("b", 1, 1) -> [ first; cancelled ] | _ -> [] }

    let next, events, _ = battle 100m 100m |> start rules |> choose basic
    equal [ skillAction "a" Selected basic; follow; first ] (actions events)
    equal true (List.contains (ActionCancelled cancelled) events)
    equal 0L next.Units["b"].TurnsConsumed

[<Test>]
let ``a counter can kill the original actor without undoing the original skill`` () =
    let counter = skillAction "b" Counter (skill "counter" [ "a" ])
    let reply = skillAction "a" Counter (skill "reply" [ "b" ])
    let rules =
        { noRules with
            Effects = fun pending ->
                match pending.Kind with
                | Selected -> [ effect [ Damage("b", 2); ModifyGauge("b", gauge 15) ] ]
                | Counter -> [ effect [ Damage("a", 10) ] ]
                | _ -> []
            OnEvent = fun _ _ -> function
                | Hit("b", 2, 2) -> [ counter ]
                | Hit("a", 10, 10) -> [ reply ]
                | _ -> [] }

    let next, events, outcome = battle 100m 80m |> start rules |> choose basic
    equal [ skillAction "a" Selected basic; counter ] (actions events)
    equal true (List.contains (ActionCancelled reply) events)
    equal (Victory "blue") outcome
    equal 0 next.Units["a"].Hp
    equal 8 next.Units["b"].Hp
    equal (gauge 95) next.Units["b"].Gauge

[<Test>]
let ``decisions validate choices, replay identically and branch without mutation`` () =
    let rules =
        { noRules with
            Choices = fun _ _ -> [ basic; other ]
            Effects = fun pending ->
                if pending.Choice = basic then [ effect [ Damage("b", 10) ] ] else [] }

    let initial = battle 99m 90m
    let pending = start rules initial
    equal [ basic; other ] pending.Choices
    equal (Rational.ofDecimal 0.01m) pending.State.Time
    equal 0L pending.State.TurnsConsumed

    match Battle.resume (skill "invalid" []) pending with
    | Error(InvalidChoice _) -> ()
    | progress -> failwithf "Expected invalid choice, received %A" progress

    let killed, _, winning = choose basic pending
    let spared, _, ongoing = choose other pending
    equal (Victory "red") winning
    equal Ongoing ongoing
    equal 0 killed.Units["b"].Hp
    equal 10 spared.Units["b"].Hp
    equal 10 pending.State.Units["b"].Hp
    equal (choose basic pending) (choose basic (start rules initial))
    match Battle.advance rules killed |> unwrap with
    | BattleEnded(Victory "red") -> ()
    | progress -> failwithf "Expected victory, received %A" progress

[<Test>]
let ``queued revival after a team wipe can avert defeat`` () =
    let revive = effectAction "a" Reaction (skill "revive" [ "b" ])
    let rules =
        { noRules with
            Effects = fun pending ->
                if pending = revive then [ effect [ Revive("b", 3) ] ] else [ effect [ Damage("b", 10) ] ]
            OnEvent = fun state _ -> function
                | Died "b" ->
                    equal 0 state.Units["b"].Hp
                    [ revive ]
                | _ -> [] }

    let next, events, outcome = battle 100m 0m |> start rules |> choose basic
    equal Ongoing outcome
    equal 3 next.Units["b"].Hp
    equal [ Died "b"; Revived "b" ] (events |> List.filter (function Died _ | Revived _ -> true | _ -> false))

[<Test>]
let ``one action can wipe both teams and produce a draw`` () =
    let rules =
        { noRules with
            Effects = fun _ -> [ effect [ Damage("a", 10); Damage("b", 10) ] ]
            OnEvent = fun state _ event ->
                match event with
                | Died _ ->
                    equal true state.Units["a"].IsDead
                    equal true state.Units["b"].IsDead
                | _ -> ()
                [] }
    let next, events, outcome = battle 100m 0m |> start rules |> choose basic
    equal Draw outcome
    equal 2 next.Units.Count
    equal [ Died "a"; Died "b" ] (events |> List.filter (function Died _ -> true | _ -> false))

[<Test>]
let ``turn start death skips the decision and still ends the turn`` () =
    let rules =
        { noRules with
            Effects = fun _ -> [ effect [ ApplyStatus("a", "dot", status 2 false 10); GrantExtraTurn "a" ] ] }

    let first, _, _ = battle 100m 0m |> start rules |> choose basic
    let next, events, outcome = Battle.advance rules first |> unwrap |> completed
    equal (Victory "blue") outcome
    equal 2L next.Units["a"].TurnsConsumed
    equal [] (actions events)
    equal true (List.contains (Died "a") events)
    equal (gauge 0) next.Units["a"].Gauge

[<Test>]
let ``effect cooldown operations are distinct from the owner's turn tick`` () =
    let rules =
        { noRules with
            Effects = fun _ ->
                [ effect [ SetCooldown("b", "basic", 4); SetCooldown("b", "other", 3) ]
                  effect [ ReduceCooldown("b", "basic", 2); ResetCooldown("b", "other") ] ] }

    let first, _, _ = battle 100m 90m |> start rules |> choose basic
    equal (Map [ "basic", 2 ]) first.Units["b"].Cooldowns
    let next, _, _ = Battle.advance rules first |> unwrap |> completed
    equal (Map [ "basic", 1 ]) next.Units["b"].Cooldowns
    equal (Rational.ofDecimal 0.1m) next.Time

[<Test>]
let ``turn ending and consumption reactions run on opposite sides of the timer tick`` () =
    let ending = effectAction "a" Reaction (skill "ending" [])
    let consumed = effectAction "a" Reaction (skill "consumed" [])
    let rules =
        { noRules with
            Effects = fun pending ->
                match pending with
                | candidate when candidate = ending ->
                    [ effect [ SetCooldown("a", "before-tick", 2) ] ]
                | candidate when candidate = consumed ->
                    [ effect [ SetCooldown("a", "after-tick", 2); ModifyGauge("a", gauge 20) ] ]
                | _ -> []
            OnEvent = fun state _ event ->
                match event with
                | TurnEnding _ ->
                    equal 0L state.TurnsConsumed
                    [ ending ]
                | TurnConsumed _ ->
                    equal 1L state.TurnsConsumed
                    equal 1 state.Units["a"].Cooldowns["before-tick"]
                    equal (gauge 0) state.Units["a"].Gauge
                    [ consumed ]
                | _ -> [] }

    let next, events, _ = battle 100m 50m |> start rules |> choose basic
    equal [ skillAction "a" Selected basic; ending; consumed ] (actions events)
    equal 2 next.Units["a"].Cooldowns["after-tick"]
    equal (gauge 20) next.Units["a"].Gauge

[<Test>]
let ``overkill and a follow-up hit are recorded before the target dies once`` () =
    let assist = skill "assist" [ "b" ]
    let participants =
        [ participant "a" "red" 100m
          { participant "b" "blue" 0m with MaxHp = 100; BattleType = None } ]

    let rules =
        { noRules with
            Effects = fun pending ->
                match pending.Kind with
                | Selected ->
                    [ effect [ Damage("b", 150) ]
                      fun state events ->
                          equal 0 state.Units["b"].Hp
                          equal false state.Units["b"].IsDead
                          equal [ Hit("b", 150, 100) ] (events |> List.filter (function Hit _ -> true | _ -> false))
                          [ Revive("b", 50); QueueFollowUp("a", assist) ] ]
                | FollowUp ->
                    [ fun state _ ->
                        equal 0 state.Units["b"].Hp
                        equal false state.Units["b"].IsDead
                        [ Damage("b", 30) ] ]
                | _ -> [] }

    let next, events, outcome = Battle.initialize participants |> unwrap |> start rules |> choose basic
    let damageEvents =
        events |> List.filter (function Hit _ | Died _ | Revived _ -> true | _ -> false)
    equal [ Hit("b", 150, 100); Hit("b", 30, 0); Died "b" ] damageEvents
    equal true next.Units["b"].IsDead
    equal (Victory "red") outcome

[<Test>]
let ``turn consumption attacks reselect living targets after each settlement`` () =
    let mandate = effectAction "a" Reaction (skill "mandate" [ "b" ])
    let enemies = [ "b"; "c"; "d" ]
    let initial =
        participant "a" "red" 100m :: List.map (fun id -> participant id "blue" 0m) enemies
        |> Battle.initialize
        |> unwrap

    let rules =
        { noRules with
            Effects = fun pending ->
                match pending.Kind with
                | Selected -> [ effect [ Damage("b", 10) ] ]
                | Reaction -> [ effect (pending.Choice.Targets |> List.map (fun id -> Damage(id, 10))) ]
                | _ -> []
            ResolveTargets = fun state pending ->
                if pending = mandate then
                    enemies |> List.tryFind (fun id -> not state.Units[id].IsDead) |> Option.map List.singleton
                else Some pending.Choice.Targets
            OnEvent = fun state _ -> function
                | TurnConsumed _ ->
                    equal true state.Units["b"].IsDead
                    [ mandate; mandate; mandate ]
                | _ -> [] }

    let next, events, outcome = initial |> start rules |> choose basic
    let deaths = events |> List.choose (function Died id -> Some id | _ -> None)
    let targets = actions events |> List.choose (fun pending ->
        if pending.Kind = Reaction then Some pending.Choice.Targets else None)
    equal enemies deaths
    equal [ [ "c" ]; [ "d" ] ] targets
    equal true (List.contains (ActionCancelled mandate) events)
    equal (Victory "red") outcome
    enemies |> List.iter (fun id -> equal true next.Units[id].IsDead)

[<Test>]
let ``a dead unit can revive itself through its death reaction before defeat`` () =
    let revive =
        { effectAction "b" DeathReaction (skill "self-revive" [ "b" ]) with
            Eligibility = { ReactionEligibility.standard with Life = DeadOnly; RequiresAction = false } }
    let rules =
        { noRules with
            Effects = fun pending ->
                if pending = revive then
                    [ fun state _ ->
                        equal true state.Units["b"].IsDead
                        [ Revive("b", 5) ] ]
                else
                    [ effect [ ApplyStatus("b", "stun", status 2 true 0); Damage("b", 10) ] ]
            OnEvent = fun _ _ -> function Died "b" -> [ revive ] | _ -> [] }

    let next, events, outcome = battle 100m 0m |> start rules |> choose basic
    equal [ skillAction "a" Selected basic; revive ] (actions events)
    equal [ Died "b"; Revived "b" ] (events |> List.filter (function Died _ | Revived _ -> true | _ -> false))
    equal false next.Units["b"].IsDead
    equal 5 next.Units["b"].Hp
    equal Ongoing outcome

[<Test>]
let ``an endlessly rescheduled follow-up returns a deterministic turn error`` () =
    let rules =
        { noRules with
            Choices = fun _ _ -> [ basic; other ]
            Effects = fun pending ->
                if pending.Choice = basic then [ effect [ QueueFollowUp("a", basic) ] ] else [] }

    let pending = battle 100m 0m |> start rules
    let tryLoop () =
        match Battle.resume basic pending with
        | Error(PendingActionLimitExceeded(turn, limit)) ->
            equal pending.Turn turn
            Assert.That(limit, Is.Positive)
            turn, limit
        | progress -> failwithf "Expected pending action limit error, received %A" progress

    equal (tryLoop ()) (tryLoop ())
    let next, _, _ = choose other pending
    equal 1L next.TurnsConsumed
