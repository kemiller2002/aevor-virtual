namespace Aevor.Rules

open System
open System.Buffers
open System.Text
open System.Text.Json
open Aevor.Contracts

/// Writes a package as the authoring JSON (see `PackageJson`).
[<RequireQualifiedAccess>]
module PackageJsonWrite =
    let private text (w: Utf8JsonWriter) (name: string) (value: string) = w.WriteString(name, value)
    let private opt (w: Utf8JsonWriter) (name: string) (value: string option) =
        match value with
        | Some v -> w.WriteString(name, v)
        | None -> w.WriteNull name

    let private strings (w: Utf8JsonWriter) (name: string) (items: string list) =
        w.WriteStartArray name

        for i in items do
            w.WriteStringValue i

        w.WriteEndArray()

    let private pairs (w: Utf8JsonWriter) (name: string) (items: (string * int) list) =
        w.WriteStartObject name

        for (k, v) in items do
            w.WriteNumber(k, v)

        w.WriteEndObject()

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

        if not r.Bonuses.IsEmpty then
            w.WriteStartArray "bonuses"

            for b in r.Bonuses do
                w.WriteStartObject()
                text w "id" b.Id
                w.WriteNumber("extra", b.Extra)
                w.WriteNumber("priority", b.Priority)

                match b.Condition with
                | HandAtMost n ->
                    text w "condition" "handAtMost"
                    w.WriteNumber("amount", n)
                | ResourceAtLeast(resource, n) ->
                    text w "condition" "resourceAtLeast"
                    text w "resource" resource
                    w.WriteNumber("amount", n)

                w.WriteEndObject()

            w.WriteEndArray()

        r.Cost
        |> Option.iter (fun c ->
            w.WriteStartObject "cost"
            text w "resource" c.Resource
            w.WriteNumber("amount", c.Amount)
            w.WriteEndObject())

        r.Replacement |> Option.iter (fun x -> w.WriteString("replacement", x))
        audience w "visibility" r.Visibility
        w.WriteEndObject()

    let private cardEntries (w: Utf8JsonWriter) (name: string) (entries: DeckEntry list) =
        w.WriteStartArray name

        for e in entries do
            w.WriteStartObject()
            text w "card" (let (CardDefinitionId id) = e.Card in id)
            w.WriteNumber("copies", e.Copies)
            w.WriteEndObject()

        w.WriteEndArray()

    /// An advancement's deck rule (AV-148). Written only when present, so a
    /// package without one keeps its JSON byte for byte; empty lists and absent
    /// bounds are left out the same way.
    let private deckRule (w: Utf8JsonWriter) (rule: DeckChangeRule) =
        w.WriteStartObject "deck"

        if not rule.Additions.IsEmpty then cardEntries w "additions" rule.Additions
        if not rule.Removals.IsEmpty then cardEntries w "removals" rule.Removals

        if not rule.Swaps.IsEmpty then
            w.WriteStartArray "swaps"

            for s in rule.Swaps do
                w.WriteStartObject()
                text w "out" (let (CardDefinitionId id) = s.Out in id)
                text w "in" (let (CardDefinitionId id) = s.In in id)
                w.WriteNumber("copies", s.Copies)
                w.WriteEndObject()

            w.WriteEndArray()

        if not rule.RequiresCards.IsEmpty then cardEntries w "requiresCards" rule.RequiresCards
        if not rule.RequiresAdvancements.IsEmpty then strings w "requiresAdvancements" rule.RequiresAdvancements
        rule.MinSize |> Option.iter (fun n -> w.WriteNumber("minSize", n))
        rule.MaxSize |> Option.iter (fun n -> w.WriteNumber("maxSize", n))
        text w "timing" (match rule.Timing with NextSession -> "nextSession" | ApplyImmediately -> "applyImmediately")
        w.WriteEndObject()

    /// An advancement's unlocks and approval (AV-148). Written only when
    /// present, so a package without them keeps its JSON byte for byte.
    let private unlocks (w: Utf8JsonWriter) (items: AdvancementUnlock list) =
        w.WriteStartArray "unlocks"

        for u in items do
            w.WriteStartObject()

            match u with
            | OccupationUnlock v -> text w "kind" "occupation"; text w "value" v
            | AbilityUnlock v -> text w "kind" "ability"; text w "value" v
            | AdvancementTakenUnlock v -> text w "kind" "advancement"; text w "value" v
            | ConditionUnlock v -> text w "kind" "condition"; text w "value" v
            | PossessionUnlock(CardDefinitionId v) -> text w "kind" "possession"; text w "value" v
            | ResourceUnlock(resource, atLeast) ->
                text w "kind" "resource"
                text w "value" resource
                w.WriteNumber("atLeast", atLeast)

            w.WriteEndObject()

        w.WriteEndArray()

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
            p.DegreeTable |> Option.iter (fun t -> text w "degreeTable" t)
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
            c.Art |> Option.iter (fun a -> w.WriteString("art", a))

            if c.TextOnly then
                w.WriteBoolean("textOnly", true)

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
        if not package.Occupations.IsEmpty then
            w.WriteStartArray "occupations"

            for o in package.Occupations do
                w.WriteStartObject()
                text w "id" o.Id
                text w "label" o.Label
                strings w "abilities" o.Abilities
                pairs w "allocations" o.Allocations
                strings w "requires" o.Requires
                strings w "conflicts" o.Conflicts
                opt w "startingDeck" o.StartingDeck
                w.WriteEndObject()

            w.WriteEndArray()

        if not package.Advancements.IsEmpty then
            w.WriteStartArray "advancements"

            for a in package.Advancements do
                w.WriteStartObject()
                text w "id" a.Id
                text w "label" a.Label
                strings w "requires" a.Requires
                strings w "grants" a.Grants
                pairs w "resourceChanges" a.ResourceChanges
                a.Deck |> Option.iter (deckRule w)
                if not a.Unlocks.IsEmpty then unlocks w a.Unlocks
                if a.Approval = GameMasterApproval then text w "approval" "gameMaster"
                w.WriteEndObject()

            w.WriteEndArray()

        if not package.Attributions.IsEmpty then
            w.WriteStartArray "attributions"

            for a in package.Attributions do
                w.WriteStartObject()
                text w "subject" a.Subject
                text w "source" a.Source
                text w "permission" (match a.Permission with Permitted -> "permitted" | Restricted -> "restricted" | PermissionUnknown -> "unknown")
                w.WriteEndObject()

            w.WriteEndArray()

        match package.Handoff with
        | Some policy ->
            let action =
                function
                | Carry -> "carry"
                | Reset -> "reset"
                | Expire -> "expire"
                | Transform into -> "transform:" + into

            w.WriteStartObject "handoff"
            text w "injuries" (action policy.Injuries)

            if not policy.Resources.IsEmpty then
                w.WriteStartArray "resources"

                for r in policy.Resources do
                    w.WriteStartObject()
                    text w "resource" r.Resource
                    text w "action" (action r.Action)
                    w.WriteEndObject()

                w.WriteEndArray()

            text w "consequences" (action policy.Consequences)
            w.WriteEndObject()
        | None -> ()

        if not package.Items.IsEmpty then
            w.WriteStartArray "items"

            for i in package.Items do
                w.WriteStartObject()
                text w "card" (let (CardDefinitionId id) = i.Card in id)

                strings
                    w
                    "restrictions"
                    (i.Restrictions
                     |> List.map (function
                         | Undroppable -> "undroppable"
                         | Untransferable -> "untransferable"
                         | RecoverByGameMasterOnly -> "recoverByGameMasterOnly"))

                strings w "conditions" i.Conditions
                w.WriteEndObject()

            w.WriteEndArray()

        if not package.DegreeTables.IsEmpty then
            w.WriteStartArray "degreeTables"

            for t in package.DegreeTables do
                w.WriteStartObject()
                text w "id" t.Id
                text w "label" t.Label
                text w "basis" (match t.Basis with RollTotal -> "rollTotal" | OpposedMargin -> "opposedMargin" | TargetMargin -> "targetMargin")
                w.WriteStartArray "degrees"

                for d in t.Degrees do
                    w.WriteStartObject()
                    text w "id" d.Id
                    text w "label" d.Label
                    text w "summary" d.Summary
                    d.AtLeast |> Option.iter (fun n -> w.WriteNumber("atLeast", n))
                    d.AtMost |> Option.iter (fun n -> w.WriteNumber("atMost", n))
                    w.WriteEndObject()

                w.WriteEndArray()
                w.WriteEndObject()

            w.WriteEndArray()

        if not package.Capabilities.IsEmpty then
            w.WriteStartArray "capabilities"

            for c in package.Capabilities do
                w.WriteStartObject()
                text w "id" c.Id
                text w "label" c.Label
                text w "summary" c.Summary
                strings w "suppressedBy" c.SuppressedBy
                w.WriteEndObject()

            w.WriteEndArray()

        w.WriteStartObject "settings"
        w.WriteStartObject "seats"
        text w "lateJoin" (match package.Settings.Seats.LateJoin with DealOpeningOnJoin -> "dealOpeningOnJoin" | NoOpeningDeal -> "noOpeningDeal")
        text w "reclaim" (match package.Settings.Seats.Reclaim with RetainHand -> "retainHand" | RedealOpening -> "redealOpening")

        // Written only when not the default, so existing packages keep their bytes.
        if package.Settings.Seats.ControllerChange = RedealOpening then
            text w "controllerChange" "redealOpening"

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

        // Written only when not the default, so existing packages keep their bytes.
        let turns = package.Settings.Turns

        if turns <> TurnPolicy.conversational then
            w.WriteStartObject "turns"
            text w "order" (match turns.Order with Conversational -> "conversational" | Initiative -> "initiative")
            turns.TimerSeconds |> Option.iter (fun s -> w.WriteNumber("timerSeconds", s))
            turns.NarrativePrompt |> Option.iter (text w "narrativePrompt")
            w.WriteEndObject()

        if package.Settings.Groups <> GroupPolicy.established then
            w.WriteStartObject "groups"
            w.WriteBoolean("playersMayLeave", package.Settings.Groups.PlayersMayLeave)
            w.WriteEndObject()

        w.WriteEndObject()
        w.WriteEndObject()
        w.Flush()
        Encoding.UTF8.GetString(buffer.WrittenSpan) + "\n"

