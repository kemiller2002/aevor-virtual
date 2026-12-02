namespace Aevor.Contracts

open System.Text.Json
open System.Text.Json.Serialization

/// A projected event written before `EventId` existed has no such property: it
/// reads as absent (None) instead of failing, so a browser tab open across a
/// deploy keeps working against an older body. Writing is unchanged: every
/// field, `EventId` included, is written (null when hidden), as the server
/// has always written the others (decision 15, DF-AEVOR-2026-0015).
type private ProjectedEventConverter(inner: JsonSerializerOptions) =
    inherit JsonConverter<ProjectedEvent>()

    override _.Read(reader: byref<Utf8JsonReader>, _typeToConvert: System.Type, _options: JsonSerializerOptions) : ProjectedEvent =
        match System.Text.Json.Nodes.JsonNode.Parse(&reader) with
        | :? System.Text.Json.Nodes.JsonObject as body ->
            if not (body.ContainsKey "EventId") then
                body["EventId"] <- null

            match JsonSerializer.Deserialize<ProjectedEvent>(body, inner) with
            | null -> raise (JsonException "A projected event is not empty.")
            | event -> event
        | _ -> raise (JsonException "A projected event is an object.")

    override _.Write(writer: Utf8JsonWriter, value: ProjectedEvent, _options: JsonSerializerOptions) =
        JsonSerializer.Serialize(writer, value, inner)

[<RequireQualifiedAccess>]
module Codec =
    let private plain: JsonSerializerOptions =
        JsonFSharpOptions
            .Default()
            .WithUnionAdjacentTag()
            .WithUnionTagName("kind")
            .WithUnionFieldsName("fields")
            .WithUnionNamedFields()
            .WithUnionUnwrapFieldlessTags()
            .WithUnionUnwrapSingleCaseUnions()
            .WithUnionUnwrapRecordCases()
            // A stored roll has no `Degree` or `Preset` (AV-024): absent
            // properties are omitted, so events written before they existed
            // decode and re-encode byte for byte, and a roll request without
            // a preset is the command older clients send. Every other option
            // keeps writing null.
            .WithOverrides(fun o ->
                dict
                    [ typeof<DiceResult>, o.WithSkippableOptionFields(SkippableOptionFields.Always)
                      typeof<RollRequest>, o.WithSkippableOptionFields(SkippableOptionFields.Always) ])
            .ToJsonSerializerOptions()

    let options: JsonSerializerOptions =
        let o = JsonSerializerOptions(plain)
        o.Converters.Insert(0, ProjectedEventConverter plain)
        o

    let encode (value: 'T) : string = JsonSerializer.Serialize<'T>(value, options)

    /// Decodes a value; a malformed or incompatible document is an Error that
    /// names the JSON path only, never the content.
    let decode<'T> (json: string) : Result<'T, string> =
        try
            match JsonSerializer.Deserialize(json, typeof<'T>, options) with
            | null -> Error "The document is empty."
            | value -> Ok(unbox<'T> value)
        with
        | :? JsonException as ex -> Error $"The document does not match {typeof<'T>.Name} at {ex.Path}."
        | :? System.NotSupportedException -> Error $"{typeof<'T>.Name} cannot be decoded."
