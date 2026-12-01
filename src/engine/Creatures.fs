namespace Aevor.Engine

open Aevor.Contracts
open Aevor.Engine.Protocol
open Aevor.Engine.View

/// Creatures and groups (AV-038): a compact reference listing only each
/// creature's active capabilities, and groups with their shared pools. What
/// is active is `Capability.isActive` over the creature's own and its group's
/// conditions, as the events report them; the client decides nothing else.
[<RequireQualifiedAccess>]
module Creatures =
    let private text name value = name, Value(Text value)
    let private flag name value = name, Value(Flag value)

    /// Capability slots per projected row: Limen items cannot nest, so a longer
    /// list continues in a further row.
    [<Literal>]
    let private Slots = 8

    /// The capabilities the pinned package lets a creature have.
    let offered (model: Model) = Package.capabilities model

    /// The resources a group may pool: the package's, as (id, label).
    let poolable (model: Model) = Package.resources model

    let private isGm (model: Model) = model.Seat |> Option.exists (Facts.isGameMaster model.Facts)

    /// The viewer's own character that belongs to a group.
    let private ownMember (model: Model) (group: EntityId) =
        model.Seat
        |> Option.bind (fun me ->
            Facts.groupMembers model.Facts group
            |> List.tryFind (fun m -> model.Facts.Characters |> List.exists (fun c -> c.Id = m && c.Owner = Some me)))

    let handles = set [ "creatureName"; "pickCapability"; "addCreature"; "groupName"; "pickMember"; "pickPooled"; "formGroup"; "revealCapability"; "disbandGroup"; "leaveGroup" ]

    let private toggle item list = if List.contains item list then list |> List.filter ((<>) item) else list @ [ item ]

    let update (model: Model) (name: string) (key: string option) (value: string) : Model * Request list =
        let draft change = { model with Draft = change model.Draft }, []
        let d = model.Draft

        match name, key with
        | "creatureName", _ -> draft (fun d -> { d with CreatureName = value })
        | "pickCapability", Some k -> draft (fun d -> { d with CreaturePick = toggle k d.CreaturePick })
        | "addCreature", _ ->
            if d.CreatureName.Trim() = "" then
                { model with Standing = Declined "Name the creature before adding it." }, []
            else
                let sent, requests = Act.guarded model "Add a creature" (AddCreature(d.CreatureName.Trim(), d.CreaturePick))
                { sent with Draft = { sent.Draft with CreatureName = ""; CreaturePick = [] } }, requests
        | "groupName", _ -> draft (fun d -> { d with GroupName = value })
        | "pickMember", Some k -> draft (fun d -> { d with GroupMembers = toggle (EntityId k) d.GroupMembers })
        | "pickPooled", Some k -> draft (fun d -> { d with GroupPooled = toggle k d.GroupPooled })
        | "formGroup", _ ->
            if d.GroupName.Trim() = "" || d.GroupMembers.IsEmpty then
                { model with Standing = Declined "Name the group and choose at least one member." }, []
            else
                let sent, requests = Act.guarded model "Form a group" (FormGroup(d.GroupName.Trim(), d.GroupMembers, d.GroupPooled))
                { sent with Draft = { sent.Draft with GroupName = ""; GroupMembers = []; GroupPooled = [] } }, requests
        | "revealCapability", Some k ->
            // The row key is "<entity>/<capability>"; entity ids hold no slash.
            match k.IndexOf '/' with
            | -1 -> model, []
            | i -> Act.guarded model "Show a capability to the table" (RevealCapability(EntityId(k.Substring(0, i)), k.Substring(i + 1)))
        | "disbandGroup", Some k -> Act.guarded model "End a group" (DisbandGroup(EntityId k))
        | "leaveGroup", Some k ->
            // The seat's own character in that group; the host decides whether it may go.
            match ownMember model (EntityId k) with
            | Some character -> Act.guarded model "Leave a group" (LeaveGroup(EntityId k, character))
            | None -> model, []
        | _ -> model, []

    let private slots (prefix: string) (values: string list) =
        [ for slot in 1..Slots do
              let v = values |> List.tryItem (slot - 1)
              yield $"{prefix}{slot}", Text(v |> Option.defaultValue "")
              yield $"skip{slot}", Flag v.IsNone ]

    /// One creature's compact reference: only the capabilities its conditions leave active.
    let private reference (gm: bool) (facts: Facts) (creature: CreatureFact) =
        let (EntityId key) = creature.Id
        let conditions = Facts.conditionsOf facts creature.Id
        let group = Facts.groupOf facts creature.Id

        let active =
            creature.Capabilities
            |> List.filter (Capability.isActive conditions)
            |> List.map (fun c ->
                let hidden = gm && not (List.contains c.Id creature.Revealed)
                $"{c.Label}: {c.Summary}" + (if hidden then " (not yet shown to the table)" else ""))

        let parts = if active.IsEmpty then [ [] ] else List.chunkBySize Slots active

        parts
        |> List.mapi (fun part shown ->
            [ "key", Text $"{key}-{part}"
              "name", Text(if part = 0 then creature.Name else $"{creature.Name}, continued")
              "group", Text(group |> Option.map (fun g -> $"In the group {g.Name}.") |> Option.defaultValue "")
              "conditions",
              Text(if conditions.IsEmpty then "No conditions." else "Conditions: " + (conditions |> Set.toList |> String.concat ", ") + ".")
              "noneActive", Flag active.IsEmpty
              "someActive", Flag(not active.IsEmpty) ]
            @ slots "capability" shown)

    let private pool (model: Model) (gm: bool) (facts: Facts) (group: GroupFact) =
        let (EntityId key) = group.Id

        let balances =
            group.Pooled
            |> List.map (fun r ->
                let label = Catalogue.resourceLabel r

                match facts.Resources.TryFind(group.Id, r) with
                | Some(now, _) -> $"{label} {now}"
                | None -> $"{label}, at its starting value")

        [ "key", Text key
          "name", Text group.Name
          "members", Text("Members: " + (group.Members |> List.map (Facts.ownerLabel facts) |> String.concat ", ") + ".")
          "pool", Text(if balances.IsEmpty then "No shared pool." else "Shared pool: " + String.concat "; " balances + ".")
          "noControls", Flag(not gm)
          "noLeave", Flag(gm || not (Package.playersMayLeave model) || (ownMember model group.Id).IsNone) ]

    /// The capabilities only a game master holds so far: one row each, to show the table.
    let private unshown (facts: Facts) =
        [ for c in facts.Creatures do
              let (EntityId e) = c.Id

              for d in c.Capabilities |> List.filter (fun d -> not (List.contains d.Id c.Revealed)) ->
                  [ "key", Text $"{e}/{d.Id}"; "label", Text $"{c.Name}: {d.Label}" ] ]

    let view (model: Model) : ViewState =
        let facts = model.Facts
        let gm = isGm model
        let d = model.Draft
        let choice key label picked = [ "key", Text key; "label", Text label; "picked", Flag picked; "pickedLabel", Text(if picked then "Chosen" else "") ]

        [ flag "showCreatures" (gm || not facts.Creatures.IsEmpty || not facts.Groups.IsEmpty)
          flag "noCreatures" (facts.Creatures.IsEmpty && facts.Groups.IsEmpty)
          "creatures", Items(facts.Creatures |> List.collect (reference gm facts))
          "groups", Items(facts.Groups |> List.map (pool model gm facts))
          flag "canRevealCapability" (gm && not (unshown facts).IsEmpty)
          "unshownCapabilities", Items(unshown facts)
          flag "canAddCreature" gm
          text "creatureNameValue" d.CreatureName
          flag "noCapabilityChoices" (offered model).IsEmpty
          "capabilityChoices", Items(offered model |> List.map (fun c -> choice c.Id c.Label (List.contains c.Id d.CreaturePick)))
          flag "canFormGroup" (gm && not facts.Characters.IsEmpty)
          text "groupNameValue" d.GroupName
          "memberChoices",
          Items(facts.Characters |> List.map (fun c -> let (EntityId k) = c.Id in choice k c.Name (List.contains c.Id d.GroupMembers)))
          "pooledChoices", Items(poolable model |> List.map (fun (r, label) -> choice r $"Share {label}" (List.contains r d.GroupPooled))) ]
