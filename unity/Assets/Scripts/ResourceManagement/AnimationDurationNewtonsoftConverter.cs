namespace BakAgain.ResourceManagement {
    using System;
    using GameData.Resources.Animation;
    using Newtonsoft.Json;
    using Newtonsoft.Json.Linq;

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
}
