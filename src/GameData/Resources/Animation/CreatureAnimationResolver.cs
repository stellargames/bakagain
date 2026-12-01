namespace GameData.Resources.Animation;

using System;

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

    private static AnimationRule Rule(CreatureAnimationRules rules, CreatureAnimationKind kind) =>
        rules.Animations.TryGetValue(kind, out AnimationRule? r)
            ? r
            : throw new ArgumentException($"The creature animation rules have no '{kind}' animation.", nameof(kind));
}
