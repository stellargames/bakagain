namespace ResourceExtraction.Aseprite;

using System.IO;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using GameData.Resources.Animation;

/// <summary>Writes an <see cref="AsepriteSheet"/> as Aseprite's "Export Sprite Sheet" JSON, hash layout: the inverse of
/// <see cref="AsepriteReader"/> (frames, tags with direction and user data, slices with per-frame keys and pivots).</summary>
public static class AsepriteWriter {
    public static string Write(AsepriteSheet sheet, string format = "I8") {
        var ms = new MemoryStream();
        using (var w = new Utf8JsonWriter(ms, new JsonWriterOptions { Indented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping })) {
            w.WriteStartObject();
            w.WriteStartObject("frames");
            foreach (AsepriteFrame f in sheet.Frames) {
                w.WriteStartObject(f.Name);
                Rect(w, "frame", f.Frame);
                w.WriteBoolean("rotated", false);
                w.WriteBoolean("trimmed", f.Trimmed);
                Rect(w, "spriteSourceSize", f.SpriteSourceSize);
                Size(w, "sourceSize", f.SourceSize);
                w.WriteNumber("duration", f.DurationMs);
                w.WriteEndObject();
            }
            w.WriteEndObject();

            w.WriteStartObject("meta");
            w.WriteString("app", "https://www.aseprite.org/");
            w.WriteString("version", "1.3");
            w.WriteString("image", sheet.Image);
            w.WriteString("format", format);
            Size(w, "size", sheet.Size);
            w.WriteString("scale", "1");
            w.WriteStartArray("frameTags");
            foreach (AsepriteTag t in sheet.Tags) {
                w.WriteStartObject();
                w.WriteString("name", t.Name);
                w.WriteNumber("from", t.From);
                w.WriteNumber("to", t.To);
                w.WriteString("direction", t.Direction switch {
                    PlayDirection.PingPong => "pingpong",
                    PlayDirection.Reverse => "reverse",
                    _ => "forward",
                });
                w.WriteString("color", "#000000ff");
                if (t.Data != null) {
                    w.WriteString("data", t.Data);
                }
                w.WriteEndObject();
            }
            w.WriteEndArray();
            w.WriteStartArray("layers");
            w.WriteStartObject();
            w.WriteString("name", "Layer 1");
            w.WriteNumber("opacity", 255);
            w.WriteString("blendMode", "normal");
            w.WriteEndObject();
            w.WriteEndArray();
            w.WriteStartArray("slices");
            foreach (AsepriteSlice s in sheet.Slices) {
                w.WriteStartObject();
                w.WriteString("name", s.Name);
                w.WriteString("color", "#0000ffff");
                w.WriteStartArray("keys");
                foreach (AsepriteSliceKey k in s.Keys) {
                    w.WriteStartObject();
                    w.WriteNumber("frame", k.Frame);
                    Rect(w, "bounds", k.Bounds);
                    if (k.Pivot is (int x, int y)) {
                        w.WriteStartObject("pivot");
                        w.WriteNumber("x", x);
                        w.WriteNumber("y", y);
                        w.WriteEndObject();
                    }
                    w.WriteEndObject();
                }
                w.WriteEndArray();
                w.WriteEndObject();
            }
            w.WriteEndArray();
            w.WriteEndObject();
            w.WriteEndObject();
        }
        return Encoding.UTF8.GetString(ms.ToArray());
    }

    private static void Rect(Utf8JsonWriter w, string name, SheetRect r) {
        w.WriteStartObject(name);
        w.WriteNumber("x", r.X);
        w.WriteNumber("y", r.Y);
        w.WriteNumber("w", r.W);
        w.WriteNumber("h", r.H);
        w.WriteEndObject();
    }

    private static void Size(Utf8JsonWriter w, string name, SheetSize s) {
        w.WriteStartObject(name);
        w.WriteNumber("w", s.W);
        w.WriteNumber("h", s.H);
        w.WriteEndObject();
    }
}
