namespace BakAgain.World.Encounters {
    using GameData.Resources.Animation;
    using GameData.Resources.Combat;
    using System;
    using System.Runtime.CompilerServices;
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
            bool idle = !(_busy?.Invoke() ?? false);
            foreach (ArenaCombatant marker in GetComponentsInChildren<ArenaCombatant>()) {
                Combatant c = _lookup(marker.RosterSlot, marker.PartyMember);
                if (idle && c != null) {
                    EndRecoil(marker.GetComponent<DirectionalSprite>(), c, ticks);
                }
                if (c == null || c.IsDead || Broken.TryGetValue(c, out _)) {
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
        /// The recoil a waiting fight still shows runs out on the arena frame (TASK-1173).
        /// </summary>
        /// <remarks>
        /// The original redraws on every pass of the player's input loop (COMBAT.C:2504-2534, :2533), and each redraw
        /// ticks the recoil (combat_arena_tick_status_timers via world_render_with_overlay, WORLDHIT.C:492), so a tint
        /// never stays while the game waits. The port redraws only on arena events; while nothing plays, this frame
        /// stands in for that redraw: draw what the timer says, then tick. Only a tint already SHOWN is ticked, so a
        /// blow the redraw has not drawn yet (or a deferred one, still in the swing) keeps both its ticks.
        /// </remarks>
        private static void EndRecoil(DirectionalSprite sprite, Combatant c, int ticks) {
            if (sprite == null || sprite.HitRung == 0) {
                return;
            }
            for (var i = 0; i < ticks; i++) {
                if (c.HitReactionTimer <= 0) {
                    sprite.SetTintRung(0);
                    return;
                }
                (c.Flags, c.HitReactionTimer) = HitReaction.Tick(c.Flags, c.HitReactionTimer);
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
                // The first step's delay: the idle rule's First (7 shipped), once (TASK-1166).
                c.AnimDelay = package
                    ? sprite.PackageIdleTicks(_rnd(int.MaxValue), first: true)
                    : CreatureAnimationStep.FirstGaitDelay(rules, () => _rnd(int.MaxValue));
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
                c.AnimDelay = package
                    ? sprite.PackageIdleTicks(_rnd(int.MaxValue), first: false)
                    : CreatureAnimationStep.NextGaitDelay(rules, _rnd(int.MaxValue));
            }
        }
    }
}
