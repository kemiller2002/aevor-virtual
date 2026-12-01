module Aevor.Table.Tests.HandoffEffectsTests

open Xunit
open Aevor.Contracts
open Aevor.Table
open Aevor.Table.Tests.Harness

let private effects =
    { Handoff = HandoffId "h1"
      Policy = { Injuries = Carry; Resources = []; Consequences = Carry }
      Characters =
        [ { Character = EntityId "c1"
            Injuries =
              [ { Injury = { Id = "inj:c1:wounded"; Condition = "wounded" }; Action = Carry; Becomes = Some "wounded" }
                { Injury = { Id = "inj:c1:dazed"; Condition = "dazed" }; Action = Expire; Becomes = None } ]
            Resources = [] } ]
      Consequences = [] }

[<Fact>]
let ``recorded and applied handoff effects fold into the state; only injuries that carry keep their identity (AV-042)`` () =
    let events = startedOn itemful.Revision [ ada ]
    let recorded = appendEvents events gm [ GameMasters, HandoffEffectsRecorded effects ]
    Assert.Equal(effects, (state recorded).HandoffEffects[effects.Handoff])
    Assert.Equal(None, (state recorded).EffectsApplied)
    let applied = appendEvents recorded gm [ GameMasters, HandoffEffectsApplied effects ]
    Assert.Equal(Some effects.Handoff, (state applied).EffectsApplied)
    Assert.Equal<(string * (EntityId * string)) list>([ "inj:c1:wounded", (EntityId "c1", "wounded") ], (state applied).CarriedInjuries |> Map.toList)

[<Fact>]
let ``the host-only effects command is not decided yet by any seat until the feature PR (AV-042)`` () =
    let events = startedOn itemful.Revision [ ada ]
    Assert.True(run events gm (ApplyHandoffEffects effects) |> Result.isError)
