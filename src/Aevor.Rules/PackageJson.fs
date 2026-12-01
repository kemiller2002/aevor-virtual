namespace Aevor.Rules

open System
open System.Buffers
open System.Text
open System.Text.Json
open Aevor.Contracts

/// The authoring format of a rules package (AV-010): plain JSON an author can
/// edit, read and written without any other dependency. `write` is
/// deterministic, so the packages under packages/ can be held byte for byte
/// to the engine's own presets. Unknown or malformed input is an `Error`
/// naming the problem, never an exception (AV-012).
[<RequireQualifiedAccess>]
module PackageJson =
    // ---- writing -------------------------------------------------------

    let private text (w: Utf8JsonWriter) (name: string) (value: string) = w.WriteString(name, value)
    let private opt (w: Utf8JsonWriter) (name: string) (value: string option) =
        match value with
        | Some v -> w.WriteString(name, v)
        | None -> w.WriteNull name

    let private revision (w: Utf8JsonWriter) (name: string) (r: PackageRevision) =
        w.WriteStartObject name
        text w "id" (let (PackageId id) = r.Package in id)
        w.WriteNumber("revision", r.Revision)
        w.WriteEndObject()

    let private seatIds (w: Utf8JsonWriter) (seats: Set<SeatId>) =
        w.WriteStartArray "seats"

        for SeatId s in seats do
            w.WriteStringValue s

        w.WriteEndArray()

    let private audience (w: Utf8JsonWriter) (name: string) (a: Audience) =
        w.WriteStartObject name

        match a with
        | Table -> text w "type" "table"
        | GameMasters -> text w "type" "gameMasters"
        | ServerOnly -> text w "type" "serverOnly"
        | Seats s ->
            text w "type" "seats"
            seatIds w s
        | SeatsAndGameMasters s ->
            text w "type" "seatsAndGameMasters"
            seatIds w s

        w.WriteEndObject()

    let private kind (w: Utf8JsonWriter) (k: PileKind) =
        w.WriteStartObject "kind"

        match k with
        | PersonalDeck _ -> text w "type" "personal"
        | SharedDeck -> text w "type" "shared"
        | EncounterDeck -> text w "type" "encounter"
        | DiscardPile -> text w "type" "discard"
        | NamedPile n ->
            text w "type" "named"
            text w "name" n

        w.WriteEndObject()

    let private occasion =
        function
        | OpeningDeal -> "openingDeal"
        | StartOfEncounter -> "startOfEncounter"
        | StartOfExchange -> "startOfExchange"
        | EndOfExchange -> "endOfExchange"
        | PlayerRequested -> "playerRequested"
        | GameMasterAward -> "gameMasterAward"

    let private shortage =
        function
        | PartialFulfilment -> "partial"
        | AllOrNothing -> "allOrNothing"
        | RecycleDiscards -> "recycleDiscards"

    let private handLimit =
        function
        | DrawToCapacity -> "drawToCapacity"
        | DeclineWholeDraw -> "declineWholeDraw"
        | DrawThenDiscard -> "drawThenDiscard"

    let private dealOrder =
        function
        | OneCardPerRound -> "oneCardPerRound"
        | CompleteEachHand -> "completeEachHand"

    let private remainder =
        function
        | BottomOfSource -> "bottomOfSource"
        | TopOfSource -> "topOfSource"
        | DiscardRemainder -> "discard"

    let private scope =
        function
        | PerExchange -> "perExchange"
        | PerEncounter -> "perEncounter"
        | PerSession -> "perSession"

    let private writeRule (w: Utf8JsonWriter) (r: DrawRule) =
        w.WriteStartObject()
        text w "id" r.Id
        text w "occasion" (occasion r.Occasion)
        text w "source" r.Source
        w.WriteStartObject "quantity"

        match r.Quantity with
        | Fixed n ->
            text w "type" "fixed"
            w.WriteNumber("value", n)
        | RefillTo n ->
            text w "type" "refillTo"
            w.WriteNumber("value", n)

        w.WriteEndObject()
        w.WriteBoolean("mandatory", r.Mandatory)
        text w "shortage" (shortage r.Shortage)
        text w "handLimit" (handLimit r.HandLimit)
        text w "dealOrder" (dealOrder r.DealOrder)

        match r.Uses with
        | Some u ->
            w.WriteStartObject "uses"
            w.WriteNumber("limit", u.Limit)
            text w "scope" (scope u.Scope)
            w.WriteBoolean("countZeroDraws", u.CountZeroDraws)
            w.WriteEndObject()
        | None -> w.WriteNull "uses"

        match r.Offer with
        | Some o ->
            w.WriteStartObject "offer"
            w.WriteNumber("keep", o.Keep)
            text w "remainder" (remainder o.Remainder)
            w.WriteEndObject()
        | None -> w.WriteNull "offer"

        audience w "visibility" r.Visibility
        w.WriteEndObject()

    let write (package: RulesPackage) : string =
        let buffer = ArrayBufferWriter<byte>()
        use w = new Utf8JsonWriter(buffer, JsonWriterOptions(Indented = true))
        w.WriteStartObject()
        revision w "package" package.Revision
        text w "name" package.Name

        match package.BasedOn with
        | Some b -> revision w "basedOn" b
        | None -> w.WriteNull "basedOn"

        w.WriteStartArray "resources"

        for r in package.Resources do
            w.WriteStartObject()
            text w "id" r.Id
            text w "label" r.Label
            w.WriteNumber("minimum", r.Minimum)
            w.WriteNumber("maximum", r.Maximum)
            w.WriteNumber("starting", r.Starting)
            w.WriteEndObject()

        w.WriteEndArray()
        w.WriteStartArray "dicePresets"

        for p in package.DicePresets do
            w.WriteStartObject()
            text w "id" p.Id
            text w "label" p.Label
            w.WriteStartArray "groups"

            for g in p.Expression.Groups do
                w.WriteStartObject()
                w.WriteNumber("count", g.Count)
                w.WriteNumber("sides", g.Sides)
                w.WriteEndObject()

            w.WriteEndArray()
            w.WriteNumber("modifier", p.Expression.Modifier)
            opt w "operation" p.Expression.Operation
            w.WriteEndObject()

        w.WriteEndArray()
        w.WriteStartArray "cards"

        for c in package.Cards do
            w.WriteStartObject()
            text w "id" (let (CardDefinitionId id) = c.Id in id)
            text w "name" c.Name
            text w "cardType" c.CardType
            text w "effect" c.Effect
            opt w "timing" c.Timing
            opt w "cost" c.Cost
            opt w "flavor" c.Flavor
            w.WriteEndObject()

        w.WriteEndArray()
        w.WriteStartArray "decks"

        for d in package.Decks do
            w.WriteStartObject()
            text w "id" d.Id
            text w "label" d.Label
            kind w d.Kind
            text w "custody" (match d.Custody with DigitalCustody -> "digital" | PhysicalCustody -> "physical")
            w.WriteStartArray "entries"

            for e in d.Entries do
                w.WriteStartObject()
                text w "card" (let (CardDefinitionId id) = e.Card in id)
                w.WriteNumber("copies", e.Copies)
                w.WriteEndObject()

            w.WriteEndArray()
            w.WriteEndObject()

        w.WriteEndArray()
        w.WriteStartArray "drawRules"

        for r in package.DrawRules do
            writeRule w r

        w.WriteEndArray()
        w.WriteStartObject "settings"
        w.WriteStartObject "seats"
        text w "lateJoin" (match package.Settings.Seats.LateJoin with DealOpeningOnJoin -> "dealOpeningOnJoin" | NoOpeningDeal -> "noOpeningDeal")
        text w "reclaim" (match package.Settings.Seats.Reclaim with RetainHand -> "retainHand" | RedealOpening -> "redealOpening")
        w.WriteEndObject()

        match package.Settings.HandLimit with
        | Some n -> w.WriteNumber("handLimit", n)
        | None -> w.WriteNull "handLimit"

        w.WriteBoolean("publicHandCounts", package.Settings.PublicHandCounts)
        w.WriteBoolean("publicDiscardFaces", package.Settings.PublicDiscardFaces)
        w.WriteStartObject "reactionPolicy"
        text w "whoMayReact" package.Settings.ReactionPolicy.WhoMayReact
        w.WriteStartArray "priority"

        match package.Settings.ReactionPolicy.Priority with
        | Some entries ->
            for e in entries do
                w.WriteStringValue e
        | None -> ()

        w.WriteEndArray()
        w.WriteBoolean("priorityDeclared", package.Settings.ReactionPolicy.Priority.IsSome)
        w.WriteEndObject()
        w.WriteEndObject()
        w.WriteEndObject()
        w.Flush()
        Encoding.UTF8.GetString(buffer.WrittenSpan) + "\n"

    // ---- reading -------------------------------------------------------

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

    let private choice (path: string) (name: string) (value: string) (options: (string * 'T) list) : 'T =
        match options |> List.tryFind (fun (k, _) -> k = value) with
        | Some(_, v) -> v
        | None ->
            let names = options |> List.map fst |> String.concat ", "
            bad $"{path}.{name}" $"'{value}' is not one of {names}"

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

    let private read (root: JsonElement) : RulesPackage =
        let settings = prop root "$" "settings"
        let seats = prop settings "$.settings" "seats"
        let policy = prop settings "$.settings" "reactionPolicy"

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
                      Operation = optStr d p "operation" } })
          Cards =
            list root "$" "cards" (fun p c ->
                { Id = CardDefinitionId(str c p "id")
                  Name = str c p "name"
                  CardType = str c p "cardType"
                  Effect = str c p "effect"
                  Timing = optStr c p "timing"
                  Cost = optStr c p "cost"
                  Flavor = optStr c p "flavor" })
          Decks = list root "$" "decks" readDeck
          DrawRules = list root "$" "drawRules" readRule
          Settings =
            { Seats =
                { LateJoin = choice "$.settings.seats" "lateJoin" (str seats "$.settings.seats" "lateJoin") [ "dealOpeningOnJoin", DealOpeningOnJoin; "noOpeningDeal", NoOpeningDeal ]
                  Reclaim = choice "$.settings.seats" "reclaim" (str seats "$.settings.seats" "reclaim") [ "retainHand", RetainHand; "redealOpening", RedealOpening ] }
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
                         None) } } }

    /// Reads a package, or says which field is wrong.
    let parse (json: string) : Result<RulesPackage, string> =
        try
            use document = JsonDocument.Parse json
            Ok(read document.RootElement)
        with
        | Bad problem -> Error problem
        | :? JsonException as e -> Error $"The package is not valid JSON: {e.Message}"
        | :? InvalidOperationException as e -> Error $"The package has a field of the wrong kind: {e.Message}"
