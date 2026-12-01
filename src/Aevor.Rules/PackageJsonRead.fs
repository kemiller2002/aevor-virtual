namespace Aevor.Rules

open System
open System.Buffers
open System.Text
open System.Text.Json
open Aevor.Contracts

/// Reads a package from the authoring JSON (see `PackageJson`).
[<RequireQualifiedAccess>]
module PackageJsonRead =
    exception private Bad of string

    let private bad (path: string) (problem: string) = raise (Bad $"{path}: {problem}")

    /// The text of a string element (never null for a string kind).
    let private asText (v: JsonElement) : string = v.ToString()

    let private prop (el: JsonElement) (path: string) (name: string) : JsonElement =
        match el.TryGetProperty name with
        | true, v -> v
        | _ -> bad $"{path}.{name}" "is missing"

    let private str (el: JsonElement) (path: string) (name: string) : string =
        let v = prop el path name

        if v.ValueKind = JsonValueKind.String then asText v else bad $"{path}.{name}" "must be text"

    let private optStr (el: JsonElement) (path: string) (name: string) : string option =
        match el.TryGetProperty name with
        | true, v when v.ValueKind = JsonValueKind.String -> Some(asText v)
        | true, v when v.ValueKind = JsonValueKind.Null -> None
        | true, _ -> bad $"{path}.{name}" "must be text or null"
        | _ -> None

    let private int' (el: JsonElement) (path: string) (name: string) : int =
        let v = prop el path name

        if v.ValueKind = JsonValueKind.Number && fst (v.TryGetInt32()) then v.GetInt32() else bad $"{path}.{name}" "must be a whole number"

    let private bool' (el: JsonElement) (path: string) (name: string) : bool =
        let v = prop el path name

        match v.ValueKind with
        | JsonValueKind.True -> true
        | JsonValueKind.False -> false
        | _ -> bad $"{path}.{name}" "must be true or false"

    let private list (el: JsonElement) path name (read: string -> JsonElement -> 'T) : 'T list =
        let v = prop el path name

        if v.ValueKind <> JsonValueKind.Array then
            bad $"{path}.{name}" "must be a list"
        else
            v.EnumerateArray() |> Seq.mapi (fun i item -> read $"{path}.{name}[{i}]" item) |> List.ofSeq

    let private optList (el: JsonElement) path name (read: string -> JsonElement -> 'T) : 'T list =
        match el.TryGetProperty(name: string) with
        | true, _ -> list el path name read
        | _ -> []

    let private strs (el: JsonElement) path name = optList el path name (fun _ e -> asText e)

    let private readPairs (el: JsonElement) (path: string) (name: string) : (string * int) list =
        match el.TryGetProperty name with
        | true, o when o.ValueKind = JsonValueKind.Object ->
            [ for p in o.EnumerateObject() -> p.Name, int' o $"{path}.{name}" p.Name ]
        | _ -> []

    /// "carry", "reset", "expire" or "transform:<name>" (DF-AEVOR-2026-0017 v1.1.0).
    let private carryAction (path: string) (name: string) (value: string) : CarryAction =
        match value with
        | "carry" -> Carry
        | "reset" -> Reset
        | "expire" -> Expire
        | v when v.StartsWith "transform:" && v.Length > 10 -> Transform(v.Substring 10)
        | v -> bad $"{path}.{name}" $"'{v}' is not one of carry, reset, expire, transform:<name>"

    let private choice (path: string) (name: string) (value: string) (options: (string * 'T) list) : 'T =
        match options |> List.tryFind (fun (k, _) -> k = value) with
        | Some(_, v) -> v
        | None ->
            let names = options |> List.map fst |> String.concat ", "
            bad $"{path}.{name}" $"'{value}' is not one of {names}"

    let private readEntries (el: JsonElement) path name : DeckEntry list =
        optList el path name (fun p e ->
            { Card = CardDefinitionId(str e p "card")
              Copies = int' e p "copies" })

    /// An advancement's optional deck rule (AV-148).
    let private readDeckRule (path: string) (el: JsonElement) : DeckChangeRule =
        let bound (name: string) =
            match el.TryGetProperty name with
            | true, _ -> Some(int' el path name)
            | _ -> None

        { Additions = readEntries el path "additions"
          Removals = readEntries el path "removals"
          Swaps =
            optList el path "swaps" (fun p s ->
                { Out = CardDefinitionId(str s p "out")
                  In = CardDefinitionId(str s p "in")
                  Copies = int' s p "copies" })
          RequiresCards = readEntries el path "requiresCards"
          RequiresAdvancements = strs el path "requiresAdvancements"
          MinSize = bound "minSize"
          MaxSize = bound "maxSize"
          Timing =
            match el.TryGetProperty "timing" with
            | true, _ -> choice path "timing" (str el path "timing") [ "nextSession", NextSession; "applyImmediately", ApplyImmediately ]
            | _ -> NextSession }

    let private readUnlock (p: string) (u: JsonElement) : AdvancementUnlock =
        let value = str u p "value"

        match str u p "kind" with
        | "occupation" -> OccupationUnlock value
        | "ability" -> AbilityUnlock value
        | "advancement" -> AdvancementTakenUnlock value
        | "condition" -> ConditionUnlock value
        | "possession" -> PossessionUnlock(CardDefinitionId value)
        | "resource" -> ResourceUnlock(value, int' u p "atLeast")
        | other -> bad $"{p}.kind" $"'{other}' is not an unlock kind"

    let private readRevision (el: JsonElement) path : PackageRevision =
        { Package = PackageId(str el path "id")
          Revision = int' el path "revision" }

    let private readAudience (el: JsonElement) path name : Audience =
        let a = prop el path name
        let p = $"{path}.{name}"

        let seats () =
            list a p "seats" (fun _ s -> SeatId(asText s)) |> Set.ofList

        match str a p "type" with
        | "table" -> Table
        | "gameMasters" -> GameMasters
        | "serverOnly" -> ServerOnly
        | "seats" -> Seats(seats ())
        | "seatsAndGameMasters" -> SeatsAndGameMasters(seats ())
        | other -> bad $"{p}.type" $"'{other}' is not an audience"

    let private readRule path (el: JsonElement) : DrawRule =
        let q = prop el path "quantity"

        let uses =
            match el.TryGetProperty "uses" with
            | true, u when u.ValueKind = JsonValueKind.Object ->
                Some
                    { Limit = int' u $"{path}.uses" "limit"
                      Scope =
                        choice $"{path}.uses" "scope" (str u $"{path}.uses" "scope") [ "perExchange", PerExchange; "perEncounter", PerEncounter; "perSession", PerSession ]
                      CountZeroDraws = bool' u $"{path}.uses" "countZeroDraws" }
            | _ -> None

        let offer =
            match el.TryGetProperty "offer" with
            | true, o when o.ValueKind = JsonValueKind.Object ->
                Some
                    { Keep = int' o $"{path}.offer" "keep"
                      Remainder =
                        choice $"{path}.offer" "remainder" (str o $"{path}.offer" "remainder") [ "bottomOfSource", BottomOfSource; "topOfSource", TopOfSource; "discard", DiscardRemainder ] }
            | _ -> None

        { Id = str el path "id"
          Occasion =
            choice path "occasion" (str el path "occasion")
                [ "openingDeal", OpeningDeal; "startOfEncounter", StartOfEncounter; "startOfExchange", StartOfExchange
                  "endOfExchange", EndOfExchange; "playerRequested", PlayerRequested; "gameMasterAward", GameMasterAward ]
          Source = str el path "source"
          Quantity =
            (match str q $"{path}.quantity" "type" with
             | "fixed" -> Fixed(int' q $"{path}.quantity" "value")
             | "refillTo" -> RefillTo(int' q $"{path}.quantity" "value")
             | other -> bad $"{path}.quantity.type" $"'{other}' is not a quantity")
          Mandatory = bool' el path "mandatory"
          Shortage =
            choice path "shortage" (str el path "shortage") [ "partial", PartialFulfilment; "allOrNothing", AllOrNothing; "recycleDiscards", RecycleDiscards ]
          HandLimit =
            choice path "handLimit" (str el path "handLimit") [ "drawToCapacity", DrawToCapacity; "declineWholeDraw", DeclineWholeDraw; "drawThenDiscard", DrawThenDiscard ]
          DealOrder = choice path "dealOrder" (str el path "dealOrder") [ "oneCardPerRound", OneCardPerRound; "completeEachHand", CompleteEachHand ]
          Uses = uses
          Offer = offer
          Bonuses =
            optList el path "bonuses" (fun p b ->
                { Id = str b p "id"
                  Extra = int' b p "extra"
                  Priority = int' b p "priority"
                  Condition =
                    (match str b p "condition" with
                     | "handAtMost" -> HandAtMost(int' b p "amount")
                     | "resourceAtLeast" -> ResourceAtLeast(str b p "resource", int' b p "amount")
                     | other -> bad $"{p}.condition" $"'{other}' is not a bonus condition") })
          Cost =
            (match el.TryGetProperty "cost" with
             | true, c when c.ValueKind = JsonValueKind.Object ->
                 Some { Resource = str c $"{path}.cost" "resource"; Amount = int' c $"{path}.cost" "amount" }
             | _ -> None)
          Replacement = optStr el path "replacement"
          Visibility = readAudience el path "visibility" }

    let private readDeck path (el: JsonElement) : DeckDefinition =
        let k = prop el path "kind"
        let kp = $"{path}.kind"

        { Id = str el path "id"
          Label = str el path "label"
          Kind =
            (match str k kp "type" with
             | "personal" -> PersonalDeck(SeatId "")
             | "shared" -> SharedDeck
             | "encounter" -> EncounterDeck
             | "discard" -> DiscardPile
             | "named" -> NamedPile(str k kp "name")
             | other -> bad $"{kp}.type" $"'{other}' is not a deck kind")
          Custody = choice path "custody" (str el path "custody") [ "digital", DigitalCustody; "physical", PhysicalCustody ]
          Entries =
            list el path "entries" (fun p e ->
                { Card = CardDefinitionId(str e p "card")
                  Copies = int' e p "copies" }) }

    /// Optional; absent means conversational order (AV-037).
    let private readTurns (settings: JsonElement) : TurnPolicy =
        match settings.TryGetProperty "turns" with
        | true, t when t.ValueKind = JsonValueKind.Object ->
            let path = "$.settings.turns"

            { Order = choice path "order" (str t path "order") [ "conversational", Conversational; "initiative", Initiative ]
              TimerSeconds =
                (match t.TryGetProperty "timerSeconds" with
                 | true, v when v.ValueKind = JsonValueKind.Number -> Some(v.GetInt32())
                 | _ -> None)
              NarrativePrompt = optStr t path "narrativePrompt" }
        | _ -> TurnPolicy.conversational

    /// Optional; absent means players cannot leave a group (DF-AEVOR-2026-0020).
    let private readGroups (settings: JsonElement) : GroupPolicy =
        match settings.TryGetProperty "groups" with
        | true, g when g.ValueKind = JsonValueKind.Object ->
            { PlayersMayLeave =
                (match g.TryGetProperty "playersMayLeave" with
                 | true, v when v.ValueKind = JsonValueKind.True -> true
                 | true, v when v.ValueKind = JsonValueKind.False -> false
                 | true, _ -> bad "$.settings.groups.playersMayLeave" "must be true or false"
                 | _ -> false) }
        | _ -> GroupPolicy.established

    let private read (root: JsonElement) : RulesPackage =
        let settings = prop root "$" "settings"
        let seats = prop settings "$.settings" "seats"
        let policy = prop settings "$.settings" "reactionPolicy"

        // Package-wide degrees were replaced by tables that presets reference
        // (DF-AEVOR-2026-0015); reading them silently would drop them.
        if (root.TryGetProperty "degrees" |> fst) then
            bad "$.degrees" "is replaced by 'degreeTables', which dice presets reference with 'degreeTable'"

        { Revision = readRevision (prop root "$" "package") "$.package"
          Name = str root "$" "name"
          BasedOn =
            (match root.TryGetProperty "basedOn" with
             | true, b when b.ValueKind = JsonValueKind.Object -> Some(readRevision b "$.basedOn")
             | _ -> None)
          Resources =
            list root "$" "resources" (fun p r ->
                { Id = str r p "id"
                  Label = str r p "label"
                  Minimum = int' r p "minimum"
                  Maximum = int' r p "maximum"
                  Starting = int' r p "starting" })
          DicePresets =
            list root "$" "dicePresets" (fun p d ->
                { Id = str d p "id"
                  Label = str d p "label"
                  Expression =
                    { Groups = list d p "groups" (fun gp g -> { Count = int' g gp "count"; Sides = int' g gp "sides" })
                      Modifier = int' d p "modifier"
                      Operation = optStr d p "operation" }
                  DegreeTable = optStr d p "degreeTable" })
          Cards =
            list root "$" "cards" (fun p c ->
                { Id = CardDefinitionId(str c p "id")
                  Name = str c p "name"
                  CardType = str c p "cardType"
                  Effect = str c p "effect"
                  Timing = optStr c p "timing"
                  Cost = optStr c p "cost"
                  Flavor = optStr c p "flavor"
                  Art = optStr c p "art"
                  TextOnly = (match c.TryGetProperty "textOnly" with | true, v -> v.ValueKind = JsonValueKind.True | _ -> false) })
          Items =
            optList root "$" "items" (fun p i ->
                { Card = CardDefinitionId(str i p "card")
                  Restrictions =
                    strs i p "restrictions"
                    |> List.map (fun r ->
                        choice p "restrictions" r [ "undroppable", Undroppable; "untransferable", Untransferable; "recoverByGameMasterOnly", RecoverByGameMasterOnly ])
                  Conditions = strs i p "conditions" })
          Handoff =
            match root.TryGetProperty "handoff" with
            | true, h when h.ValueKind = JsonValueKind.Object ->
                Some
                    { Injuries = carryAction "$.handoff" "injuries" (str h "$.handoff" "injuries")
                      Resources =
                        optList h "$.handoff" "resources" (fun p x -> { Resource = str x p "resource"; Action = carryAction p "action" (str x p "action") })
                      Consequences = carryAction "$.handoff" "consequences" (str h "$.handoff" "consequences") }
            | true, h when h.ValueKind = JsonValueKind.Null -> None
            | true, _ -> bad "$.handoff" "must be an object"
            | _ -> None
          Occupations =
            optList root "$" "occupations" (fun p o ->
                { Id = str o p "id"
                  Label = str o p "label"
                  Abilities = strs o p "abilities"
                  Allocations = readPairs o p "allocations"
                  Requires = strs o p "requires"
                  Conflicts = strs o p "conflicts"
                  StartingDeck = optStr o p "startingDeck" })
          Advancements =
            optList root "$" "advancements" (fun p a ->
                { Id = str a p "id"
                  Label = str a p "label"
                  Requires = strs a p "requires"
                  Grants = strs a p "grants"
                  ResourceChanges = readPairs a p "resourceChanges"
                  Deck =
                    match a.TryGetProperty "deck" with
                    | true, d when d.ValueKind = JsonValueKind.Object -> Some(readDeckRule $"{p}.deck" d)
                    | true, _ -> bad $"{p}.deck" "must be an object"
                    | _ -> None
                  Unlocks = optList a p "unlocks" readUnlock
                  Approval =
                    match a.TryGetProperty "approval" with
                    | true, _ -> choice p "approval" (str a p "approval") [ "gameMaster", GameMasterApproval; "none", NoApproval ]
                    | _ -> NoApproval })
          Attributions =
            optList root "$" "attributions" (fun p a ->
                { Subject = str a p "subject"
                  Source = str a p "source"
                  Permission = choice p "permission" (str a p "permission") [ "permitted", Permitted; "restricted", Restricted; "unknown", PermissionUnknown ] })
          DegreeTables =
            optList root "$" "degreeTables" (fun p (t: JsonElement) ->
                { Id = str t p "id"
                  Label = str t p "label"
                  Basis = choice p "basis" (str t p "basis") [ "rollTotal", RollTotal; "opposedMargin", OpposedMargin; "targetMargin", TargetMargin ]
                  Degrees =
                    list t p "degrees" (fun dp (d: JsonElement) ->
                        let bound (name: string) =
                            match d.TryGetProperty name with
                            | true, v when v.ValueKind = JsonValueKind.Number -> Some(int' d dp name)
                            | true, v when v.ValueKind = JsonValueKind.Null -> None
                            | true, _ -> bad $"{dp}.{name}" "must be a whole number or null"
                            | _ -> None

                        { Id = str d dp "id"
                          Label = str d dp "label"
                          Summary = str d dp "summary"
                          AtLeast = bound "atLeast"
                          AtMost = bound "atMost" }) })
          Capabilities =
            optList root "$" "capabilities" (fun p c ->
                { Id = str c p "id"
                  Label = str c p "label"
                  Summary = str c p "summary"
                  SuppressedBy = strs c p "suppressedBy" })
          Decks = list root "$" "decks" readDeck
          DrawRules = list root "$" "drawRules" readRule
          Settings =
            { Seats =
                { LateJoin = choice "$.settings.seats" "lateJoin" (str seats "$.settings.seats" "lateJoin") [ "dealOpeningOnJoin", DealOpeningOnJoin; "noOpeningDeal", NoOpeningDeal ]
                  Reclaim = choice "$.settings.seats" "reclaim" (str seats "$.settings.seats" "reclaim") [ "retainHand", RetainHand; "redealOpening", RedealOpening ]
                  ControllerChange =
                    (match optStr seats "$.settings.seats" "controllerChange" with
                     | Some v -> choice "$.settings.seats" "controllerChange" v [ "retainHand", RetainHand; "redealOpening", RedealOpening ]
                     | None -> RetainHand) }
              HandLimit =
                (match settings.TryGetProperty "handLimit" with
                 | true, v when v.ValueKind = JsonValueKind.Number -> Some(v.GetInt32())
                 | _ -> None)
              PublicHandCounts = bool' settings "$.settings" "publicHandCounts"
              PublicDiscardFaces = bool' settings "$.settings" "publicDiscardFaces"
              ReactionPolicy =
                { WhoMayReact = str policy "$.settings.reactionPolicy" "whoMayReact"
                  Priority =
                    (if bool' policy "$.settings.reactionPolicy" "priorityDeclared" then
                         Some(list policy "$.settings.reactionPolicy" "priority" (fun _ e -> asText e))
                     else
                         None) }
              Turns = readTurns settings
              Groups = readGroups settings } }

    /// Reads a package, or says which field is wrong.
    let parse (json: string) : Result<RulesPackage, string> =
        try
            use document = JsonDocument.Parse json
            Ok(read document.RootElement)
        with
        | Bad problem -> Error problem
        | :? JsonException as e -> Error $"The package is not valid JSON: {e.Message}"
        | :? InvalidOperationException as e -> Error $"The package has a field of the wrong kind: {e.Message}"
