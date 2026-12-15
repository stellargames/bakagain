namespace GameData.Resources.Animation;

using System;
using System.Collections.Generic;

/// <summary>A range of positions in a creature's slot mesh (or the walk's bitmap column group).</summary>
public readonly record struct OriginalRun(int Start, int Frames, bool Mirrored);

/// <summary>Turns <see cref="CreatureAnimationRules"/> into the runs and delays the original's <c>startCreatureBitmapAnimation</c> computes.</summary>
public static class CreatureAnimationResolver {
    /// <summary>Arena frame length at Normal combat speed.</summary>
    private const double MsPerTick = 60.0;

    /// <summary>The original's startCreatureBitmapAnimation @0x5ec23: Three forces the octant even; above 4 mirrors to 8 - octant; frame base is
    /// facing * framesPerFacing/2 (Three) or facing * framesPerFacing (Five). Octant -1 counts as 0.</summary>
    public static OriginalRun RunFor(CreatureAnimationRules rules, CreatureAnimationKind kind, int octant) {
        AnimationRule r = Rule(rules, kind);
        int facing = Math.Max(0, octant);
        bool three = r.Facings == FacingRule.Three;
        if (three) {
            facing -= facing % 2;
        }
        bool mirrored = facing > 4;
        if (mirrored) {
            facing = 8 - facing;
        }
        int start = r.FramesPerFacing > 1
            ? facing * (three ? r.FramesPerFacing >> 1 : r.FramesPerFacing)
            : facing >> 1;
        return new OriginalRun(start, r.FramesPerFacing, mirrored);
    }

    /// <summary>The walking sprite's first column for an octant: the idle rule's run, as <c>EncounterActorPose.SpriteColumn</c>.
    /// Outside 0..7 it is column 0, unmirrored.</summary>
    public static int WalkColumn(CreatureAnimationRules rules, int octant, out bool mirrored) {
        if (octant < 0 || octant > 7) {
            mirrored = false;
            return 0;
        }
        OriginalRun run = RunFor(rules, CreatureAnimationKind.Idle, octant);
        mirrored = run.Mirrored;
        return run.Start;
    }

    /// <summary>Arena frames one step lasts. {Min, Max}: Min + (roll mod range), masked to non-negative so every
    /// roll agrees with <c>CreatureAnimationStep.NextGaitDelay</c> (<c>(roll &amp; 7) + 8</c> on 480..900).</summary>
    public static int FrameTicks(AnimationDuration d, int roll, bool first) {
        if (first && d.First.HasValue) {
            return MsToTicks(d.First.Value);
        }
        if (d.Min.HasValue && d.Max.HasValue) {
            int min = MsToTicks(d.Min.Value);
            int span = Math.Max(1, MsToTicks(d.Max.Value) - min + 1);
            return min + (roll & 0x7FFFFFFF) % span;
        }
        return MsToTicks(d.Ms ?? d.Min ?? d.Max ?? 0);
    }

    /// <summary>The nearest arena frame at Normal speed, never below one.</summary>
    public static int MsToTicks(int ms) => Math.Max(1, (int)Math.Round(ms / MsPerTick, MidpointRounding.AwayFromZero));

    /// <summary>A package run: the sheet frames of <see cref="Tag"/> in order (From..To; <see cref="Direction"/> says how to play them).</summary>
    public sealed record PackageRun(string Tag, IReadOnlyList<int> FrameIndices, bool Mirrored, PlayDirection Direction) {
        // PlayOrder's answer, built on first ask: a sprite asks every rendered frame. A race builds it twice, equal.
        internal IReadOnlyList<int>? Order;
    }

