namespace GameData.Resources.Animation;

using System;
using System.Collections.Generic;

/// <summary>
/// One frame of a creature package's sheet. <see cref="SheetRect"/> is where the (possibly trimmed) picture is
/// on the sheet; <see cref="SpriteSourceSize"/> is where that picture sits on the frame's untrimmed canvas of
/// <see cref="SourceSize"/> (for an untrimmed frame: 0,0 and the full size). <see cref="AnchorInFrame"/> (the
/// feet point) is in untrimmed canvas coordinates, so a renderer places the trimmed rect at
/// <c>SpriteSourceSize.X/Y - AnchorInFrame</c> relative to the feet. On a MIRRORED run the feet are at
/// <c>SourceSize.W - AnchorInFrame.X</c>. <see cref="Ticks"/> = arena frames at Normal. <see cref="WorldPerOriginalPixel"/>
/// is the frame's own size from <c>creature.json</c>'s <c>FrameSizes</c> (null: the package's; see
/// <see cref="CreatureAnimationResolver.FrameWorldPerSheetPixel"/>). <see cref="Name"/> is the sheet JSON's frame name
/// (e.g. <c>GOR 50 tween</c>), the name a frame is talked about by.
/// </summary>
public sealed record PackageFrame(SheetRect SheetRect, SheetRect SpriteSourceSize, SheetSize SourceSize, (int X, int Y) AnchorInFrame, int Ticks,
    double? WorldPerOriginalPixel = null, string? Name = null);

/// <summary>An Aseprite tag: frames <see cref="From"/>..<see cref="To"/>. <see cref="Random"/> is the tag's
/// user-data duration (<c>{"random":[min,max],"first":f}</c>, ms): <c>First</c> replaces only the first step, <c>Min</c>/<c>Max</c>
/// the other steps (only when both are present); time a step with <see cref="CreatureAnimationResolver.PackageFrameTicks"/>.</summary>
public sealed record PackageTag(int From, int To, PlayDirection Direction, AnimationDuration? Random);

/// <summary>The sheet's palette indices (row-major, <see cref="Width"/> x <see cref="Height"/>), its PLTE and its tRNS
/// (<see cref="Alpha"/>, per pen, missing pens opaque; null without one), for an indexed sheet. Whether it is drawn as
/// game pens is decided by the loader, which knows the game palette.</summary>
public sealed record PackageIndexedSheet(int Width, int Height, byte[] Indices, (byte R, byte G, byte B)[] Palette, byte[]? Alpha = null);

/// <summary>An original game frame a package frame stands for: image <see cref="Index"/> of the sprite file
/// <see cref="SpriteKey"/> (e.g. <c>GOB1</c>), drawn at (<see cref="AtX"/>, <see cref="AtY"/>) on the package frame's canvas.</summary>
public sealed record OriginalFrameRef(string SpriteKey, int Index, int AtX, int AtY);

/// <summary>
/// A modder's creature package (TASK-1166, layer 2): an Aseprite sheet export plus <c>creature.json</c>. Built by
/// <c>CreaturePackageReader</c>; runs come from <see cref="CreatureAnimationResolver"/>.
/// </summary>
public sealed class CreaturePackage : IResource {
    public CreaturePackage(string id) {
        Id = id;
    }

    public string Id { get; }

    public ResourceType Type => ResourceType.CREATURE;

    /// <summary>Sheet pixels per original pixel.</summary>
    public float Scale { get; init; }

    /// <summary>World units per ORIGINAL pixel, when <c>creature.json</c> says so (a sheet pixel is this over <see cref="Scale"/>;
    /// <see cref="CreatureAnimationResolver.WorldPerSheetPixel"/>).</summary>
    public double? PixelSize { get; init; }

    /// <summary><c>creature.json</c>'s anchor, the fallback for frames without an <c>anchor</c> slice key.</summary>
    public (int X, int Y)? Anchor { get; init; }

    public IReadOnlyList<PackageFrame> Frames { get; init; } = new List<PackageFrame>();

    /// <summary>By tag name, case-insensitive.</summary>
    public IReadOnlyDictionary<string, PackageTag> Tags { get; init; } = new Dictionary<string, PackageTag>();

    public PackageIndexedSheet? IndexedSheet { get; init; }

    /// <summary>Frames that are original game frames by reference (<c>creature.json</c>'s <c>FromOriginal</c>), by frame index; empty when absent.</summary>
    public IReadOnlyDictionary<int, OriginalFrameRef> FromOriginal { get; init; } = new Dictionary<int, OriginalFrameRef>();

    /// <summary>A copy of this package with <paramref name="sheet"/> as its indexed sheet.</summary>
    public CreaturePackage WithIndexedSheet(PackageIndexedSheet sheet) => new(Id) {
        Scale = Scale, PixelSize = PixelSize, Anchor = Anchor, Frames = Frames, Tags = Tags, IndexedSheet = sheet,
        FromOriginal = FromOriginal, SheetPng = SheetPng, Warnings = Warnings,
    };

    /// <summary>The sheet PNG as read from the package, for drawing it in full colour (an RGBA sheet, or an indexed
    /// one whose palette is not the game's).</summary>
    public byte[]? SheetPng { get; init; }

    /// <summary>The sheet PNG read as indexed colour.</summary>
    public bool Indexed => IndexedSheet != null;

    /// <summary>Resolved runs by (kind, octant), filled by <see cref="CreatureAnimationResolver.RunFor(CreaturePackage, CreatureAnimationKind, int)"/>:
    /// a cache of what the tags above already decide, not state. Concurrent, so a reader thread and the main thread may share a package.</summary>
    internal System.Collections.Concurrent.ConcurrentDictionary<(CreatureAnimationKind Kind, int Octant), CreatureAnimationResolver.PackageRun> Runs { get; } = new();

    /// <summary>The part of frame <paramref name="frame"/> that is drawn (pen 0 is transparent), in pixels from its
    /// rect's top-left; null when the sheet is not indexed or the frame is empty. A package frame is often a whole
    /// creature canvas (a body lying in a 101x82 frame drew 44x19), so this, not the rect, is what a click should hit.</summary>
    public SheetRect? DrawnBounds(int frame) {
        if (IndexedSheet is not { } s || frame < 0 || frame >= Frames.Count) {
            return null;
        }
        SheetRect r = Frames[frame].SheetRect;
        int x0 = int.MaxValue, y0 = int.MaxValue, x1 = -1, y1 = -1;
        for (int y = 0; y < r.H; y++) {
            int row = (r.Y + y) * s.Width + r.X;
            for (int x = 0; x < r.W; x++) {
                if (s.Indices[row + x] != 0) {
                    x0 = Math.Min(x0, x);
                    x1 = Math.Max(x1, x);
                    y0 = Math.Min(y0, y);
                    y1 = Math.Max(y1, y);
                }
            }
        }
        return x1 < 0 ? null : new SheetRect(x0, y0, x1 - x0 + 1, y1 - y0 + 1);
    }

    /// <summary>What the reader found worth a log line (idle fallbacks, bad tag data); the loader logs them.</summary>
    public IReadOnlyList<string> Warnings { get; init; } = new List<string>();
}
