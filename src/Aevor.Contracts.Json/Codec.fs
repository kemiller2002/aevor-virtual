namespace Aevor.Contracts

open System.Text.Json
open System.Text.Json.Serialization

[<RequireQualifiedAccess>]
module Codec =
    let options: JsonSerializerOptions =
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
                      typeof<RollRequest>, o.WithSkippableOptionFields(SkippableOptionFields.Always)
                      typeof<ProjectedEvent>, o.WithSkippableOptionFields(SkippableOptionFields.Always) ])
            .ToJsonSerializerOptions()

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
