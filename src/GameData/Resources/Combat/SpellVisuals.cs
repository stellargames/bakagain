namespace GameData.Resources.Combat;

using GameData.Resources.Animation;
using GameData.Resources.Spells;

/// <summary>The one-shot sequences a combat cast plays — <c>Spell_RunAnimationEffect</c>'s drawing arms
/// plus the spell-id special cases in <c>Cast_Spell</c>.</summary>
public enum SpellVisualKind {
    None,
    /// <summary>The world (not the HUD) jumps toward a palette colour, holds, and fades back
    /// (Spell_PlayHitPaletteFlash @0x66d33).</summary>
    PaletteFlash,
    /// <summary>Four lightning frames on the target, then a flash toward colour 3 (Spell_PlayStormSequence @0x6741b).</summary>
    StormFlash,
    /// <summary>25 sparks with gravity and one bounce at the target (playParticleBurstAtActor @0x3075c).</summary>
    /// <summary>The target's hit tint stepped through ramps 1..Spread, a redraw each — the Rusalka's
    /// shot (monster_rangedKnockbackElseCloseIn @0x6aa74).</summary>
    KnockbackSweep,
    SparkBurst,
    /// <summary>25 motes spiralling in on the target (vfx_playGroundedSparkTrail @0x30280).</summary>
    FluxVortex,
    /// <summary>Two expanding rings around a palette flash (Spell_RunAnimationEffect @0x6782f, the original's vfx_playActorPoseThenExpandingSparkSweep @0x3015a).</summary>
    ParticleBlast,
    /// <summary>The target sinks through the ground, 2 px a frame (Spell_RunVfxUntilDone @0x67489, the original's vfx_armRunLoop @0x30e01).</summary>
    Sink,
    /// <summary>The whirlwind spins on the target for 100 frames — Winds of Eortis on an immune
    /// target (Spell_RunAnimationEffect @0x6782f, the original's vfx_drawActorGroundSpriteRandomlyFlipped @0x306bd).</summary>
    Whirlwind,
    /// <summary>The whirlwind flies from caster to target, growing out of the ground over the first
    /// quarter — Winds of Eortis's ordinary path, shape 4 at speed 100 (Cast_Winds_of_Eortis @0x67526,
    /// the original's Combat_AnimateProjectileToTarget @0x2236d).</summary>
    WhirlwindFlight,
    /// <summary>One Evil Seek hop: shapes 5, 3, 3 fly source to target at random speeds, then the
    /// target flickers white/red for four frames (Spell_PlayProjectileBurst @0x66ffa). Raised per hop by the chain.</summary>
    HopBurst,
    /// <summary>Stepping onto crystal ground: the crystal run lights up as a crackling beam for ten
    /// frames while the walker flashes white, cue 0x45 each frame — the terrain-3 arm's short cine
    /// (combat_actor_walkToTargetCell @0x64e9f, the original's combat_actor_play_short_cine @0x5d8f6, beam the original's grid_drawTileFeatureEdge @0x30f4e).</summary>
    CrystalZap,
    /// <summary>A diamond shoved onto crystal ground (PushTrapElement @0x2ebd5): the same cine over the run
    /// it lit, then cue 0x1d and a spark burst on its cell (<c>combatGrid_playTileFx</c>,
    /// @0x2e9e3), and only then is it taken off. <see cref="SpellVisual.Cells"/>[0] is where it
    /// landed and the rest the lit run; <see cref="SpellVisual.Shape"/> is its model, drawn on its
    /// cell throughout, as the original keeps drawing it until the burst ends.</summary>
    DiamondFired,
    /// <summary>Strength Drain: shape 0x26 rolls to the target, which turns white, and rolls back
    /// (Spell_AnimateDrainRoundTrip @0x66f98).</summary>
    Rebound,
    /// <summary>Nightfingers took something: shape 5 flies from the target back to the caster at
    /// speed 0x78, after the pack screen closes (Cast_Nightfingers @0x680ac).</summary>
    StolenItemFlight,
    /// <summary>The caster turns toward a foe and plays its wind-up (anim slot 8) — each foe a
    /// Firestorm chains to (Spell_ChainDamageToNearby @0x67143; TASK-1118). Not a spell picture: the arena plays it on
    /// the caster's own sprite.</summary>
    CasterPose,
    /// <summary>A spell's lingering look on the target for <see cref="SpellVisual.TintFrames"/> frames,
    /// then gone: <c>ApplyOneShotSpellEffect</c> (@0x67fce) adds the status, draws ten
    /// frames and removes it. <see cref="SpellVisual.Look"/> is what it shows.</summary>
    StatusFlash,
    /// <summary>Mad God's Rage is over: the looping quake cue stops (Cast_Mad_Gods_Rage @0x67acc,
    /// <c>audio_stopSound</c> @0x67edc). Queued behind the strikes so the quake sounds under them.</summary>
    StormEnd,
}

