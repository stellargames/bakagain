namespace ResourceExtraction.Aseprite;

using System.Collections.Generic;
using GameData.Resources.Animation;

public sealed record AsepriteFrame(string Name, SheetRect Frame, bool Trimmed, SheetRect SpriteSourceSize, SheetSize SourceSize, int DurationMs);

/// <summary>Data is the tag's user-data string, verbatim (null when absent).</summary>
public sealed record AsepriteTag(string Name, int From, int To, PlayDirection Direction, string? Data);

public sealed record AsepriteSliceKey(int Frame, SheetRect Bounds, (int X, int Y)? Pivot);

public sealed record AsepriteSlice(string Name, IReadOnlyList<AsepriteSliceKey> Keys);

public sealed record AsepriteSheet(
    IReadOnlyList<AsepriteFrame> Frames, IReadOnlyList<AsepriteTag> Tags, IReadOnlyList<AsepriteSlice> Slices,
    string Image, SheetSize Size);