    /// <summary>Package facing fallback for octant o (-1 counts as 0): tag <c>kind_o</c>, else <c>kind_(8-o)</c> mirrored,
    /// else the same two for o made even (o - o%2, as the original's Three rule), else the kind's lowest-octant tag
    /// unmirrored (<see cref="LowestFacing"/>), else the idle by the same steps. The reader rejects a package
    /// without any idle tag, so this always finds a run for a package it built.
    /// Resolved once per (kind, octant) and kept on the package (<see cref="CreaturePackage.Runs"/>): sprites ask every frame.</summary>
    public static PackageRun RunFor(CreaturePackage p, CreatureAnimationKind kind, int octant) {
        var key = (kind, Math.Max(0, octant));
        if (p.Runs.TryGetValue(key, out PackageRun? run)) {
            return run;
        }
        run = TryRunFor(p, kind, octant) ?? LowestFacing(p, kind)
            ?? TryRunFor(p, CreatureAnimationKind.Idle, octant) ?? LowestFacing(p, CreatureAnimationKind.Idle)
            ?? throw new InvalidOperationException($"Creature package '{p.Id}' has no idle tag.");
        p.Runs.TryAdd(key, run);
        return run;
    }

    /// <summary>The facing steps only (own, mirror, even, even mirror), or null.</summary>
    public static PackageRun? TryRunFor(CreaturePackage p, CreatureAnimationKind kind, int octant) {
        int o = Math.Max(0, octant);
        return Facing(p, kind, o) ?? Facing(p, kind, o - o % 2);
    }

    /// <summary>The kind's tag with the lowest octant, unmirrored, or null when the package has no tag of that kind.</summary>
    public static PackageRun? LowestFacing(CreaturePackage p, CreatureAnimationKind kind) {
        for (int o = 0; o < 8; o++) {
            PackageRun? run = Tagged(p, kind, o, false);
            if (run != null) {
                return run;
            }
        }
        return null;
    }

    /// <summary>
    /// THE way to time a package frame (arena frames at Normal): the run's tag user data replaces only what it names.
    /// <c>first</c> replaces the first step; <c>random</c> [min,max] (both present) replaces every other step, re-rolled
    /// with <paramref name="roll"/>; otherwise the step takes the frame's own <see cref="PackageFrame.Ticks"/>.
    /// </summary>
    public static int PackageFrameTicks(CreaturePackage p, PackageRun run, int frameIndexInRun, int roll, bool first) {
        AnimationDuration? d = p.Tags.TryGetValue(run.Tag, out PackageTag? t) ? t.Random : null;
        if (first && d?.First != null) {
            return MsToTicks(d.First.Value);
        }
        if (d?.Min != null && d.Max != null) {
            return FrameTicks(new AnimationDuration { Min = d.Min, Max = d.Max }, roll, false);
        }
        return p.Frames[run.FrameIndices[frameIndexInRun]].Ticks;
    }

    /// <summary>Gait steps per cell an original creature walks: one half of its three-frame ping-pong, so each
    /// step reads as a stride. The one value every walk (the world's, the arena's, the run-off) counts in.
    /// ponytail: a flat count per cell; the original resets the walk animation on every step (animateCombatActorMove @0x64a90)
    /// rather than running it on, and that look was not asked for.</summary>
    public const int GaitStepsPerCell = 3;

    /// <summary>Walking steps per cell scale with the idle run so the legs cover the same stride:
    /// <c>GaitStepsPerCell (3) x (frames - 1) / 2</c>, at least 1 (3 frames give 3, 5 give 6).</summary>
    public static int WalkStepsPerCell(CreaturePackage p, int octant) =>
        Math.Max(1, GaitStepsPerCell * (RunFor(p, CreatureAnimationKind.Idle, octant).FrameIndices.Count - 1) / 2);

    /// <summary>
    /// The order a one-shot run (an attack, the death) shows its frames, as indices into <see cref="PackageRun.FrameIndices"/>:
    /// forward, reversed, or there and back once (ping-pong). It ends on the last shown, which holds.
    /// </summary>
    public static IReadOnlyList<int> PlayOrder(PackageRun run) => run.Order ??= BuildPlayOrder(run);

    private static IReadOnlyList<int> BuildPlayOrder(PackageRun run) {
        int n = run.FrameIndices.Count;
        var order = new List<int>();
        for (int i = 0; i < n; i++) {
            order.Add(run.Direction == PlayDirection.Reverse ? n - 1 - i : i);
        }
        if (run.Direction == PlayDirection.PingPong) {
            for (int i = n - 2; i >= 0; i--) {
                order.Add(i);
            }
        }
        return order;
    }