/// <summary>What a combat actor shows every frame while a lingering spell sits on it — the per-frame
/// arms of the original's <c>combat_actor_rndr_stat_vfx_pre?</c> @0x5d5ad and <c>combat_actor_render_status_vfx?</c> @0x5d7cc, which switch on the status's spell record.</summary>
public enum LingeringVisualKind {
    None,
    /// <summary>1–3 jagged bolts from the actor up to the sky, re-drawn every frame
    /// (vfx_drawCrackleAboveActor @0x30aac, the original's combat_actor_rndr_stat_vfx_pre? @0x5d5ad and combat_actor_render_status_vfx? @0x5d7cc).</summary>
    Lightning,
    /// <summary>A 280x280x400 box around the actor whose edges cycle through the 0xD0 band
    ///.</summary>
    WireBox,
    /// <summary>Six fresh twinkles a frame around the body (vfx_drawTwinklingStarsAtActor @0x2ff05).</summary>
    Sparkle,
    /// <summary>A coloured glow behind the sprite plus 0xD0 sparkles (vfx_drawSpriteWithHaloAndHitTint @0x30ebc, the original's combat_actor_render_status_vfx? @0x5d7cc).</summary>
    Halo,
}

/// <summary>A one-shot visual: what to play, and in which palette colour.</summary>
/// <param name="Colour">A palette index; 0 on a spark burst means "random per spark" (vfx_drawRingPulseHalf_mainPass @0x3051e).</param>
/// <param name="Spread">The spark burst's velocity spread, in world units per frame.</param>
/// <param name="Tint">The remap the struck target is drawn through while the burst plays (1 red,
/// 3 white; 0 none) — <c>Spell_ApplyHitWithProjectile</c>'s knockback frame, held 10 frames (@0x66ec9).</param>
/// <param name="Cells">Combat-grid cells a board visual plays over, for a visual with no combatant
/// to anchor to (see <see cref="SpellVisualKind.DiamondFired"/>); null otherwise.</param>
/// <param name="Shape">A <c>COMBAT.TBL</c> row the visual draws; 0 for none.</param>
/// <remarks><paramref name="TintFrames"/>: how long a burst's tint holds — 0 is
/// <see cref="SpellVisuals.ImpactTintFrames"/>, <see cref="SpellVisuals.TintThroughBurst"/> the whole burst.</remarks>
public readonly record struct SpellVisual(SpellVisualKind Kind, int Colour = 0, int Spread = 0, int Tint = 0,
    System.Collections.Generic.IReadOnlyList<(int X, int Y)>? Cells = null, int Shape = 0, int TintFrames = 0,
    bool AtLanding = false, LingeringVisual Look = default) {
    public static readonly SpellVisual None = new(SpellVisualKind.None);
}

/// <summary>A lingering visual. <paramref name="Colour"/> is a palette index for the sparkle, or the
/// remap table (1 red, 2 green, 3 white, 4 blue) for a halo.</summary>
public readonly record struct LingeringVisual(LingeringVisualKind Kind, int Colour = 0);

