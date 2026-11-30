module Aevor.Rules.Tests.DealPlanTests

open Xunit
open Aevor.Contracts
open Aevor.Rules

let private random = RandomSource.deterministic 7UL
let private cards n = [ for i in 1..n -> CardCopyId $"c{i}" ]
let private seat s = SeatId s
let private hand s n : DrawRules.Recipient = { Seat = seat s; Hand = n }

let private granted (plan: DrawRules.DealPlan) =
    plan.Allocations |> List.map (fun a -> a.Cards.Length)

/// docs/requirements.md example: refill to three; hand sizes one, three and
/// four receive two, zero and zero cards (AV-108).
[<Fact>]
let ``refill to three deals two, zero and zero from a shared supply`` () =
    let plan = DrawRules.plan random Fixtures.exchangeRefill (Some 5) (cards 10) [] [ hand "a" 1; hand "b" 3; hand "c" 4 ]
    Assert.Equal<int list>([ 2; 0; 0 ], granted plan)
    Assert.Equal<int list>([ 2; 0; 0 ], plan.Allocations |> List.map _.Requested)
    Assert.Equal<CardCopyId list>(cards 10 |> List.skip 2, plan.Supply)

[<Fact>]
let ``a fixed opening deal gives each recipient three, one per round`` () =
    let plan = DrawRules.plan random Fixtures.firstSeatDeal None (cards 6) [] [ hand "b" 0; hand "a" 0 ]
    // Recipients are dealt in ascending seat id order, so a is dealt first.
    Assert.Equal<(SeatId * CardCopyId) list>(
        [ seat "a", CardCopyId "c1"; seat "b", CardCopyId "c2"; seat "a", CardCopyId "c3"; seat "b", CardCopyId "c4"; seat "a", CardCopyId "c5"; seat "b", CardCopyId "c6" ],
        plan.Dealt
    )

[<Fact>]
let ``complete-each-hand deals one recipient before the next`` () =
    let rule = { Fixtures.firstSeatDeal with DealOrder = CompleteEachHand; Quantity = Fixed 2 }
    let plan = DrawRules.plan random rule None (cards 4) [] [ hand "b" 0; hand "a" 0 ]
    Assert.Equal<SeatId list>([ seat "a"; seat "a"; seat "b"; seat "b" ], plan.Dealt |> List.map fst)

[<Fact>]
let ``concurrent last draw: exactly one recipient receives the final copy`` () =
    let one = { Fixtures.firstSeatDeal with Quantity = Fixed 1 }
    let plan = DrawRules.plan random one None (cards 1) [] [ hand "b" 0; hand "a" 0 ]
    Assert.Equal<int list>([ 1; 0 ], granted plan)
    Assert.Equal(1, plan.Dealt.Length)
    // The recipient that loses is told why (AV-114).
    Assert.True((plan.Allocations |> List.item 1).Reason.IsSome)
    Assert.True((plan.Allocations |> List.item 0).Reason.IsNone)

[<Fact>]
let ``round-robin shares a short supply fairly; complete-each-hand does not`` () =
    let rounds = DrawRules.plan random Fixtures.firstSeatDeal None (cards 4) [] [ hand "a" 0; hand "b" 0 ]
    Assert.Equal<int list>([ 2; 2 ], granted rounds)
    let complete = { Fixtures.firstSeatDeal with DealOrder = CompleteEachHand }
    Assert.Equal<int list>([ 3; 1 ], granted (DrawRules.plan random complete None (cards 4) [] [ hand "a" 0; hand "b" 0 ]))

[<Fact>]
let ``all-or-nothing gives a recipient everything or nothing`` () =
    let rule = { Fixtures.firstSeatDeal with Shortage = AllOrNothing; DealOrder = CompleteEachHand }
    let plan = DrawRules.plan random rule None (cards 4) [] [ hand "a" 0; hand "b" 0 ]
    Assert.Equal<int list>([ 3; 0 ], granted plan)
    Assert.Contains("all 3 or none", (plan.Allocations |> List.item 1).Reason.Value)

[<Fact>]
let ``recycling continues from the discards and moves each discard once (AV-112)`` () =
    let rule = { Fixtures.firstSeatDeal with Shortage = RecycleDiscards; Quantity = Fixed 3 }
    let plan = DrawRules.plan random rule None (cards 1) (cards 5 |> List.skip 1) [ hand "a" 0 ]
    Assert.Equal<int list>([ 3 ], granted plan)
    Assert.Equal<CardCopyId list>(cards 5 |> List.skip 1 |> List.sort, plan.Recycled |> List.sort)
    let all = (plan.Dealt |> List.map snd) @ plan.Supply
    Assert.Equal(5, all.Length)
    Assert.Equal(5, all |> List.distinct |> List.length)
    Assert.Equal(CardCopyId "c1", plan.Dealt.Head |> snd)

[<Fact>]
let ``when recycling still leaves too few, the draw is partial`` () =
    let rule = { Fixtures.firstSeatDeal with Shortage = RecycleDiscards; Quantity = Fixed 5 }
    let plan = DrawRules.plan random rule None (cards 1) [ CardCopyId "d1" ] [ hand "a" 0 ]
    Assert.Equal<int list>([ 2 ], granted plan)
    Assert.True(plan.Allocations.Head.Reason.IsSome)

[<Fact>]
let ``no recycling when supply suffices`` () =
    let rule = { Fixtures.firstSeatDeal with Shortage = RecycleDiscards }
    let plan = DrawRules.plan random rule None (cards 3) [ CardCopyId "d1" ] [ hand "a" 0 ]
    Assert.Empty(plan.Recycled)

[<Fact>]
let ``hand limit policies shape the plan (AV-111)`` () =
    let rule policy = { Fixtures.firstSeatDeal with HandLimit = policy }
    let run policy = granted (DrawRules.plan random (rule policy) (Some 4) (cards 9) [] [ hand "a" 2 ])
    Assert.Equal<int list>([ 2 ], run DrawToCapacity)
    Assert.Equal<int list>([ 0 ], run DeclineWholeDraw)
    Assert.Equal<int list>([ 3 ], run DrawThenDiscard)

[<Fact>]
let ``planning is deterministic for the same source`` () =
    let rule = { Fixtures.firstSeatDeal with Shortage = RecycleDiscards }
    let run () = DrawRules.plan (RandomSource.deterministic 3UL) rule None (cards 1) (cards 9 |> List.skip 1) [ hand "a" 0 ]
    Assert.Equal(run (), run ())
