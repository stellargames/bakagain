namespace GameData.Resources.Animation;

using System;
using System.Collections.Generic;

/// <summary>A range of positions in a creature's slot mesh (or the walk's bitmap column group).</summary>
public readonly record struct OriginalRun(int Start, int Frames, bool Mirrored);

/// <summary>Turns <see cref="CreatureAnimationRules"/> into the runs and delays the original's <c>combat_actor_anim_play</c> computes.</summary>
public static class CreatureAnimationResolver {
    /// <summary>Arena frame length at Normal combat speed.</summary>
    private const double MsPerTick = 60.0;

    /// <summary>CACTOR.C:1856-1883: Three forces the octant even; above 4 mirrors to 8 - octant; frame base is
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
    public sealed record PackageRun(string Tag, IReadOnlyList<int> FrameIndices, bool Mirrored, PlayDirection Direction);

    /// <summary>Package facing fallback for octant o (-1 counts as 0): tag <c>kind_o</c>, else <c>kind_(8-o)</c> mirrored,
    /// else the same two for o made even (o - o%2, as CACTOR's Three rule), else the idle by the same steps.
    /// The reader guarantees the idle resolves for every octant.</summary>
    public static PackageRun RunFor(CreaturePackage p, CreatureAnimationKind kind, int octant) =>
        TryRunFor(p, kind, octant)
        ?? TryRunFor(p, CreatureAnimationKind.Idle, octant)
        ?? throw new InvalidOperationException($"Creature package '{p.Id}' has no idle for octant {octant}.");

    /// <summary>The run of <paramref name="kind"/> itself, or null when the package would fall back to the idle.</summary>
    public static PackageRun? TryRunFor(CreaturePackage p, CreatureAnimationKind kind, int octant) {
        int o = Math.Max(0, octant);
        return Facing(p, kind, o) ?? Facing(p, kind, o - o % 2);
    }

    /// <summary>Walking steps per cell scale with the idle run so the legs cover the same stride:
    /// <c>GaitStepsPerCell (3) x (frames - 1) / 2</c>, at least 1 (3 frames give 3, 5 give 6).</summary>
    public static int WalkStepsPerCell(CreaturePackage p, int octant) =>
        Math.Max(1, 3 * (RunFor(p, CreatureAnimationKind.Idle, octant).FrameIndices.Count - 1) / 2);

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