/// <summary>
/// Which visual a cast plays, and what a lingering effect looks like — engine-free, so the choice is
/// testable and the Unity side only draws.
/// </summary>
/// <remarks>
/// <b>The per-frame look belongs to the STATUS's spell, not the spell being cast.</b> The original
/// adds a status, renders N frames and removes it; the renderer then looks up the status's record.
/// That is why Fetters of Rime shows Grief's white halo (it registers Grief on hit) and why a
/// Nightfingers steal sparkles. <see cref="Lingering"/> is keyed the same way.
/// </remarks>
public static class SpellVisuals {
    /// <summary>A combat VFX frame: <c>RenderWorldView</c> sets the frame countdown to 14
    /// and busy-waits it out, and the countdown drops once per IRQ0 (RenderWorldView @0x22069)
    /// . About 59 ms, so every combat effect runs at ~17 fps.</summary>
    public const int FrameIrqTicks = 0xe;

    /// <summary>The IRQ0 period the frame countdown runs on — 4x faster than the animation tick.</summary>
    public static double IrqSeconds => GameTick.SecondsPerTick / GameTick.Irq0sPerTick;

    /// <summary>Seconds per combat VFX frame.</summary>
    public static double FrameSeconds => FrameIrqTicks * IrqSeconds;

    /// <summary>Colour index the storm's closing flash tints toward (Spell_PlayStormSequence @0x6741b).</summary>
    public const int StormFlashColour = 3;

    /// <summary>Firestorm forces its sparks to 0xD0 whatever its record says (Spell_ChainDamageToNearby @0x67143).</summary>
    public const int FirestormColour = 0xd0;

    /// <summary>The colour every halo's sparkles use (combat_actor_render_status_vfx? @0x5d7cc).</summary>
    public const int HaloSparkleColour = 0xd0;

    /// <summary>The one-shot visual for a cast that landed.</summary>
    /// <param name="magnitude">The cast's delivered magnitude; widens a projectile's spark burst.</param>
    /// <remarks>
    /// Spell-id cases first, because <c>Cast_Spell</c> handles them before the tail and
    /// several set <c>pSpell = 0</c> so no kind arm runs. Kind 3's flight is drawn by
    /// <c>ProjectileFlight</c>; this adds the impact burst that follows it.
    /// </remarks>
    public static SpellVisual OneShot(int spellId, Spell spell, int magnitude) {
        // Evil Seek's hops are raised by the chain itself, one per victim, with their own source.
        if (spellId == SpellIds.StrengthDrain) {
            return new SpellVisual(SpellVisualKind.Rebound);
        }
        if (spell == null) {
            return SpellVisual.None;
        }
        int colour = spell.EffectSubject;
        switch (spell.AnimationEffectType) {
            case 2:
                return new SpellVisual(SpellVisualKind.PaletteFlash, colour);
            case 3:
                return new SpellVisual(SpellVisualKind.SparkBurst, colour, ProjectileSpread(spellId, magnitude),
                    ProjectileTint(spellId));
            case 4:
                return new SpellVisual(SpellVisualKind.StormFlash);
            case 9:
                return new SpellVisual(SpellVisualKind.FluxVortex, colour);
            case 12:
                return new SpellVisual(SpellVisualKind.Whirlwind);
            case 13:
                return new SpellVisual(SpellVisualKind.ParticleBlast, colour);
            case 16:
                return new SpellVisual(SpellVisualKind.Sink);
            case 19:
                return new SpellVisual(SpellVisualKind.SparkBurst, FirestormColour, (magnitude >> 2) + 10,
                    ProjectileTint(spellId));
            default:
                // 0 is a fade no shipped spell uses; 5-8, 14, 15 have no dispatcher arm and only
                // draw while a status sits on the actor (see Lingering); 11, 17, 18 are walks,
                // summons and a flee with no drawing of their own.
                return SpellVisual.None;
        }
    }

