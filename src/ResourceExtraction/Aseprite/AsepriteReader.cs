namespace ResourceExtraction.Aseprite;

using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using GameData.Resources.Animation;

/// <summary>Reads an Aseprite/LibreSprite "Export Sprite Sheet" JSON (hash or array frames). Unknown fields are ignored.</summary>
public static class AsepriteReader {
    public static AsepriteSheet Read(string json) {
        JsonDocument doc;
        try {
            doc = JsonDocument.Parse(json);
        } catch (JsonException e) {
            throw new InvalidDataException("Not valid JSON: " + e.Message, e);
        }
        using (doc) {
            try {
                return Build(doc.RootElement);
            } catch (Exception e) when (e is InvalidOperationException || e is FormatException || e is KeyNotFoundException) {
                throw new InvalidDataException("Malformed Aseprite sheet JSON: " + e.Message, e);
            }
        }
    }

    private static AsepriteSheet Build(JsonElement root) {
        if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("frames", out var frames)) {
            throw new InvalidDataException("Aseprite JSON has no 'frames'.");
        }
        var list = new List<AsepriteFrame>();
        if (frames.ValueKind == JsonValueKind.Object) {
            foreach (var p in frames.EnumerateObject()) {
                list.Add(ReadFrame(p.Name, p.Value));
            }
        } else if (frames.ValueKind == JsonValueKind.Array) {
            foreach (var f in frames.EnumerateArray()) {
                list.Add(ReadFrame(Req(f, "filename").GetString() ?? "", f));
            }
        } else {
            throw new InvalidDataException("Aseprite 'frames' must be an object or an array.");
        }

        var tags = new List<AsepriteTag>();
        var slices = new List<AsepriteSlice>();
        string image = "";
        var size = new SheetSize(0, 0);
        if (root.TryGetProperty("meta", out var meta) && meta.ValueKind == JsonValueKind.Object) {
            if (meta.TryGetProperty("image", out var im) && im.ValueKind == JsonValueKind.String) {
                image = im.GetString()!;
            }
            if (meta.TryGetProperty("size", out var sz)) {
                size = ReadSize(sz);
            }
            if (meta.TryGetProperty("frameTags", out var ft) && ft.ValueKind == JsonValueKind.Array) {
                foreach (var t in ft.EnumerateArray()) {
                    string tagName = Req(t, "name").GetString() ?? "";
                    int from = Req(t, "from").GetInt32(), to = Req(t, "to").GetInt32();
                    if (from < 0 || to < from || (list.Count > 0 && to >= list.Count)) {
                        throw new InvalidDataException($"Tag '{tagName}' has an invalid frame range {from}..{to} (sheet has {list.Count} frames).");
                    }
                    tags.Add(new AsepriteTag(tagName, from, to, ReadDirection(t), Str(t, "data")));
                }
            }
            if (meta.TryGetProperty("slices", out var sl) && sl.ValueKind == JsonValueKind.Array) {
                foreach (var s in sl.EnumerateArray()) {
                    var keys = new List<AsepriteSliceKey>();
                    if (s.TryGetProperty("keys", out var ks) && ks.ValueKind == JsonValueKind.Array) {
                        foreach (var k in ks.EnumerateArray()) {
                            (int, int)? pivot = null;
                            if (k.TryGetProperty("pivot", out var pv) && pv.ValueKind == JsonValueKind.Object) {
                                pivot = (Req(pv, "x").GetInt32(), Req(pv, "y").GetInt32());
                            }
                            keys.Add(new AsepriteSliceKey(Req(k, "frame").GetInt32(), ReadRect(Req(k, "bounds")), pivot));
                        }
                    }
                    slices.Add(new AsepriteSlice(Req(s, "name").GetString() ?? "", keys));
                }
            }
        }
        return new AsepriteSheet(list, tags, slices, image, size);
    }

    private static AsepriteFrame ReadFrame(string name, JsonElement f) {
        if (f.ValueKind != JsonValueKind.Object) {
            throw new InvalidDataException($"Frame '{name}' is not an object.");
        }
        if (f.TryGetProperty("rotated", out var rot) && rot.ValueKind == JsonValueKind.True) {
            throw new InvalidDataException($"Frame '{name}' is rotated — rotated frames are not supported — export without rotation.");
        }
        var rect = ReadRect(Req(f, "frame"));
        bool trimmed = f.TryGetProperty("trimmed", out var tr) && tr.ValueKind == JsonValueKind.True;
        var sss = f.TryGetProperty("spriteSourceSize", out var s) ? ReadRect(s) : new SheetRect(0, 0, rect.W, rect.H);
        var src = f.TryGetProperty("sourceSize", out var ss) ? ReadSize(ss) : new SheetSize(rect.W, rect.H);
        int dur = f.TryGetProperty("duration", out var d) ? d.GetInt32() : 100;
        return new AsepriteFrame(name, rect, trimmed, sss, src, dur);
    }

    // "pingpong_reverse" (newer Aseprite) has no equivalent; it maps to PingPong.
    private static PlayDirection ReadDirection(JsonElement t) => Str(t, "direction") switch {
        null or "forward" => PlayDirection.Forward,
        "reverse" => PlayDirection.Reverse,
        "pingpong" or "pingpong_reverse" => PlayDirection.PingPong,
        var other => throw new InvalidDataException($"Unknown tag direction '{other}'.")
    };

    private static string? Str(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    private static JsonElement Req(JsonElement e, string name) {
        if (e.ValueKind != JsonValueKind.Object || !e.TryGetProperty(name, out var v)) {
            throw new InvalidDataException($"Missing '{name}'.");
        }
        return v;
    }

    private static SheetRect ReadRect(JsonElement e) =>
        new(Req(e, "x").GetInt32(), Req(e, "y").GetInt32(), Req(e, "w").GetInt32(), Req(e, "h").GetInt32());

    private static SheetSize ReadSize(JsonElement e) => new(Req(e, "w").GetInt32(), Req(e, "h").GetInt32());
}
