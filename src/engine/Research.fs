namespace Aevor.Engine

open Aevor.Contracts
open Aevor.Engine.Protocol
open Aevor.Engine.View

/// The research screens of a real table (AV-068, AV-066, AV-151, AV-141,
/// AV-140, AV-071): what a seat agrees to share, one-action flags, and a
/// game master's blind-playtest, uncertainty and observed-decision records.
/// Every control is optional and none holds up play. The table decides what is
/// recorded; a seat that has not agreed is told so plainly (`Play`). A
/// practice table has none of it (AV-138).
[<RequireQualifiedAccess>]
module Research =
    let private text name value = name, Value(Text value)
    let private flag name value = name, Value(Flag value)

    let handles =
        set
            [ "consentScope"; "consentExperience"; "recordConsent"; "withdrawConsent"; "flagKind"; "flagNote"; "explainFlag"
              "passageKind"; "passageRef"; "passageText"; "interpretation"; "flagUncertainty"
              "packet"; "declareBlind"; "assistance"; "recordAssistance"
              "decisionSubject"; "decisionSeconds"; "observeDecision"; "observeUnseen"
              "debrief"; "submitDebrief"; "revision"; "submitRevision" ]

    /// The words the host refuses with (`AEVOR.RESEARCH.SESSION_NOT_ENDED`,
    /// `AEVOR.RESEARCH.DEBRIEF_ALREADY_SUBMITTED`), so a page that checks first
    /// and a host that refuses say the same thing (DF-AEVOR-2026-0018). A test
    /// keeps them equal to `ResearchDecisions`.
    let sessionNotEndedText = "The debrief opens when the session has ended."

    let debriefAlreadySubmittedText = "Your debrief is already recorded; there is one for each seat."

    let private isGm (model: Model) = model.Seat |> Option.exists (Facts.isGameMaster model.Facts)

    /// Research controls exist only at a real table, for a seated viewer.
    let shown (model: Model) = not model.Practice && model.Seat.IsSome

    let scopes =
        [ ShareFlags, "flags", "my flags and the notes I add to them"
          ShareDebrief, "debrief", "my debrief"
          ShareTiming, "timing", "the timing of my actions and decisions"
          ShareInExport, "export", "my part in the research export, under a code and never my name" ]

    let private scopeKey (s: ConsentScope) = scopes |> List.pick (fun (x, k, _) -> if x = s then Some k else None)

    let kinds =
        [ Confusion, "confusion", "I was confused"
          Friction, "friction", "Something got in the way"
          RuleLookup, "rule-lookup", "I had to look up a rule"
          AutomatedOperation, "automated", "The table did a step a game master would do by hand"
          CumbersomeOnPaper, "paper", "This step is cumbersome on paper" ]

    let private kindLabel k = kinds |> List.pick (fun (x, _, l) -> if x = k then Some l else None)

    let private passageKinds = [ RulePassage, "rule", "A rule"; CardPassage, "card", "A card"; ScenarioPassage, "scenario", "A scenario" ]

    /// How familiar the participant says they are; entirely optional (AV-068, AV-072).
    let experiences =
        [ Some Newcomer, "newcomer", "Newcomer: I am new to the game"
          Some Familiar, "familiar", "Familiar: I have played a few times"
          Some Veteran, "veteran", "Veteran: I know it well"
          None, "none", "I would rather not say" ]

    let private recordedExperience (model: Model) = model.Facts.Research.Consent |> Option.bind _.Experience

    /// The choice shown: the one being made, else the one on record, which a
    /// new consent keeps unless the participant changes it.
    let private chosenExperience (model: Model) = model.Draft.Research.Experience |> Option.defaultValue (recordedExperience model)

    /// The scopes shown ticked: the ones being chosen, else those on record.
    let private ticked (model: Model) =
        model.Draft.Research.Scopes
        |> Option.defaultValue (model.Facts.Research.Consent |> Option.map _.Scopes |> Option.defaultValue [])

    let private draft (model: Model) (change: ResearchDraft -> ResearchDraft) =
        { model with Draft = { model.Draft with Research = { change model.Draft.Research with Told = "" } } }, []

    /// Research is held only by connection, never by the session's state.
    let private told (model: Model) (why: string) =
        { model with Draft = { model.Draft with Research = { model.Draft.Research with Told = why } } }, []

    /// Sends a research action; `group` names the typed text to clear once it is confirmed.
    let private send (model: Model) (group: string) (label: string) (command: RoomCommand) =
        match Play.unavailable model with
        | Some reason -> told model reason
        | None ->
            let sent = Act.send (fst (told model "")) (Play.researchPrefix + label) command

            let clearing = sent.LastCommand |> Option.map (fun (id, _) -> id, group)
            { sent with Draft = { sent.Draft with Research = { sent.Draft.Research with Clearing = clearing } } }, []

    let private nothingTyped (model: Model) what = told model $"Write {what} first."

    let private seconds (typed: string) =
        match System.Int32.TryParse(typed.Trim()) with
        | true, n when n >= 0 && n <= 3600 -> Some n
        | _ -> None

    /// What a passage is called to its author.
    let private passageLabel (text: TextRef) =
        match text with
        | DebriefText _ -> "Your debrief"
        | FlagExplanationText _ -> "Your note on a flag"
        | ObservationText _ -> "Your observation"

    /// The words of one of this seat's own passages, as the table last recorded them.
    let private wordsOf (model: Model) (text: TextRef) =
        match text with
        | DebriefText _ -> model.Facts.Research.Debrief
        | FlagExplanationText id -> model.Facts.Research.Flags |> List.tryPick (fun f -> if f.Id = id then f.Note else None)
        | ObservationText _ -> None

    /// The passage the reviewer asked this seat to revise, with its current words.
    let private revisionAsked (model: Model) : (TextRef * string) option =
        model.Facts.Research.Reviews
        |> Map.toList
        |> List.tryPick (fun (text, outcome) -> if outcome = RevisionRequested then wordsOf model text |> Option.map (fun w -> text, w) else None)

    let private reviewKey (text: TextRef) =
        match text with
        | DebriefText _ -> "debrief"
        | FlagExplanationText(FlagId id) -> $"flag-{id}"
        | ObservationText(EventId id) -> $"observation-{id}"

    let private reviewState (outcome: ReviewOutcome) =
        match outcome with
        | Approved -> "The reviewer approved this version for the research export."
        | Omitted -> "The reviewer left this out of the research export."
        | RevisionRequested -> "The reviewer asks you for a revised version. Nothing was changed or removed for you."

    let update (model: Model) (name: string) (key: string option) (value: string) (isChecked: bool option) : Model * Request list =
        let r = model.Draft.Research
        let trimmed (s: string) = s.Trim()

        match name, key with
        | "consentScope", Some k ->
            let now = ticked model
            let scope = scopes |> List.pick (fun (s, key, _) -> if key = k then Some s else None)
            let next = if defaultArg isChecked false then (if List.contains scope now then now else now @ [ scope ]) else now |> List.filter ((<>) scope)
            draft model (fun d -> { d with Scopes = Some next })
        | "consentExperience", Some k ->
            match experiences |> List.tryFind (fun (_, key, _) -> key = k) with
            | Some(chosen, _, _) -> draft model (fun d -> { d with Experience = Some chosen })
            | None -> model, []
        | "recordConsent", _ ->
            send model "scopes" "record my choices" (RecordConsent { Scopes = ticked model; Experience = chosenExperience model })
        | "withdrawConsent", _ ->
            send model "scopes" "withdraw my consent" (RecordConsent { Scopes = []; Experience = recordedExperience model })
        | "flagKind", Some k ->
            match kinds |> List.tryFind (fun (_, key, _) -> key = k) with
            | Some(kind, _, label) -> send model "" $"flag: {label}" (FlagFriction kind)
            | None -> model, []
        | "flagNote", _ -> draft model (fun d -> { d with Note = value })
        | "explainFlag", _ ->
            match model.Facts.Research.Flags |> List.tryFindBack (fun f -> f.Note.IsNone), trimmed r.Note with
            | _, "" -> nothingTyped model "your note"
            | Some flag, note ->
                send model "note" "add a note to my flag" (ExplainFlag(flag.Id, note))
            | None, _ -> model, []
        | "passageKind", Some k ->
            match passageKinds |> List.tryFind (fun (_, key, _) -> key = k) with
            | Some(kind, _, _) -> draft model (fun d -> { d with PassageKind = kind })
            | None -> model, []
        | "passageRef", _ -> draft model (fun d -> { d with PassageRef = value })
        | "passageText", _ -> draft model (fun d -> { d with PassageText = value })
        | "interpretation", _ -> draft model (fun d -> { d with Interpretation = value })
        | "flagUncertainty", _ ->
            match model.Rules with
            | None -> told model "The rules for this room have not loaded yet. Try again in a moment."
            | Some rules ->
                if trimmed r.PassageRef = "" || trimmed r.PassageText = "" || trimmed r.Interpretation = "" then
                    told model "Name the passage, quote its text and say how you read it."
                else
                    let passage = { Kind = r.PassageKind; Reference = trimmed r.PassageRef; Revision = rules.Package.Revision; Text = trimmed r.PassageText }
                    send model "passage" "flag an uncertain passage" (FlagUncertainty(passage, trimmed r.Interpretation))
        | "packet", _ -> draft model (fun d -> { d with Packet = value })
        | "declareBlind", _ ->
            if trimmed r.Packet = "" then nothingTyped model "the packet version"
            else
                send model "packet" "declare a blind playtest" (DeclareBlindPlaytest(trimmed r.Packet))
        | "assistance", _ -> draft model (fun d -> { d with Assistance = value })
        | "recordAssistance", _ ->
            if trimmed r.Assistance = "" then nothingTyped model "what help was given"
            else
                send model "assistance" "record author assistance" (RecordAuthorAssistance(trimmed r.Assistance))
        | "debrief", _ -> draft model (fun d -> { d with Debrief = value })
        | "submitDebrief", _ ->
            if model.Facts.RoomState <> Ended then told model sessionNotEndedText
            elif model.Facts.Research.Debrief.IsSome then told model debriefAlreadySubmittedText
            elif trimmed r.Debrief = "" then nothingTyped model "your debrief"
            else send model "debrief" "send my debrief" (SubmitDebrief(trimmed r.Debrief))
        | "revision", _ -> draft model (fun d -> { d with Revision = value })
        | "submitRevision", _ ->
            match revisionAsked model with
            | None -> model, []
            | Some _ when trimmed r.Revision = "" -> nothingTyped model "your revised words"
            | Some(text, _) -> send model "revision" "send my revised words" (ReviseText(text, trimmed r.Revision))
        | "decisionSubject", _ -> draft model (fun d -> { d with DecisionSubject = value })
        | "decisionSeconds", _ -> draft model (fun d -> { d with DecisionSeconds = value })
        | ("observeDecision" | "observeUnseen"), _ ->
            let measured = if name = "observeUnseen" then Some None else seconds r.DecisionSeconds |> Option.map Some

            match trimmed r.DecisionSubject, measured with
            | "", _ -> nothingTyped model "what the decision was"
            | _, None -> told model "Enter whole seconds from 0 to 3600, or choose Not observed."
            | subject, Some secs ->
                send model "decision" "record an observed decision" (ObserveDecision(subject, secs))
        | _ -> model, []

    /// The host's own words on research, from its served statement, so the page
    /// says what the host says (AV-064).
    let private statement (model: Model) =
        model.Privacy
        |> Option.bind (fun p -> p.Sections |> List.tryFind (fun s -> s.Id = "research"))
        |> Option.map (fun s -> s.Points |> List.truncate 2 |> String.concat " ")
        |> Option.defaultValue "Research is optional. Nothing is recorded unless you choose it, and your choice never affects play."

    let private consentSummary (model: Model) =
        match model.Facts.Research.Consent with
        | None -> "You have not chosen yet. Nothing you do is recorded for research."
        | Some { Scopes = [] } -> "You have agreed to share nothing. Flags and notes are not recorded; play is not affected."
        | Some c ->
            let names = scopes |> List.filter (fun (s, _, _) -> List.contains s c.Scopes) |> List.map (fun (_, _, l) -> l) |> String.concat "; "
            $"You agreed to share: {names}. You can change or withdraw this at any time."

    let private observed (seconds: int option) =
        match seconds with
        | Some s -> $"{s} s"
        | None -> "Not observed"

    /// Says what sending a debrief needs and does, so a decline is no surprise (AV-067, AV-068).
    let private debriefHint (model: Model) =
        let agreed = model.Facts.Research.Consent |> Option.exists (fun c -> List.contains ShareDebrief c.Scopes)

        if agreed then "Optional. One debrief for each seat; you cannot change it once it is sent. Only you and the game master can read it."
        else "Optional. It is recorded only if you agree to share your debrief (tick it under Research above); otherwise nothing is recorded and what you typed stays here."

    let view (model: Model) : ViewState =
        let r = model.Draft.Research
        let facts = model.Facts.Research
        let on = shown model
        let gm = on && isGm model
        let blocked = (Play.unavailable model).IsSome

        let standing =
            match model.LastCommand, model.Standing with
            | _ when r.Told <> "" -> Some("rejected", r.Told)
            | Some(_, label), Declined why when label.StartsWith Play.researchPrefix -> Some("rejected", why)
            | Some(_, label), Sending _ when label.StartsWith Play.researchPrefix -> Some("pending", $"{label.Substring Play.researchPrefix.Length}: waiting for the table to confirm.")
            | Some(_, label), Settled _ when label.StartsWith Play.researchPrefix -> Some("confirmed", $"{label.Substring Play.researchPrefix.Length}: recorded.")
            | Some(_, label), NoAnswer _ when label.StartsWith Play.researchPrefix -> Some("unknown", $"{label.Substring Play.researchPrefix.Length}: no answer yet. It will be checked again when the connection returns.")
            | _ -> None

        let ticks = ticked model

        [ flag "showResearch" on
          flag "showGmResearch" gm
          flag "researchBlocked" blocked
          text "consentStatement" (statement model)
          text "consentSummary" (consentSummary model)
          "consentScopes",
          Items [ for s, key, label in scopes -> [ "key", Text key; "label", Text label; "checked", Flag(List.contains s ticks) ] ]
          "experienceChoices",
          Items [ for e, key, label in experiences -> [ "key", Text key; "label", Text label; "checked", Flag(e = chosenExperience model) ] ]
          "flagKinds", Items [ for _, key, label in kinds -> [ "key", Text key; "label", Text label; "blocked", Flag blocked ] ]
          flag "hasMyFlags" (not facts.Flags.IsEmpty)
          "myFlags",
          Items
              [ for f in facts.Flags |> List.rev |> List.truncate 8 ->
                    let (FlagId id) = f.Id
                    [ "key", Text id
                      "kind", Text(kindLabel f.Kind)
                      "note", Text(f.Note |> Option.map (fun n -> $"Your note: {n}") |> Option.defaultValue "No note added.") ] ]
          flag "canNoteFlag" (facts.Flags |> List.exists (fun f -> f.Note.IsNone))
          text "flagNoteValue" r.Note
          "passageKinds", Items [ for k, key, label in passageKinds -> [ "key", Text key; "label", Text label; "checked", Flag(k = r.PassageKind) ] ]
          text "passageRefValue" r.PassageRef
          text "passageTextValue" r.PassageText
          text "interpretationValue" r.Interpretation
          flag "blindDeclared" facts.Blind.IsSome
          flag "canDeclareBlind" facts.Blind.IsNone
          text "blindText" (facts.Blind |> Option.map (fun p -> $"This room is a blind playtest of packet {p}.") |> Option.defaultValue "")
          text "packetValue" r.Packet
          flag "hasAssistance" (not facts.Assistance.IsEmpty)
          "assistance", Items [ for i, note in List.indexed facts.Assistance -> [ "key", Text(string i); "note", Text note ] ]
          text "assistanceValue" r.Assistance
          text "assistanceHint" (if facts.Blind.IsSome then "Record any help from the author, so an assisted run can be told apart." else "Declare the blind playtest first; assistance is recorded against it.")
          flag "canRecordAssistance" facts.Blind.IsSome
          text "decisionSubjectValue" r.DecisionSubject
          text "decisionSecondsValue" r.DecisionSeconds
          flag "hasObserved" (not facts.Observed.IsEmpty)
          "observed", Items [ for i, (subject, secs) in List.indexed facts.Observed -> [ "key", Text(string i); "subject", Text subject; "seconds", Text(observed secs) ] ]
          text "uncertaintyCount" (if facts.Uncertainties = 0 then "No uncertain passage is recorded for research. Your ruling always stays in the table history; the flag is kept only if you agreed to share flags." else $"{facts.Uncertainties} uncertain passages flagged. Each ruling is also in the table's history.")
          flag "canDebrief" (on && model.Facts.RoomState = Ended && facts.Debrief.IsNone)
          text "debriefValue" r.Debrief
          text "debriefHint" (debriefHint model)
          flag "hasMyDebrief" facts.Debrief.IsSome
          text "myDebrief" (facts.Debrief |> Option.map (fun d -> $"Your debrief, as recorded: {d}") |> Option.defaultValue "")
          flag "hasReviews" (not facts.Reviews.IsEmpty)
          "myReviews",
          Items
              [ for KeyValue(text, outcome) in facts.Reviews ->
                    [ "key", Text(reviewKey text); "label", Text(passageLabel text); "state", Text(reviewState outcome) ] ]
          flag "canRevise" (on && (revisionAsked model).IsSome)
          text "revisionFor" (revisionAsked model |> Option.map (fun (_, w) -> $"Your words, as the reviewer read them: {w}") |> Option.defaultValue "")
          text "revisionValue" r.Revision
          flag "hasResearchStanding" standing.IsSome
          text "researchStandingState" (standing |> Option.map fst |> Option.defaultValue "idle")
          text "researchStandingText" (standing |> Option.map snd |> Option.defaultValue "") ]