    /// <summary>Spark spread for a projectile's impact — <c>Spell_ApplyHitWithProjectile</c> (@0x66ec9).</summary>
    public static int ProjectileSpread(int spellId, int magnitude) => spellId switch {
        SpellIds.Flamecast => 0x23,
        SpellIds.BaneOfBlackSlayers => (magnitude >> 2) + 0x14,
        _ => (magnitude >> 2) + 10,
    };

    /// <summary>The struck target's tint on impact: red for Flamecast, white for everything else
    /// (Spell_ApplyHitWithProjectile @0x66ec9).</summary>
    public static int ProjectileTint(int spellId) => spellId == SpellIds.Flamecast ? 1 : 3;

    /// <summary>Frames the impact tint holds — <c>hitReactionTimer = 10</c> (Spell_ApplyHitWithProjectile @0x66ec9).</summary>
    public const int ImpactTintFrames = 10;

    /// <summary>A tint that holds for the whole burst and two redraws after: a monster's heavy shot sets
    /// <c>hitReactionTimer = 100</c> before its burst and the damage call then sets 2 (monster_heavyOrLightRangedShot @0x6a899, the original's applyDamageToActor @0x5f852).</summary>
    public const int TintThroughBurst = -1;

    /// <summary>A coated blade's fire or steelfire burst: colour 0x6f, spread 0xf (applyDamageToActor @0x5f852).</summary>
    public const int CoatedBlowBurstColour = 0x6f, CoatedBlowBurstSpread = 0xf;

    /// <summary>Frames a status flash holds (ApplyOneShotSpellEffect @0x67fce).</summary>
    public const int StatusFlashFrames = 10;

    /// <summary>
    /// What a landed blow shows on its target for the damage type it carries: the tail of
    /// <c>applyDamageToActor</c> (@0x5f852), in that order. Only a melee swing or thrust
    /// passes a coated sword's bits (resolveSwingAttack @0x5fc69; <see cref="CombatDamageMask.ForSwing"/>).
    /// </summary>
    /// <param name="spellOf">The spell record by number; each flash shows that spell's lingering look.</param>
    public static System.Collections.Generic.IEnumerable<SpellVisual> OnLandedBlow(int damageMask,
        System.Func<int, Spell?> spellOf) {
        if ((damageMask & 0x04) != 0) {
            yield return new SpellVisual(SpellVisualKind.SparkBurst, CoatedBlowBurstColour, CoatedBlowBurstSpread,
                AtLanding: true);
        }
        // Bit 2 is not combatStatus_incapacitated here: it is the damage mask, a frosted blade's (slot 0x400).
        foreach ((int bit, int spell) in new[] { (0x02, 0x17), (0x10, 2), (0x20, 0xd) }) {
            if ((damageMask & bit) == 0) {
                continue;
            }
            LingeringVisual look = Lingering(spellOf(spell));
            if (look.Kind != LingeringVisualKind.None) {
                yield return new SpellVisual(SpellVisualKind.StatusFlash, TintFrames: StatusFlashFrames, Look: look);
            }
        }
    }

    /// <summary>What an actor carrying a lingering effect of this spell shows each frame.</summary>
    /// <remarks>Kinds 3/19 (burst particles), 9/13 (orbit), 12 and 16 also have per-frame arms, but
    /// only ever while their one-shot runs — they are drawn by <see cref="OneShot"/>'s sequence. Kind
    /// 8's shake and 14's pose are unreachable: neither spell adds its own status.</remarks>
    public static LingeringVisual Lingering(Spell? spell) {
        if (spell == null) {
            return default;
        }
        return spell.AnimationEffectType switch {
            4 => new LingeringVisual(LingeringVisualKind.Lightning),
            5 => new LingeringVisual(LingeringVisualKind.WireBox),
            6 => new LingeringVisual(LingeringVisualKind.Sparkle, spell.EffectSubject),
            15 => new LingeringVisual(LingeringVisualKind.Halo, spell.EffectSubject),
            _ => default,
        };
    }
}
