namespace BattleLab.Content

open BattleLab.Engine

[<RequireQualifiedAccess>]
module RecordedPlan =
    let binding scope (actions: (string * ActionChoice) list) afterward =
        let actions =
            match scope with
            | PolicyScope.Actor id -> actions |> List.filter (fun (actor, _) -> actor = id)
            | _ -> actions
        { Scope = scope
          Policy = ActionPolicy.Dynamic(fun context ->
              let count =
                  Seq.append context.Prior.Actions context.SinceStart.Actions
                  |> Seq.filter (fun item -> ActionPolicy.inScope scope context.State item.ActorId)
                  |> Seq.length
              match List.tryItem count actions with
              | Some(actor, choice) when actor = context.Turn.ActorId -> ActionPolicy.Fixed choice
              | Some _ -> ActionPolicy.Filtered(fun _ -> false)
              | None -> afterward) }

    let restoreDecision count (scenario: Scenario) =
        if count < 0 || count > scenario.Actions.Length then Error "Prefix length is outside the recorded plan."
        else
            let rec replay index actions chosen events simulation =
                Scenario.advanceUntilInput simulation
                |> Result.mapError (sprintf "%A")
                |> Result.bind (fun (step, automatic) ->
                    match actions, step with
                    | [], InputRequired decision ->
                        Ok(decision, { Actions = List.rev chosen; Events = List.rev (automatic :: events) |> List.concat })
                    | (actor, _) :: _, InputRequired decision when actor <> decision.Action.Turn.ActorId ->
                        Error $"Action {index}: expected {actor}, but {decision.Action.Turn.ActorId} acquired the turn."
                    | (actor, choice) :: rest, InputRequired decision ->
                        Scenario.submit choice decision
                        |> Result.mapError (fun error -> $"Action {index} {actor}/{choice.SkillId}: {error}")
                        |> Result.bind (function
                            | TurnAdvanced(next, settled) ->
                                replay (index + 1) rest ({ ActorId = actor; Choice = choice } :: chosen) (settled :: automatic :: events) next
                            | _ -> Error $"Action {index} did not settle.")
                    | _ -> Error $"No decision after {index - 1} recorded actions.")
            Scenario.prepare scenario |> Result.bind (fun simulation ->
                replay 1 (List.take count scenario.Actions) [] [simulation.InitialEvents] simulation)
