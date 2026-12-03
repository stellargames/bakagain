namespace ResourceExtraction.Aseprite;

using System;
using System.IO;
using GameData.Resources.Animation;
using GameData.Resources.Image;
using ResourceExtraction.Imaging;

/// <summary>Fills the frames a package takes from the original game (<see cref="CreaturePackage.FromOriginal"/>) into
/// a copy of its indexed sheet: the named image's original-pixel indices (as the full export pastes them), through the
/// colour-set LUT when the key has one, at the offset inside the frame's rect.</summary>
public static class CreaturePackageComposer {
    /// <param name="sets">The BMX image set by stem (<c>GOB1</c>), or null.</param>
    /// <param name="colorSetLuts">The <c>CS&lt;n&gt;.DAT</c> 256-entry LUT, or null.</param>
    public static PackageIndexedSheet Compose(CreaturePackage package, Func<string, ImageSet?> sets, Func<int, byte[]?> colorSetLuts) {
        PackageIndexedSheet src = package.IndexedSheet ?? throw Bad(package, "has no indexed sheet");
        var sheet = src with { Indices = (byte[])src.Indices.Clone() };
        // Aseprite's Merge Duplicates folds the (empty) referenced frames into one rect: each paste would overwrite the last.
        foreach (int a in package.FromOriginal.Keys) {
            foreach (int b in package.FromOriginal.Keys) {
                if (a < b && a >= 0 && b < package.Frames.Count && Overlap(package.Frames[a].SheetRect, package.Frames[b].SheetRect)) {
                    throw Bad(package, $"frames {a} and {b} name original images but overlap on the sheet (export with Merge Duplicates and Trim off)");
                }
            }
        }
        foreach ((int frameIndex, OriginalFrameRef r) in package.FromOriginal) {
            if (frameIndex < 0 || frameIndex >= package.Frames.Count) {
                throw Bad(package, $"names frame {frameIndex}, which does not exist");
            }
            PackageFrame frame = package.Frames[frameIndex];
            SheetRect rect = frame.SheetRect;
            // At is on the untrimmed canvas; a trimmed rect is not that canvas.
            if (frame.SpriteSourceSize != new SheetRect(0, 0, frame.SourceSize.W, frame.SourceSize.H)) {
                throw Bad(package, $"frame {frameIndex} names an original image but is trimmed (export with Trim off)");
            }
            (string stem, int cs) = CreatureColorSet.ParseVariantKey(r.SpriteKey);
            ImageSet set = sets(stem) ?? throw Bad(package, $"names {r.SpriteKey}, which the game does not have");
            if (r.Index < 0 || r.Index >= set.Images.Count) {
                throw Bad(package, $"names image {r.Index} of {r.SpriteKey}, which has {set.Images.Count}");
            }
            byte[]? lut = null;
            if (cs >= 0) {
                lut = colorSetLuts(cs) ?? throw Bad(package, $"names {r.SpriteKey}, but CS{cs}.DAT is missing");
                if (lut.Length != 256) {
                    throw Bad(package, $"CS{cs}.DAT is not 256 entries");
                }
            }
            (byte[] px, int w, int h) = CreatureExporter.OriginalPixels(set.Images[r.Index]);
            if (r.AtX < 0 || r.AtY < 0 || r.AtX + w > rect.W || r.AtY + h > rect.H
                || rect.X < 0 || rect.Y < 0 || rect.X + rect.W > sheet.Width || rect.Y + rect.H > sheet.Height) {
                throw Bad(package, $"frame {frameIndex}: {r.SpriteKey}#{r.Index} ({w}x{h} at {r.AtX},{r.AtY}) does not fit its {rect.W}x{rect.H} rect");
            }
            for (int y = 0; y < h; y++) {
                for (int x = 0; x < w; x++) {
                    byte p = px[y * w + x];
                    sheet.Indices[(rect.Y + r.AtY + y) * sheet.Width + rect.X + r.AtX + x] = lut == null ? p : lut[p];
                }
            }
        }
        return sheet;
    }

    private static bool Overlap(SheetRect a, SheetRect b) =>
        a.X < b.X + b.W && b.X < a.X + a.W && a.Y < b.Y + b.H && b.Y < a.Y + a.H;

    private static InvalidDataException Bad(CreaturePackage p, string what) => new($"Creature package {p.Id} {what}.");
}
