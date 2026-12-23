namespace BattleLab.Runtime

open System
open System.Text
open System.Text.Json
open System.Text.Json.Nodes
open BattleLab.Outerplane
open BattleLab.Content

module internal OuterplaneImport =
    open Projection

    let private limits =
        use stream = System.Reflection.Assembly.GetExecutingAssembly().GetManifestResourceStream("BattleLab.Runtime.import-limits.json")
        use json = JsonDocument.Parse(stream)
        [ "maxFiles"; "maxFileBytes"; "maxTotalBytes"; "maxRequestChars" ]
        |> List.map (fun key -> key, json.RootElement.GetProperty(key).GetInt32())
        |> Map.ofList

    let maxRequestChars = limits["maxRequestChars"]

    // Each key is (base definition, optional fusion definition). A fused instance requires its own mapping.
    let private definitions =
        Map [ (2000110, None), ("mystic-sage-ame", ["repent"; "time-of-enlightenment"; "sacred-paw"])
              (2000050, None), ("flamberge", ["like-a-fierce-whirlwind"; "like-a-peaceful-forest"; "like-a-noble-mountain"])
              (2000125, None), ("santa-sweetheart-luna", ["santa-cannon"; "santas-spree"; "gifty-holiday"])
              (2000123, None), ("aisla", ["fierce-introduction"; "simple-solution"; "temnein-ton-desmon"])
              (2000080, None), ("tamamo-no-mae", ["reign-of-terror"; "nirvanas-inferno"; "eternal-enlightenment"])
              (2000101, None), ("skadi", ["close-range-fire"; "mid-range-acrobatic-shooting"; "voltaic-arrowstorm"])
              (2000114, None), ("midnight-rush-skadi", ["hit-and-hit"; "sweetie-driver"; "catch-me-if-you-can"])
              (2000119, None), ("demiurge-luna", ["heavens-fall"; "abraxas"; "moonlight-heralding-dawn"])
              (2000056, None), ("notia", ["nimble-dance"; "swift-support"; "crystalline-waltz"])
              (2000065, None), ("ame", ["blooming"; "pruning"; "flower-charm"])
              (2000066, None), ("charlotte", ["secure-the-culprit"; "thinking-time"; "found-the-culprit"])
              (2000027, None), ("faenan", ["luster-explosion"; "healing-prayer"; "lunar-protection"])
              (2000034, None), ("fenrir", ["wolf-kings-fangs"; "cowards-must-die"; "finish-them"])
              (2000055, None), ("aer", ["whatever"; "to-the-beach"; "gone-surfing"])
              (2000043, Some 2700043), ("core-fusion-eternal", ["peaceful-death"; "guiding-lantern"; "death-sentence"])
              (2000100, None), ("demiurge-delta", ["code-purifier"; "code-icarus"; "code-reverse"])
              (2000011, None), ("lily", ["snow-rabbit-pursuit"; "fox-hunt"; "bear-hunt"])
              (2000029, None), ("laine", ["hail-mother-nature"; "destroy-civilization"; "blooming-poison"])
              (2000118, None), ("lambda", ["cool-off-please"; "tidal-wave-incoming"; "neptune-deploy"])
              (2000075, None), ("demiurge-vlada", ["twin-mega-cannon"; "crush-gear"; "destruction-blade"])
              (2000037, None), ("veronica", ["battlefield-commander"; "commanders-resolve"; "endurance-cannon"])
              (2000026, None), ("yuri", ["i-cant-do-it"; "no-i-really-cant"; "yiiiiiiiiikes"])
              (2000025, None), ("beth", ["scissor-alert"; "surprise"; "gift-for-you"])
              (2000059, None), ("demiurge-astei", ["the-gods-in-heaven"; "the-people-on-earth"; "sanctuary-for-all"])
              (2000058, None), ("astei", ["the-stars-in-heaven"; "the-flowers-on-earth"; "the-love-in-our-hearts"])
              (2000021, None), ("hanbyul-lee", ["max-heart-catch"; "splash-star"; "twinkle-twinkle"])
              (2000010, None), ("idith", ["triple-slash"; "antipathy"; "noble-swordcraft"])
              (2000037, Some 2700037), ("core-fusion-veronica", ["resolute-command"; "sword-destroyer"; "guardian-sword-of-the-kingdom"])
              (2000070, None), ("epsilon", ["killing-machine"; "automaton-of-rupture"; "the-world-is-ours"])
              (2000106, None), ("summer-knights-dream-ember", ["dolphin-charge"; "master-spike"; "sudden-strike"])
              (2000063, None), ("demiurge-drakhan", ["conquerors-fang"; "doom-heralding-cry"; "dragon-rulers-breath"])
              (2000007, None), ("alpha", ["wailing-rhapsody"; "valiant-concerto"; "night-at-the-opera"])
              (2000013, None), ("dolly", ["i-sleepwalk"; "still-drowsy"; "sweet-dreams"])
              (2000017, None), ("claire", ["piercing-tentacle"; "prayer"; "quo-vadis"])
              (2000084, None), ("monad-eva", ["moving-clockwork"; "time-dilation"; "a-wish-for-you"])
              (2000097, None), ("ryu-lion", ["surge"; "aero-mana"; "luminous-wind"])
              (2000098, None), ("liselotte", ["imitation-meteor"; "stellar-blessing"; "astra-luminous"])
              (2000018, None), ("philia", ["just-the-two-of-us"; "the-apple-of-your-eye"; "out-of-my-way"])
              (2000030, None), ("kate", ["hiya"; "let-the-forging-begin"; "walk-off-grand-slam"])
              (2000121, None), ("heatwave-cop-delta", ["delta-wave"; "freeze"; "ride-or-die"])
              (2000016, None), ("tanya", ["split-boulders"; "break-surface"; "terminate-protection"])
              (2000113, None), ("primine", ["last-warning"; "grant-mercy"; "heavenly-punishment"])
              (2000005, None), ("lisha", ["meow-meow-zap"; "lightning-bolt"; "meowteor-shower"])
              (2000005, Some 2700005), ("core-fusion-lisha", ["swoosh-zap"; "fierce-lightning-storm"; "walpurgis-light"])
              (2000003, None), ("snow", ["frigid-hail-fire"; "ice-chunk"; "frostblow"])
              (2000003, Some 2700003), ("core-fusion-snow", ["icicle-arrow"; "snow-break"; "glacial-rain"])
              (2000046, None), ("rico", ["investment-shot"; "financial-therapy"; "settling-the-balance"])
              (2700019, None), ("resonance-rin", ["falling-moon"; "one-blade-moon-slash"; "the-one-true-sword-path"])
              (2000051, None), ("orox", ["shoulder-tackle"; "sturdy-body"; "pressure-festival"])
              (2000052, None), ("sigma", ["beam-sword"; "homing-laser"; "launcher-strike"])
              (2000081, None), ("maxie", ["playing-with-fire"; "together-as-one"; "little-sister-attack"])
              (2000012, None), ("valentine", ["trigger-happy"; "lucky-or-die"; "my-bloody-valentine"])
              (2000014, None), ("marian", ["passing-through"; "welcome"; "tea-service"])
              (2000019, None), ("rin", ["requiem"; "shura-slash"; "doujikiri-yasutsuna"])
              (2000004, None), ("iris", ["twin-fireball"; "flame-blast"; "elemental-burst"])
              (2000082, None), ("roxie", ["chilling-isnt-it"; "help-me-sis"; "twin-tornado"])
              (2000031, None), ("cindy", ["shooting-crystal"; "shine-crystal"; "storm-crystal"])
              (2000033, None), ("adelie", ["sardines-for-dinner"; "delicious-squid"; "captain-ready"])
              (2000006, None), ("sofia", ["lunge"; "quick-assault"; "noble-strike"])
              (2000038, None), ("shu", ["dropping-the-beat"; "lets-get-the-party-started"; "its-party-time"])
              (2000068, None), ("dahlia", ["icicle-lance"; "absolute-zero"; "diamond-dust"])
              (2000009, None), ("eva", ["firing-lens"; "healing"; "generating-boundary"])
              (2000074, None), ("dianne", ["hubby-captured"; "not-letting-you-go"; "blessed-wedding-road"])
              (2000096, None), ("ais-wallenstein", ["swift-strike"; "tempest"; "gale-of-sword-princess"])
              (2000043, None), ("eternal", ["feast-of-the-dead"; "fools-paradise"; "cannot-live-forever"])
              (2000057, None), ("sterope", ["shatter"; "begin-the-crusade"; "fight-ferociously"])
              (2000087, None), ("rey", ["blade-dance"; "pulse-release"; "faster-than-bullets"])
              (2000024, None), ("naru-kang", ["hurricane-combo"; "typhoon-kick"; "cyclone-change"])
              (2000077, None), ("kappa", ["merciless-assault"; "exile"; "desert-wrath"])
              (2000047, None), ("lyla", ["stardust"; "united-hearts"; "guiding-light"])
              (2000044, None), ("laplace", ["aqua-sphere"; "waterspout"; "grand-bleu-punishment"])
              (2000042, None), ("leo", ["justices-quad-strike"; "courageous-protection"; "loving-justice-dive"])
              (2000023, None), ("saeran", ["power-of-light"; "gaze-upon-us"; "arise"])
              (2000002, None), ("vera", ["dark-slash"; "dark-devil-dance"; "dark-rulers-slash"])
              (2000054, None), ("mene", ["shark-attack"; "sharks-are-friends"; "wakey-wakey"])
              (2000088, None), ("hilde", ["leave-it-to-me"; "come-here-hound"; "for-pandemonium"])
              (2000036, None), ("tio", ["simple-self-defense"; "basic-first-aid"; "this-shot-wont-hurt"])
              (2000108, None), ("viella", ["time-for-treatment"; "frail-but-deadly"; "pain-is-truth"])
              (2000122, None), ("titia", ["perfect-rebuttal"; "incisive-reasoning"; "closing-argument"])
              (2000022, None), ("noa", ["kaizer-knuckle"; "kaizer-cannon"; "noa-kaizer-x"])
              (2000071, None), ("kanon", ["raging-wind-kick"; "worthy-opponent"; "adamantine-fist"])
              (2000060, None), ("tamara", ["fire-and-reposition"; "smoke-screen"; "maximum-range-fire"])
              (2000048, None), ("ritri", ["double-thump-smash"; "ritri-will-protect-you"; "triple-thump-smash"])
              (2000001, None), ("k", ["shield-rush"; "sliding-uppercut"; "raging-storm"])
              (2000103, None), ("luna", ["moonlight-slash"; "heros-emergence"; "someday-i-will-reach-the-moon"])
              (2000105, None), ("fran", ["surefire-headshot"; "dopamine-boost"; "hidden-event"])
              (2000107, None), ("fortuna", ["execution-of-discipline"; "virtuss-due"; "fate-of-the-traitor"])
              (2000116, None), ("anarky", ["freedom-of-expression"; "uncontainable-inspiration"; "love-and-freedom"])
              (2000117, None), ("eris", ["know-your-place"; "youre-fired"; "brutal-performance-review"])
              (2000124, None), ("demiurge-lambda", ["cutting-laser"; "maximum-depth"; "spear-of-the-deep"])
              (2000129, None), ("demiurge-saeran", ["carve-the-scar"; "demon-god-descent"; "authority-of-pain"])
              (2700021, None), ("resonance-hanbyul-lee", ["angel-attack"; "star-shine"; "sparkling-spectrum"])
              (2700035, None), ("resonance-eliza", ["heart-harvest"; "blood-levy"; "blood-feast"])
              (2000056, Some 2700056), ("core-fusion-notia", ["gale-sword"; "crystal-surge"; "sanctuary-guardian"])
              (2000070, Some 2700070), ("core-fusion-epsilon", ["efficient-cleanup"; "victory-spell"; "planet-purification-protocol"])
              (2000102, None), ("omega-nadja", ["feeding-frenzy"; "species-extinction-protocol"; "end-of-protoform"])
              (2000109, None), ("gnosis-viella", ["piercing-pleasure"; "surging-domain"; "cocoon-of-rebirth"])
              (2000111, None), ("monad-iota", ["eradicate-creation"; "descent-of-the-solar-deity"; "code-ra"])
              (2000112, None), ("gnosis-domine", ["fading-light"; "will-of-the-shattered-world"; "return-to-origin"])
              (2000069, None), ("iota", ["code-khepri"; "code-medjed"; "code-anubis"])
              (2000072, None), ("edelweiss", ["ninja-variety-combo"; "elven-kuji-in"; "ninja-waterspout"])
              (2000073, None), ("vlada", ["soldiers-poem"; "path-of-glory"; "apocalypse"])
              (2000076, None), ("bryn", ["fan-service-time"; "lovely-solo"; "dream-stage"])
              (2000078, None), ("fatal", ["death-acrobatics"; "veil-of-night"; "requiem-serket"])
              (2000079, None), ("kuro", ["friend-spotted"; "not-sleepy-yet"; "necromancer-play"])
              (2000085, None), ("poolside-trickster-regina", ["sparkling-water-bomb"; "surprise-sand-castle"; "grand-summer-escape"])
              (2000086, None), ("kitsune-of-eternity-tamamo-no-mae", ["foxfire-in-bloom"; "butterfly-bite"; "all-things-like-a-dream"])
              (2000089, None), ("caren", ["refute-theory"; "disassembly-analysis"; "final-summary"])
              (2000090, None), ("gnosis-dahlia", ["cruel-torture"; "untouchable-one"; "final-winter"])
              (2000091, None), ("gnosis-nella", ["false-grace"; "edict-of-salvation"; "i-alone-am-exalted"])
              (2000092, None), ("gnosis-beth", ["binding-hatred"; "painful-frame"; "blood-punishment"])
              (2000093, None), ("holy-nights-blessing-dianne", ["santa-appears"; "gift-barrage"; "winter-night-blessing"])
              (2000094, None), ("ember", ["ember-charge"; "burn-injustice"; "blaze-like-fire"])
              (2000095, None), ("bell-cranel", ["swift-link"; "hestias-cheer"; "argo-vesta"])
              (2000099, None), ("delta", ["delta-burst"; "machine-gun-fist"; "forbidden-technique"])
              (2000008, None), ("rhona", ["rose-slash"; "tidal-wave"; "end-of-world"])
              (2000020, None), ("alice", ["dormouse-whiskers"; "hatters-teacup"; "alice-in-wonderland"])
              (2000028, None), ("maxwell", ["flash-of-rupture"; "mana-converter"; "all-mages-rejoice"])
              (2000032, None), ("parti", ["lunch-special"; "high-heat-stir-fry"; "fine-dining"])
              (2000035, None), ("eliza", ["heart-seeker"; "bloody-roar"; "bloody-tyrant"])
              (2000039, None), ("stella", ["equal-judgment"; "steadfast-vow"; "unforgivable-sinner"])
              (2000040, None), ("mero", ["vroom-dead"; "chainsaw-girl"; "mersha-massacre"])
              (2000041, None), ("pesketh", ["wire-bind"; "wire-blitz"; "grieving-orpheus"])
              (2000045, None), ("bleu", ["splash"; "diligent-worker"; "water-ball"])
              (2000049, None), ("guizam", ["spear-barrage"; "blitz-commanders-spite"; "painful-demise"])
              (2000053, None), ("demiurge-stella", ["flight-of-abraxas"; "merciless-god"; "the-world-is-mine"])
              (2000061, None), ("christina", ["voice-of-a-songbird"; "bursting-patriotism"; "perforator"])
              (2000062, None), ("drakhan", ["dragon-tusk"; "burning-fist"; "conquering-dragon-meteor-fist"])
              (2000064, None), ("akari", ["saikashuu-gunnery"; "barrier-of-ryouran"; "juzumaru-tsunetsugu"])
              (2000067, None), ("regina", ["magicians-choice"; "its-checkmate"; "the-show-must-go-on"])
              (2000015, None), ("francesca", ["pretzel"; "pilgrimage"; "nine-inch-nails"])
              (2000083, None), ("nella", ["fiends-courtesy"; "oath-of-darkness"; "coronation"]) ]

    // Outerpedia GV 1.11.801 equipment/talisman.json and equipment/families.json.
    // Keys are definition IDs, not account item UIDs. 950xx variants share the
    // same battle passives as the associated 6-star definition.
    let private talismanDefinitions =
        [ "talisman-executioners-charm", [(4, [10001]); (5, [10101]); (6, [10201])]
          "talisman-gladiators-charm", [(4, [10002]); (5, [10102]); (6, [10202])]
          "talisman-rogues-charm", [(4, [10003]); (5, [10103]); (6, [10203])]
          "talisman-sages-charm", [(4, [10004]); (5, [10104]); (6, [10204])]
          "talisman-prophets-charm", [(4, [10005]); (5, [10105]); (6, [10205])]
          "talisman-saints-charm", [(4, [10006]); (5, [10106]); (6, [10206])]
          "talisman-tacticians-charm", [(4, [10007]); (5, [10107]); (6, [10207; 95001; 95011; 95021; 95031; 95041; 95051; 95061; 95071; 95081])]
          "talisman-assassins-charm", [(4, [10008]); (5, [10108]); (6, [10208; 95002; 95012; 95022; 95032; 95042; 95052; 95062; 95072; 95082])]
          "talisman-mages-charm", [(4, [10009]); (5, [10109]); (6, [10209; 95003; 95013; 95023; 95033; 95043; 95053; 95063; 95073; 95083])]
          "talisman-vanguards-charm", [(4, [10010]); (5, [10110]); (6, [10210; 95004; 95014; 95024; 95034; 95044; 95054; 95064; 95074; 95084])]
          "talisman-undertakers-charm", [(4, [10011]); (5, [10111]); (6, [10211; 95005; 95015; 95025; 95035; 95045; 95055; 95065; 95075; 95085])]
          "talisman-powerful-adventurers-talisman", [(6, [10996])]
          "talisman-sharp-adventurers-talisman", [(6, [10997])]
          "talisman-of-hubris", [(5, [10998])]
          "talisman-progenitors-charm", [(5, [10999])] ]
        |> List.collect (fun (id, ranks) ->
            ranks |> List.collect (fun (stars, rawIds) -> rawIds |> List.map (fun rawId -> rawId, (id, stars))))
        |> Map.ofList

    let private diagnostic (item: Diagnostic) =
        obj ["code",str item.Code; "impact",str (string item.Impact)]

    let private number (value: Nullable<int>) = optional intNode (Option.ofNullable value)
    let private strOrNull value = if isNull value then null else str value

    let private mapping (character: CharacterInstance) =
        Map.tryFind (character.DefinitionId, Option.ofNullable character.FusionDefinitionId) definitions

    let contentId character = mapping character |> Option.map fst

    let equippedGear (tables: StaticData) (items: ItemInstance seq) =
        items |> Seq.sortBy _.Id
        |> Seq.map (fun item -> item, tables.FindEquipment item.DefinitionId, tables.EnhancementLevel item)
        |> Seq.toList

    let private effectsFromDefinitions (character: CharacterInstance) (gear: (int * EquipmentIdentity * Nullable<int> * Nullable<int>) list) =
            let exclusiveEquipment, exclusiveRanks =
                match mapping character, gear |> List.filter (fun (_, definition, _, _) -> not (isNull definition) && definition.Slot = "exclusive") with
                | Some(id, _), [(rawId, definition, level, _)] when level.HasValue &&
                    (rawId = character.EffectiveDefinitionId ||
                     (id = "core-fusion-lisha" && rawId = 2000005)) ->
                    // Core Fusion Lisha may equip the original Cleaning Brush in the same exclusive slot.
                    let baseId = if id = "core-fusion-lisha" && rawId = 2000005 then "lisha-ee" else id + "-ee"
                    let gates = if level.Value >= 10 then [baseId; baseId + "-plus10"] else [baseId]
                    let ranks =
                        [baseId, { Enhancement = Some level.Value; Breakthrough = None
                                   Stars = if definition.Stars > 0 then Some definition.Stars else None }]
                    gates, ranks
                | _ -> [], []
            let talismanEquipment, talismanRanks =
                // StaticData's original Ooparts slot and the descriptive alias identify the same slot.
                // A colliding slot must not arbitrarily choose an item, even across aliases.
                let isTalisman (_, definition: EquipmentIdentity, _, _) =
                    not (isNull definition) && (definition.Slot = "ooparts" || definition.Slot = "talisman")
                match gear |> List.filter isTalisman with
                | [(rawId, definition, level, _)] ->
                    match Map.tryFind rawId talismanDefinitions with
                    | Some(id, stars) when definition.Stars = stars ->
                        let rank = { Stars = Some stars; Enhancement = Option.ofNullable level; Breakthrough = None }
                        [id], [id, rank]
                    | _ -> [], []
                | _ -> [], []
            let normalRanks =
                gear |> List.filter (fun (_, definition, _, _) ->
                    not (isNull definition) && NormalEquipmentPassives.IsNormalSlot definition.Slot)
                |> List.groupBy (fun (_, definition, _, _) -> definition.Slot)
                |> List.sortBy fst
                |> List.choose (function
                    // A contradictory known talisman ID is not a normal item; keep
                    // the slot collision check before rejecting the inconsistent identity.
                    | slot, [(rawId, definition, level, tier)] when not (Map.containsKey rawId talismanDefinitions) ->
                        Some(NormalEquipmentPassives.EquipmentId(slot, rawId),
                             { Stars = if definition.Stars > 0 then Some definition.Stars else None
                               Enhancement = Option.ofNullable level
                               Breakthrough = Option.ofNullable tier |> Option.filter (fun n -> n >= 0 && n <= 4) })
                    | _ -> None)
            exclusiveEquipment, talismanEquipment, List.map fst normalRanks, exclusiveRanks @ talismanRanks @ normalRanks

    let equippedEffects (character: CharacterInstance) (gear: (ItemInstance * EquipmentIdentity * Nullable<int>) list) =
        effectsFromDefinitions character (gear |> List.map (fun (item, definition, level) ->
            item.DefinitionId, definition, level, item.Breakthrough))

    let private rank (value: EquipmentRank) =
        obj [if value.Stars.IsSome then "stars",intNode value.Stars.Value
             if value.Enhancement.IsSome then "enhancement",intNode value.Enhancement.Value
             if value.Breakthrough.IsSome then "breakthrough",intNode value.Breakthrough.Value]

    let private roster (tables: StaticData) (account: AccountState) (overrides: Map<int,int>) affinityAt =
        let equipped = account.Items.Values |> Seq.filter (fun item -> item.EquippedTo.HasValue) |> Seq.groupBy _.EquippedTo.Value |> Map.ofSeq
        account.Characters.Values |> Seq.mapi (fun index character ->
            let position = index + 1
            let effectiveLevel =
                match Map.tryFind position overrides with
                | Some level -> LevelOverride(level, "manual")
                | None -> null
            let built = StatAssembly.Compose(tables, account, character.Id, AssemblyOptions(Nullable(), Nullable(), effectiveLevel),
                true, (affinityAt = Some position))
            let identity = tables.FindCharacter character.EffectiveDefinitionId
            let mapping = mapping character
            let gear = equippedGear tables (Map.tryFind character.Id equipped |> Option.defaultValue Seq.empty)
            let exclusiveEquipment, talismanEquipment, normalEquipment, equipmentRanks = equippedEffects character gear
            let equipment = exclusiveEquipment @ talismanEquipment @ normalEquipment
            let stats = BattleStatInput.FromAssembly(built, true)
            let skills = [character.Skills.First; character.Skills.Second; character.Skills.Ultimate]
            let progress =
                if isNull built.Progress then null
                else
                    let p = built.Progress
                    obj ["earnedLevel",intNode p.EarnedLevel; "effectiveLevel",intNode p.EffectiveLevel
                         "maximumLevel",intNode p.MaximumLevel; "transcendence",intNode p.Transcendence
                         "displayStars",intNode p.DisplayStars; "plusSteps",intNode p.PlusSteps]
            let levels =
                mapping |> Option.map (snd >> List.zip skills >> List.choose (fun (level,id) ->
                    if level.HasValue then Some(id,intNode level.Value) else None))
                |> Option.defaultValue [] |> obj
            obj ["position",intNode position; "definitionId",intNode character.DefinitionId
                 "effectiveDefinitionId",intNode character.EffectiveDefinitionId; "fusionDefinitionId",number character.FusionDefinitionId
                 "name",(if isNull identity then null else strOrNull identity.Name)
                 "variant",(if isNull identity then null else strOrNull identity.Variant)
                 "contentId",optional (fst >> str) mapping; "evidence",str built.Evidence
                 if not (isNull built.DisplayPower) then
                    let power = built.DisplayPower
                    "displayPower",obj ["value",intNode power.Value; "complete",flag power.IsComplete
                                        "model",str BattlePowerEstimate.Model; "omissions",array str power.Omissions
                                        if affinityAt = Some position then
                                            "affinityHypotheses",array (fun (row: AffinityPowerHypothesis) ->
                                                obj ["stat",str row.Stat; "amount",intNode row.Amount; "value",intNode row.Value])
                                                power.AffinityHypotheses]
                 "complete",flag built.IsComplete
                 "stats",(if isNull stats then null else obj (stats.ToDslFields() |> Seq.map (fun pair -> pair.Key,str pair.Value)))
                 yield! if built.TeamTalismanOptions.Count = 0 then [] else
                            let display = BattleStatInput.FromDisplayAssembly built
                            if isNull display then [] else
                                ["displayStats", obj (display.ToDslFields() |> Seq.map (fun pair -> pair.Key,str pair.Value))]
                 "progress",progress
                 "skillLevels",array number skills
                 "levels",levels
                 "equipment",array str equipment
                 if not talismanEquipment.IsEmpty then "sharedEquipment",array str talismanEquipment
                 if not equipmentRanks.IsEmpty then "equipmentRanks",obj (equipmentRanks |> List.map (fun (id, value) -> id, rank value))
                 "gear",array (fun (item: ItemInstance, definition: EquipmentIdentity, level) ->
                    obj ["definitionId",intNode item.DefinitionId; "slot",(if isNull definition then null else str definition.Slot)
                         "name",(if isNull definition then null else strOrNull definition.Name)
                         "enhancement",number level; "breakthrough",number item.Breakthrough; "singularity",number item.SingularityLevel]) gear
                 "diagnostics",array diagnostic built.Diagnostics; "assumptions",array str built.Assumptions
                 "unsupported",array (fun (effect: DeferredEffect) -> str effect.Key) (built.DeferredEffects |> Seq.distinctBy _.Key)])

    let read (request: JsonObject) =
        let fail message = raise (ArgumentException(message))
        let asObject (value: JsonNode) = match value with :? JsonObject as node -> node | _ -> fail "Expected an Import object."
        let asArray (value: JsonNode) = match value with :? JsonArray as node -> node | _ -> fail "Expected an Import array."
        let getString (key: string) (node: JsonObject) =
            match node[key] with
            | :? JsonValue as value ->
                match value.TryGetValue<string>() with
                | true, value when not (isNull value) -> value
                | _ -> fail $"Expected string field {key}."
            | _ -> fail $"Expected string field {key}."
        let getInt (key: string) (node: JsonObject) =
            match node[key] with
            | :? JsonValue as value ->
                match value.TryGetValue<int>() with
                | true, value -> value
                | _ -> fail $"Expected integer field {key}."
            | _ -> fail $"Expected integer field {key}."
        let files = asArray request["files"]
        let mutable bytes = 0L
        let entries = Collections.Generic.Dictionary<string,string>(StringComparer.Ordinal)
        if files.Count > limits["maxFiles"] then fail "Too many Import files."
        for input in files do
            let file = asObject input
            let name = getString "file" file
            if not (Text.RegularExpressions.Regex.IsMatch(name, @"^[a-z][a-z0-9_-]{0,63}\.json$")) then fail "Invalid Import file name."
            let source = getString "source" file
            let length = Encoding.UTF8.GetByteCount(source)
            bytes <- bytes + int64 length
            if length > limits["maxFileBytes"] || bytes > int64 limits["maxTotalBytes"] then fail "Import file size limit exceeded."
            if not (entries.TryAdd(name,source)) then fail $"Duplicate Import file {name}."
        let supply file = match entries.TryGetValue file with true, source -> source | _ -> null
        let version = asObject request["version"]
        let expected = TableVersion(getInt "schema" version, getString "resource" version, getString "hash" version)
        if [expected.Resource; expected.Hash] |> List.exists (fun value -> not (Text.RegularExpressions.Regex.IsMatch(value, @"\A[A-Za-z0-9._-]{1,128}\z"))) then
            fail "Invalid Import version identifiers."
        let tables = StaticImport.Read(supply, expected)
        let reject (diagnostics: Collections.Generic.IEnumerable<Diagnostic>) =
            diagnostics |> Seq.map _.Code |> Seq.distinct |> String.concat ", " |> (+) "Import failed. " |> fail
        if isNull tables.Value then reject tables.Diagnostics
        let account = AccountImport.Read(AccountJson(supply "user_character.json", supply "user_item.json",
                            supply "user_gift.json", supply "user_archive.json", supply "synchro_info.json"), tables.Value)
        if isNull account.Value then reject account.Diagnostics
        let overrides =
            if isNull request["overrides"] then Map.empty
            else
                let input = asArray request["overrides"]
                let rows = input |> Seq.map (fun row ->
                    let row = asObject row
                    let position, level = getInt "position" row, getInt "level" row
                    if position < 1 || position > account.Value.Characters.Count || level < 1 || level > 120 then
                        fail "Invalid effective level override."
                    position, level) |> Map.ofSeq
                if rows.Count <> input.Count then fail "Duplicate effective level override."
                rows
        expected, tables.Value, account.Value, overrides

    let private previewOptions = System.Text.Json.JsonSerializerOptions(PropertyNamingPolicy = System.Text.Json.JsonNamingPolicy.CamelCase)

    let private inventory (tables: StaticData) (account: AccountState) =
        let characters =
            account.Characters.Values |> Seq.mapi (fun index character ->
                obj ["position",intNode (index + 1); "characterId",str (string character.Id)])
        let items =
            account.Items.Values |> Seq.filter (fun row -> row.Kind = ItemKind.Equipment)
            |> equippedGear tables
        let item (row: ItemInstance, definition: EquipmentIdentity, enhancement) =
            let subOption (option: SubOption) =
                obj ["id",intNode option.Id; "level",number option.Level; "baseLevel",number option.BaseLevel]
            obj ["itemId",str (string row.Id); "definitionId",intNode row.DefinitionId
                 "equippedTo",optional (string >> str) (Option.ofNullable row.EquippedTo)
                 "slot",(if isNull definition then null else str definition.Slot)
                 "set",(if isNull definition then null else strOrNull definition.ArmorSet)
                 "enhancement",number enhancement; "stars",(if isNull definition then null else intNode definition.Stars)
                 "breakthrough",number row.Breakthrough; "singularity",number row.SingularityLevel
                 "mainOptions",(if isNull row.MainOptions then null else array intNode row.MainOptions)
                 "subOptions",(if isNull row.SubOptions then null else array subOption row.SubOptions)
                 let growth = SpecEquipmentGrowth.SearchLimits(tables, row)
                 if not (isNull growth) then
                     "growthLimits", System.Text.Json.JsonSerializer.SerializeToNode(growth, previewOptions)]
        obj ["characters",array id characters; "items",array item items]

    let private specPreview tables account (node: JsonNode) =
        let invalid () = raise (ArgumentException "Invalid specPreview position or candidate fields.")
        let value = match node with :? JsonObject as row -> row | _ -> invalid ()
        let integerAt (row: JsonObject) (key: string) low high =
            match row[key] with
            | null -> Nullable()
            | :? JsonValue as raw ->
                match raw.TryGetValue<int>() with
                | true, n when n >= low && n <= high -> Nullable n
                | _ -> invalid ()
            | _ -> invalid ()
        let integer = integerAt value
        let position = integer "position" 1 100000
        if not position.HasValue then invalid ()
        let itemId (node: JsonNode) =
            match node with
            | null -> Nullable()
            | :? JsonValue as raw ->
                match raw.TryGetValue<string>() with
                | true, text ->
                    match UInt64.TryParse(text, Globalization.NumberStyles.None, Globalization.CultureInfo.InvariantCulture) with
                    | true, id when id > 0UL -> Nullable id
                    | _ -> invalid ()
                | _ -> invalid ()
            | _ -> invalid ()
        let selected = itemId value["swapItemId"]
        let flagOn (row: JsonObject) (key: string) =
            match row[key] with
            | null -> false
            | :? JsonValue as raw ->
                match raw.TryGetValue<bool>() with
                | true, result -> result
                | _ -> invalid ()
            | _ -> invalid ()
        let readGrowth (node: JsonNode) =
            match node with
            | null -> null
            | :? JsonObject as row ->
                let reforge =
                    match row["reforge"] with
                    | null -> [||]
                    | :? JsonArray as entries when entries.Count <= 4 ->
                        entries |> Seq.map (fun entry ->
                            let entry = match entry with :? JsonObject as edit -> edit | _ -> invalid ()
                            let index = integerAt entry "row" 1 100
                            let increments = integerAt entry "increments" 1 5
                            if not index.HasValue || not increments.HasValue then invalid ()
                            SpecReforgeIncrement(index.Value, increments.Value)
                        ) |> Seq.toArray
                    | _ -> invalid ()
                SpecEquipmentGrowthRequest(integerAt row "enhancement" 0 15, integerAt row "breakthrough" 0 4,
                    flagOn row "activate", reforge)
            | _ -> invalid ()
        let growth = readGrowth value["equipmentGrowth"]
        let candidates: System.Collections.Generic.IReadOnlyList<SpecGrowthCandidate> =
            match value["growthCandidates"] with
            | null -> null
            | :? JsonArray as rows when rows.Count <= 32 ->
                let parsed = rows |> Seq.map (fun row ->
                    let edits =
                        match row with
                        | :? JsonArray as entries when entries.Count >= 1 && entries.Count <= 6 ->
                            entries |> Seq.map (fun entry ->
                                let edit = match entry with :? JsonObject as edit -> edit | _ -> invalid ()
                                let uid = itemId edit["itemId"]
                                let request = readGrowth edit["growth"]
                                if not uid.HasValue || isNull request then invalid ()
                                SpecGrowthEdit(uid.Value, request)) |> Seq.toArray
                        | _ -> invalid ()
                    SpecGrowthCandidate(edits)) |> Seq.toArray
                parsed :> System.Collections.Generic.IReadOnlyList<_>
            | _ -> invalid ()
        let projectedSkills =
            match value["projectedSkills"] with
            | null -> null
            | :? JsonObject as row ->
                if row.Count = 0 || (row |> Seq.exists (fun entry ->
                    not (List.contains entry.Key ["first"; "second"; "ultimate"]) || isNull entry.Value)) then invalid ()
                let skill = integerAt row
                Skills(skill "first" 1 5, skill "second" 1 5, skill "ultimate" 1 5, Nullable())
            | _ -> invalid ()
        let result = SpecPreview.Compare(tables, account, position.Value, selected, flagOn value "previewAscension",
                         integer "projectedEffectiveLevel" 1 120, integer "projectedRank" 0 100, growth, candidates, projectedSkills,
                         integer "projectedFusionLevel" 0 100, integer "projectedExclusiveEnhancement" 0 10,
                         integer "projectedTalismanEnhancement" 0 10)
        let payload = System.Text.Json.JsonSerializer.SerializeToNode(result, previewOptions)
        let actor = account.Characters.Values |> Seq.item (position.Value - 1)
        let annotate (row: SpecPreviewRow) (entry: JsonNode) =
            let gear = row.Gear |> Seq.map (fun gear ->
                gear.DefinitionId, tables.FindEquipment gear.DefinitionId, gear.Enhancement, gear.Breakthrough) |> Seq.toList
            let exclusive, shared, normal, ranks = effectsFromDefinitions actor gear
            let attach (details: JsonNode) =
                details["equipment"] <- array str (exclusive @ shared @ normal)
                details["sharedEquipment"] <- array str shared
                details["equipmentRanks"] <- obj (ranks |> List.map (fun (id, value) -> id, rank value))
            match mapping actor with
            | Some(_, ids) when not (isNull row.CharacterGrowth) ->
                    let skills = row.CharacterGrowth.Skills
                    let levels = List.zip [skills.First; skills.Second; skills.Ultimate] ids
                    let details = entry["characterGrowth"]
                    details["levels"] <-
                        obj (levels |> List.choose (fun (level, id) ->
                            if level.HasValue then Some(id, intNode level.Value) else None))
                    let missingSpecial =
                        ((integer "projectedExclusiveEnhancement" 0 10).HasValue && exclusive.IsEmpty)
                        || ((integer "projectedTalismanEnhancement" 0 10).HasValue && shared.IsEmpty)
                    details["battleReady"] <- flag (row.CharacterGrowth.BattleReady && not missingSpecial)
                    if missingSpecial then
                        (entry["diagnostics"] :?> JsonArray).Add(str "growth-special-combat-rank-not-mapped")
                    attach details
            | _ when row.Kind = "equipment_growth" || row.Kind = "ascension" -> attach entry
            | _ -> ()
        result.Rows |> Seq.iteri (fun i row -> annotate row payload.["rows"].[i])
        if not (isNull result.GrowthCandidates) then
            result.GrowthCandidates |> Seq.iteri (fun i row -> annotate row payload.["growthCandidates"].[i])
        payload

    let run (request: JsonObject) =
        let includeInventory =
            match request["includeInventory"] with
            | null -> false
            | :? JsonValue as value ->
                match value.TryGetValue<bool>() with
                | true, includeItems -> includeItems
                | _ -> raise (ArgumentException "includeInventory must be a boolean.")
            | _ -> raise (ArgumentException "includeInventory must be a boolean.")
        let expected, tables, account, overrides = read request
        let invalid () = raise (ArgumentException "Invalid display-power affinity trial position.")
        let affinityAt =
            match request["displayPowerAffinityAt"] with
            | null -> None
            | :? JsonValue as value ->
                match value.TryGetValue<int>() with
                | true, position when position >= 1 && position <= account.Characters.Count -> Some position
                | _ -> invalid ()
            | _ -> invalid ()
        obj ["kind",str "outerplane_import"; "version",obj ["schema",intNode expected.Schema; "resource",str expected.Resource; "hash",str expected.Hash]
             "characters",array id (roster tables account overrides affinityAt)
             if includeInventory then "inventory",inventory tables account
             "diagnostics",array diagnostic account.Diagnostics
             if not (isNull request["specPreview"]) then "specPreview",specPreview tables account request["specPreview"]]