    /// <summary>
    /// One step of a looping run (the idle, the walk) of <paramref name="count"/> frames: ping-pong bounces at both
    /// ends as the original's gait does (0,1,2,1,0...; <c>EncounterActorPose.Advance</c> for three), the others wrap.
    /// <paramref name="frame"/> is the loop position; <see cref="LoopShown"/> turns it into the frame shown.
    /// </summary>
    public static void AdvanceLoop(ref int frame, ref bool advancing, int count, PlayDirection direction) {
        if (count <= 1) {
            frame = 0;
            return;
        }
        frame %= count;
        if (direction != PlayDirection.PingPong) {
            frame = (frame + 1) % count;
        } else if (advancing ? frame == count - 1 : frame == 0) {
            advancing = !advancing;
            frame += advancing ? 1 : -1;
        } else {
            frame += advancing ? 1 : -1;
        }
    }

    /// <summary>The index into the run a loop position shows: reversed for a reverse tag.</summary>
    public static int LoopShown(int frame, int count, PlayDirection direction) {
        if (count <= 0) {
            return 0;
        }
        int f = frame % count;
        return direction == PlayDirection.Reverse ? count - 1 - f : f;
    }

    /// <summary>
    /// World units per SHEET pixel: <c>creature.json</c>'s <see cref="CreaturePackage.PixelSize"/> (world units per
    /// original pixel) or else the median of <paramref name="perOriginalPixel"/> (each original frame's world units per
    /// original pixel), over <see cref="CreaturePackage.Scale"/>. Null when neither is known.
    /// </summary>
    public static double? WorldPerSheetPixel(CreaturePackage p, IEnumerable<double> perOriginalPixel) {
        double? perPixel = p.PixelSize;
        if (perPixel == null) {
            var sorted = new List<double>(perOriginalPixel);
            if (sorted.Count == 0) {
                return null;
            }
            sorted.Sort();
            int mid = sorted.Count / 2;
            perPixel = sorted.Count % 2 == 1 ? sorted[mid] : (sorted[mid - 1] + sorted[mid]) / 2;
        }
        return perPixel / p.Scale;
    }

    /// <summary>
    /// World units per SHEET pixel for one frame: its own <see cref="PackageFrame.WorldPerOriginalPixel"/> (creature.json's
    /// <c>FrameSizes</c>; the original sizes every frame separately) over <see cref="CreaturePackage.Scale"/>, else
    /// <paramref name="packageWorldPerSheetPixel"/> (<see cref="WorldPerSheetPixel"/>).
    /// </summary>
    public static double FrameWorldPerSheetPixel(CreaturePackage p, int frame, double packageWorldPerSheetPixel) =>
        frame >= 0 && frame < p.Frames.Count && p.Frames[frame].WorldPerOriginalPixel is double own
            ? own / p.Scale
            : packageWorldPerSheetPixel;

    private static PackageRun? Facing(CreaturePackage p, CreatureAnimationKind kind, int o) =>
        Tagged(p, kind, o, false) ?? Tagged(p, kind, 8 - o, true);

    private static PackageRun? Tagged(CreaturePackage p, CreatureAnimationKind kind, int o, bool mirrored) {
        string name = $"{kind}_{o}".ToLowerInvariant();
        if (o < 0 || o > 7 || !p.Tags.TryGetValue(name, out PackageTag? t)) {
            return null;
        }
        var frames = new List<int>();
        for (int i = t.From; i <= t.To; i++) {
            frames.Add(i);
        }
        return new PackageRun(name, frames, mirrored, t.Direction);
    }

    private static AnimationRule Rule(CreatureAnimationRules rules, CreatureAnimationKind kind) =>
        rules.Animations.TryGetValue(kind, out AnimationRule? r)
            ? r
            : throw new ArgumentException($"The creature animation rules have no '{kind}' animation.", nameof(kind));
}
