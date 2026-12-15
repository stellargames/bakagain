namespace GameData.Resources.Animation;

using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Runtime.Serialization;
using System.Text.Json;
using System.Text.Json.Serialization;

/// <summary>The creature animation runs the combat arena plays (the original's combat-actor animation slots).</summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum CreatureAnimationKind { Idle, Death, Swing, Thrust, Crossbow, Windup, Cast }

/// <summary>Five: octants 0..4 have runs, 5..7 mirror 3..1. Three: octant made even first, 6 mirrors 2.</summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum FacingRule { Five, Three }

/// <summary>Forward holds the last frame; PingPong loops (the idle).</summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum PlayDirection { Forward, PingPong, Reverse }

/// <summary>
/// How long a frame stays on screen, in ms at Normal combat speed. JSON is a bare number
/// (<see cref="Ms"/>, every frame) or an object with <c>First</c>, <c>Min</c>, <c>Max</c> (re-rolled per step).
/// </summary>
[JsonConverter(typeof(AnimationDurationJsonConverter))]
public sealed class AnimationDuration {
    public int? Ms { get; set; }
    public int? First { get; set; }
    public int? Min { get; set; }
    public int? Max { get; set; }
}

public sealed class AnimationDurationJsonConverter : JsonConverter<AnimationDuration> {
    public override AnimationDuration Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) {
        if (reader.TokenType == JsonTokenType.Number) {
            return new AnimationDuration { Ms = reader.GetInt32() };
        }
        var d = new AnimationDuration();
        if (reader.TokenType != JsonTokenType.StartObject) {
            throw new JsonException("A duration is a number or an object.");
        }
        while (reader.Read() && reader.TokenType != JsonTokenType.EndObject) {
            string name = reader.GetString()!;
            reader.Read();
            int? value = reader.TokenType == JsonTokenType.Null ? (int?)null : reader.GetInt32();
            switch (name) {
                case "Ms": d.Ms = value; break;
                case "First": d.First = value; break;
                case "Min": d.Min = value; break;
                case "Max": d.Max = value; break;
                default: throw new JsonException($"Unknown duration field '{name}'.");
            }
        }
        return d;
    }

    public override void Write(Utf8JsonWriter writer, AnimationDuration value, JsonSerializerOptions options) {
        if (value.Ms.HasValue && !value.First.HasValue && !value.Min.HasValue && !value.Max.HasValue) {
            writer.WriteNumberValue(value.Ms.Value);
            return;
        }
        writer.WriteStartObject();
        if (value.Ms.HasValue) { writer.WriteNumber("Ms", value.Ms.Value); }
        if (value.First.HasValue) { writer.WriteNumber("First", value.First.Value); }
        if (value.Min.HasValue) { writer.WriteNumber("Min", value.Min.Value); }
        if (value.Max.HasValue) { writer.WriteNumber("Max", value.Max.Value); }
        writer.WriteEndObject();
    }
}

/// <summary>One animation's rule: which combat-actor animation slot and bitmap, its shape, and its timing.</summary>
public sealed class AnimationRule {
    public int Slot { get; set; }
    public int Bitmap { get; set; }
    public int FramesPerFacing { get; set; }
    public FacingRule Facings { get; set; }
    public AnimationDuration Duration { get; set; } = new AnimationDuration();
    public PlayDirection Direction { get; set; } = PlayDirection.Forward;
}

/// <summary>
/// The shared creature animation rules (TASK-1166): rules only, no per-creature entries. Shipped as
/// the embedded <c>Content/creature-animations.json</c>; a mod overrides it with <c>DAT/CREATANI.json</c>.
/// </summary>
public sealed class CreatureAnimationRules : IResource {
    public const string ResourceId = "CREATANI.DAT";
    private const string EmbeddedName = "creature-animations.json";

    public CreatureAnimationRules(string id) {
        Id = id;
    }

    public CreatureAnimationRules() : this(ResourceId) {
    }

    public static CreatureAnimationRules CreateShipped(string id = ResourceId) {
        CreatureAnimationRules shipped = FromJson(ReadEmbedded());
        return new CreatureAnimationRules(id) { Version = shipped.Version, Animations = shipped.Animations };
    }

    public static CreatureAnimationRules FromJson(string json) =>
        JsonSerializer.Deserialize<CreatureAnimationRules>(json)
        ?? throw new InvalidDataException("Empty creature animation rules document.");

    internal static string ReadEmbedded() {
        Assembly asm = typeof(CreatureAnimationRules).Assembly;
        foreach (string name in asm.GetManifestResourceNames()) {
            if (name.EndsWith(EmbeddedName, StringComparison.Ordinal)) {
                using Stream s = asm.GetManifestResourceStream(name)!;
                using var r = new StreamReader(s);
                return r.ReadToEnd();
            }
        }
        throw new InvalidOperationException($"{EmbeddedName} is not embedded in GameData.");
    }

    [JsonIgnore]
    [IgnoreDataMember] // kept out of the Newtonsoft merge baseline, so a mod naming it is told
    public string Id { get; }

    [JsonIgnore]
    [IgnoreDataMember] // kept out of the Newtonsoft merge baseline, so a mod naming it is told
    public ResourceType Type => ResourceType.DAT;

    public int Version { get; set; }

    public Dictionary<CreatureAnimationKind, AnimationRule> Animations { get; set; } = new Dictionary<CreatureAnimationKind, AnimationRule>();
}
