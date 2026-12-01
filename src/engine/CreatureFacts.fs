namespace Aevor.Engine

open Aevor.Contracts

/// A character the table knows (`CharacterAdded` is a table-wide fact): who
/// owns it decides which one a seat spends from.
type CharacterFact =
    { Id: EntityId
      Name: string
      Owner: SeatId option }

/// A nonplayer creature and the capabilities the pinned package gave it (AV-038).
type CreatureFact =
    { Id: EntityId
      Name: string
      Capabilities: CapabilityDefinition list
      /// The ids the table has been shown; a game master also holds the rest.
      Revealed: string list }

/// A group whose members share the pooled resources and the group's conditions (AV-038).
type GroupFact =
    { Id: EntityId
      Name: string
      Members: EntityId list
      Pooled: string list }

/// How creature and group events change what a viewer knows (AV-038,
/// DF-AEVOR-2026-0020). A creature's capabilities arrive for a game master in
/// `CreatureCapabilitiesSet` and for everyone, one at a time, in
/// `CapabilityRevealed`.
[<RequireQualifiedAccess>]
module CreatureFacts =
    let private upsert (creature: CreatureFact) (creatures: CreatureFact list) =
        (creatures |> List.filter (fun c -> c.Id <> creature.Id)) @ [ creature ]

    let private character (id: EntityId) (name: string) (characters: CharacterFact list) =
        (characters |> List.filter (fun c -> c.Id <> id)) @ [ { Id = id; Name = name; Owner = None } ]

    let apply (event: RoomEvent) (characters: CharacterFact list, creatures: CreatureFact list, groups: GroupFact list) =
        let withGroup change = groups |> List.map change
        let released (id: EntityId) (g: GroupFact) = { g with Members = g.Members |> List.filter ((<>) id) }

        match event with
        | CreatureAdded(id, name, capabilities) -> character id name characters, upsert { Id = id; Name = name; Capabilities = capabilities; Revealed = capabilities |> List.map _.Id } creatures, groups
        | CreatureIntroduced(id, name) ->
            let known = creatures |> List.tryFind (fun c -> c.Id = id)
            let caps, shown = known |> Option.map (fun c -> c.Capabilities, c.Revealed) |> Option.defaultValue ([], [])
            character id name characters, upsert { Id = id; Name = name; Capabilities = caps; Revealed = shown } creatures, groups
        | CreatureCapabilitiesSet(id, capabilities) ->
            characters, creatures |> List.map (fun c -> if c.Id = id then { c with Capabilities = capabilities } else c), groups
        | CapabilityRevealed(id, capability) ->
            let add (c: CreatureFact) =
                if c.Id = id && not (c.Capabilities |> List.exists (fun x -> x.Id = capability.Id)) then
                    { c with Capabilities = c.Capabilities @ [ capability ]; Revealed = c.Revealed @ [ capability.Id ] }
                elif c.Id = id then
                    { c with Revealed = c.Revealed @ [ capability.Id ] }
                else
                    c

            characters, creatures |> List.map add, groups
        | GroupFormed(id, name, members, pooled) ->
            characters, creatures, (groups |> List.filter (fun g -> g.Id <> id)) @ [ { Id = id; Name = name; Members = members; Pooled = pooled } ]
        | GroupDisbanded group -> characters, creatures, groups |> List.filter (fun g -> g.Id <> group)
        | GroupMemberRemoved(group, removed) -> characters, creatures, withGroup (fun g -> if g.Id = group then released removed g else g)
        | _ -> characters, creatures, groups
