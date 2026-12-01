namespace BakAgain.ResourceManagement {
    using System;
    using System.Linq;
    using BakAgain.Core;
    using GameData.Resources.Animation;
    using Newtonsoft.Json;
    using Newtonsoft.Json.Linq;
    using ILogger = Microsoft.Extensions.Logging.ILogger;

    /// <summary>
    /// Newtonsoft's reading of a creature animation <see cref="AnimationDuration"/>, in the same shape as the
    /// shipped file (GameData's System.Text.Json converter, which Newtonsoft does not see): a bare number for a
    /// fixed duration, an object with <c>First</c>/<c>Min</c>/<c>Max</c> for a re-rolled one. Writing the merge
    /// baseline in that shape is what makes a mod's object REPLACE a fixed duration (a number) but MERGE into a
    /// re-rolled one (an object), so <c>{"Max":1200}</c> on the idle keeps its First and Min.
    /// </summary>
    internal sealed class AnimationDurationNewtonsoftConverter : JsonConverter<AnimationDuration> {
        public override AnimationDuration ReadJson(JsonReader reader, Type objectType, AnimationDuration existingValue,
            bool hasExistingValue, JsonSerializer serializer) {
            JToken token = JToken.Load(reader);
            if (token.Type == JTokenType.Integer) {
                return new AnimationDuration { Ms = token.Value<int>() };
            }
            if (token is JObject o) {
                return new AnimationDuration {
                    Ms = o.Value<int?>("Ms"), First = o.Value<int?>("First"), Min = o.Value<int?>("Min"), Max = o.Value<int?>("Max")
                };
            }
            throw new JsonSerializationException($"A duration is a number or an object, not {token.Type}.");
        }

        public override void WriteJson(JsonWriter writer, AnimationDuration value, JsonSerializer serializer) {
            if (value.Ms.HasValue && value.First == null && value.Min == null && value.Max == null) {
                writer.WriteValue(value.Ms.Value);
                return;
            }
            var o = new JObject();
            if (value.Ms.HasValue) { o["Ms"] = value.Ms.Value; }
            if (value.First.HasValue) { o["First"] = value.First.Value; }
            if (value.Min.HasValue) { o["Min"] = value.Min.Value; }
            if (value.Max.HasValue) { o["Max"] = value.Max.Value; }
            o.WriteTo(writer);
        }
    }

    /// <summary>
    /// Puts a creature animation rules document's animation names onto the shipped keys before the merge. A key
    /// written in another case (<c>"swing"</c>) would otherwise sit beside <c>"Swing"</c> and replace the whole
    /// entry at <c>ToObject</c> (shape fields 0, the idle's PingPong lost); a name that is no animation would fail
    /// the whole document. Each is logged once. A duration written <c>{"Ms": n}</c> becomes the number n, so it replaces
    /// the shipped duration whole.
    /// </summary>
    internal static class CreatureAnimationOverlay {
        private static readonly ILogger Logger = LogManager.LoggerFactory.CreateLogger(nameof(CreatureAnimationOverlay));

        internal static void Normalise(JObject overlay) {
            if (!(overlay["Animations"] is JObject animations)) {
                return;
            }
            foreach (JProperty property in animations.Properties().ToList()) {
                string name = Enum.GetNames(typeof(CreatureAnimationKind))
                    .FirstOrDefault(n => string.Equals(n, property.Name, StringComparison.OrdinalIgnoreCase));
                if (name == property.Name) {
                    continue;
                }
                property.Remove();
                if (name == null) {
                    Logger.LogWarning("{Id}: '{Name}' is not a creature animation ({Known}); it is ignored.",
                        CreatureAnimationRules.ResourceId, property.Name, string.Join(", ", Enum.GetNames(typeof(CreatureAnimationKind))));
                    continue;
                }
                Logger.LogWarning("{Id}: animation '{Name}' is read as '{Shipped}'; write the names in PascalCase.",
                    CreatureAnimationRules.ResourceId, property.Name, name);
                if (animations[name] is JObject existing && property.Value is JObject value) {
                    existing.Merge(value);
                } else {
                    animations[name] = property.Value;
                }
            }
            foreach (JProperty animation in animations.Properties()) {
                FixedDurationAsNumber(animation.Value as JObject);
            }
        }

        // {"Ms": n} alone is a fixed duration, written as the number n so it REPLACES the shipped duration as a bare
        // number does: merged into a re-rolled {First, Min, Max} it became Ms beside Min/Max, invalid, and was reset.
        private static void FixedDurationAsNumber(JObject animation) {
            JProperty duration = animation?.Properties()
                .FirstOrDefault(p => string.Equals(p.Name, "Duration", StringComparison.OrdinalIgnoreCase));
            if (duration?.Value is JObject { Count: 1 } d && d.Properties().First() is { } only
                && string.Equals(only.Name, "Ms", StringComparison.OrdinalIgnoreCase) && only.Value.Type == JTokenType.Integer) {
                duration.Value = only.Value;
            }
        }
    }
}
