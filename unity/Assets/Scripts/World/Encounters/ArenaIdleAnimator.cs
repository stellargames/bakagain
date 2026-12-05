namespace BakAgain.World.Encounters {
    using GameData.Resources.Animation;
    using GameData.Resources.Combat;
    using System;
    using System.Runtime.CompilerServices;
    using System.Collections.Generic;
    using System.Linq;
    using UnityEngine;

    /// <summary>
    /// Breathes the live combatants in an arena — <c>combat_actor_anim0_if_not_dead</c> @0x5ee02.
    /// </summary>
    /// <remarks>
    /// <b>The idle IS the walk cycle, played in place.</b> Slot 0 asks for <c>framesPerDir 3</c>,
    /// which is the same three frames the walk uses, and there is no separate idle art — bitmap 0
    /// holds five facings of three walk frames and nothing else for a living creature. A standing
    /// creature marching on the spot looks odd written down and is what the original does.
    ///
    /// <para><b>The delay is re-rolled after every advance</b>, to 8..15 ticks
    /// (<see cref="CreatureAnimationStep.NextGaitDelay"/>). A fixed delay produces a metronome the
    /// original never has, and the irregularity is the whole character of the animation.</para>
    ///
    /// <para><b>State lives on the combatant, not here.</b> The arena is destroyed and rebuilt on
    /// every combat redraw, so a counter on this component would restart the gait each turn — the
    /// same reason <c>Combatant.GaitFrame</c> exists.</para>
    ///
    /// <para><b>Downed actors are skipped</b>, which is the original's
    /// <c>combatStatus_incapacitated</c> guard and what keeps a corpse still after its collapse.</para>
    /// </remarks>
    public sealed class ArenaIdleAnimator : MonoBehaviour {
        private Func<int, bool, Combatant> _lookup;
        private Func<int, int> _rnd;
        private Func<bool> _busy;
        private double _carried;

        // Combatants whose step threw: logged once and left standing, so one bad package cannot stop the loop for all.
        // Kept by combatant, not marker: the arena (this component and every marker) is rebuilt on each redraw, and
        // a marker-keyed note was said again every turn. Weak, so a finished fight's combatants are not held.
        private static readonly ConditionalWeakTable<Combatant, object> Broken = new ConditionalWeakTable<Combatant, object>();

        /// <summary>Bind the seam that turns a marker back into its combatant.</summary>
        /// <param name="busy">Whether an action is playing; the recoil then ticks on its redraws, not here. Null: never.</param>
        public void Bind(Func<int, bool, Combatant> lookup, Func<int, int> rnd, Func<bool> busy = null) {
            _lookup = lookup;
            _busy = busy;
            _rnd = rnd ?? (n => UnityEngine.Random.Range(0, n));
        }

        private void Update() {
            if (_lookup == null) {
                return;
            }

            // Every frame, not on the arena frame: a tint ends when its time is up (TASK-1173).
            if (!(_busy?.Invoke() ?? false)) {
                foreach (ArenaCombatant marker in GetComponentsInChildren<ArenaCombatant>()) {
                    EndRecoil(marker.GetComponent<DirectionalSprite>(), _lookup(marker.RosterSlot, marker.PartyMember));
                }
            }

            // Whole ARENA FRAMES only: the original steps the gait once per drawn arena frame
            // (ArenaFrame, 50/3 a second), not per timer tick — stepping on the 59.17 Hz tick ran the idle
            // ~4x fast (TASK-768). A frame rate that outruns it must not step more than once.
            _carried += Time.deltaTime * (float)Core.GameOptions.ArenaFramesPerSecond;
            var ticks = (int)_carried;
            if (ticks <= 0) {
                return;
            }
            _carried -= ticks;

            CreatureAnimationRules rules = BakAgain.Combat.CreatureAnimations.Rules;
            var standIns = new List<ArenaCombatant>(DeathCollapse.StandIns());
            foreach (ArenaCombatant marker in GetComponentsInChildren<ArenaCombatant>().Concat(standIns)) {
                Combatant c = _lookup(marker.RosterSlot, marker.PartyMember);
                // A stand-in's combatant is already dead in the model; it breathes until its blow lands.
                if (c == null || (c.IsDead && !standIns.Contains(marker)) || Broken.TryGetValue(c, out _)) {
                    continue;
                }
                try {
                    Step(marker, c, rules, ticks);
                } catch (Exception e) {
                    Broken.Add(c, null);
                    var pkg = marker.GetComponent<DirectionalSprite>()?.Package;
                    Debug.LogError($"[ArenaIdleAnimator] idle of '{marker.name}'{(pkg != null ? $" (package {pkg.Id})" : "")} stopped: {e}");
                }
            }
        }

        /// <summary>
        /// The recoil a waiting fight still shows runs out after two arena frames (TASK-1173).
        /// </summary>
        /// <remarks>
        /// The original redraws on every pass of the player's input loop (COMBAT.C:2504-2534, :2533), and each redraw
        /// ticks the recoil (combat_arena_tick_status_timers via world_render_with_overlay, WORLDHIT.C:492), so a tint
        /// shows for the two redraws after its blow and never stays while the game waits. The port redraws only on
        /// arena events; while nothing plays, the arena frame stands in for that redraw. It is counted from when the
        /// tint was PUT ON the sprite, not from the combatant's timer: a tint held back until the blow lands
        /// (WorldRuntime's deferred rungs) can be shown after that timer has run out, and counting from it flashed
        /// it for one Unity frame. Ending it spends whatever is left of the timer and clears the flag with it.
        /// </remarks>
        private static void EndRecoil(DirectionalSprite sprite, Combatant c) {
            if (sprite == null || sprite.HitRung == 0
                || Time.time - sprite.HitShownAt < HitReaction.Ticks / Core.GameOptions.ArenaFramesPerSecond
                // Ending it clears the shader flash, a spell tint with it (Enhanced); it ends once that has.
                || SpellVfx.TintPending(sprite.GetComponent<Renderer>())) {
                return;
            }
            sprite.SetTintRung(0);
            // Set, not ticked out: HitReaction.Tick leaves a timer alone without Knockback (a wholesale flag write can
            // leave one), and ticking that to zero never ended.
            if (c != null && c.HitReactionTimer > 0) {
                c.Flags &= ~CombatantFlags.Knockback;
                c.HitReactionTimer = 0;
            }
        }

        private void Step(ArenaCombatant marker, Combatant c, CreatureAnimationRules rules, int ticks) {
            var sprite = marker.GetComponent<DirectionalSprite>();
            if (sprite == null) {
                return;
            }
            // A swing owns the picture until it ends; stepping the gait under it flashed a
            // standing frame through the swing (TASK-1100).
            if (marker.GetComponent<AttackSwing>() is { Running: true } or { Holding: true }) {
                return;
            }
            // A package actor's delays are its idle tag's (PackageFrameTicks; TASK-1166).
            bool package = sprite.Package != null;
            if (c.AnimDelay == 0) {
                // The fight's first step starts at a random phase, so the creatures do not idle in lockstep:
                // frame + RND(3) and a random tick counter (combat_actor_anim_rand_phase, CACTOR.C:1921-1940; TASK-1168).
                sprite.SeedGait(System.Math.Max(0, System.Math.Min(_rnd(3), sprite.IdleLoopLength - 1)), advancing: true);
                c.GaitFrame = sprite.GaitFrame;
                c.GaitAdvancing = true;
                c.AnimDelay = FirstDelay(sprite, package, rules);
                c.AnimTick = _rnd(c.AnimDelay);
            }
            for (var i = 0; i < ticks; i++) {
                c.AnimTick++;
                if (!CreatureAnimationStep.Advances(c.AnimTick, c.AnimDelay)) {
                    continue;
                }
                sprite.AdvanceGait();
                c.GaitFrame = sprite.GaitFrame;
                c.GaitAdvancing = sprite.GaitAdvancing;
                c.AnimTick = CreatureAnimationStep.TickCounterAfterAdvance;
                // Back at the bottom the original restarts the idle, which puts the first delay on that frame
                // again (CACTOR.C:868-871 -> combat_actor_anim0_if_not_dead, loop_count 7; TASK-1168).
                c.AnimDelay = sprite.GaitFrame == 0 ? FirstDelay(sprite, package, rules)
                    : package ? sprite.PackageIdleTicks(_rnd(int.MaxValue), first: false)
                    : CreatureAnimationStep.NextGaitDelay(rules, _rnd(int.MaxValue));
            }
        }

        private int FirstDelay(DirectionalSprite sprite, bool package, CreatureAnimationRules rules) => package
            ? sprite.PackageIdleTicks(_rnd(int.MaxValue), first: true)
            : CreatureAnimationStep.FirstGaitDelay(rules, () => _rnd(int.MaxValue));
    }
}
