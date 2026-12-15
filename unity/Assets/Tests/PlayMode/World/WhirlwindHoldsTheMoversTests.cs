namespace BakAgain.Tests.PlayMode.World {
    using System.Collections;
    using BakAgain.World.Encounters;
    using Cysharp.Threading.Tasks;
    using GameData.Resources.Combat;
    using NUnit.Framework;
    using UnityEngine;
    using UnityEngine.TestTools;

    /// <summary>
    /// Winds of Eortis flies its whirlwind to the victim's OLD cell and only then walks it back —
    /// <c>Combat_AnimateProjectileToTarget</c> before <c>Spell_KnockbackAlongDirection</c> (Cast_Winds_of_Eortis @0x67526).
    /// The rules move the victim at once, so the arena's slide has to wait for the flight (TASK-117).
    /// </summary>
    public class WhirlwindHoldsTheMoversTests {
        // Every test lets its queue drain and clears the world flash: a visual left playing (the
        // storm sets the flash global) washed out the rendering tests that ran after this class.
        [TearDown]
        public void ClearTheFlash() => SpellVfx.SetWorldFlash(Color.clear, 0f);

        private static IEnumerator Drain(SpellVfx vfx, int played) {
            for (var i = 0; i < 600 && vfx.Played < played; i++) {
                yield return null;
            }
        }

        private static SpellVfx Vfx() => new SpellVfx(_ => null, () => null, () => null, () => null,
            (_, _) => UniTask.FromResult<GameObject>(null), () => Quaternion.identity, (_, _) => null);

        [UnityTest]
        public IEnumerator AWhirlwindHoldsTheMoversUntilItHasFlown() {
            SpellVfx vfx = Vfx();
            vfx.Enqueue(new SpellVisual(SpellVisualKind.WhirlwindFlight), new Combatant(), new Combatant());
            Assert.IsTrue(vfx.HoldsMovers, "the slide must wait while the whirlwind is queued");
            for (var i = 0; i < 10 && vfx.HoldsMovers; i++) {
                yield return null;
            }
            Assert.IsFalse(vfx.HoldsMovers, "and let go once it has played");
        }

        [UnityTest]
        public IEnumerator EvilSeeksHopsHoldTheBoardToo() {
            // Spell_RunAnimationEffect plays Evil Seek's whole chain before the board shows its damage;
            // the redraw floated "50"/"40" from the first frame (TASK-117).
            SpellVfx vfx = Vfx();
            vfx.Enqueue(new SpellVisual(SpellVisualKind.HopBurst), new Combatant(), new Combatant());
            Assert.IsTrue(vfx.HoldsMovers);
            yield return Drain(vfx, 1);
        }

        [UnityTest]
        public IEnumerator FinalRestsSinkHoldsTheBoard() {
            // Spell_RunAnimationEffect sinks the body BEFORE the post-animation arm takes it off the grid
            // (Cast_Spell @0x6850c). Our rules remove it at once, so a redraw that did not wait dropped
            // the sprite before the sink could move it: the body just vanished (TASK-117).
            SpellVfx vfx = Vfx();
            vfx.Enqueue(new SpellVisual(SpellVisualKind.Sink), new Combatant(), new Combatant());
            Assert.IsTrue(vfx.HoldsMovers);
            yield return Drain(vfx, 1);
        }

        [UnityTest]
        public IEnumerator OtherVisualsDoNotHoldTheMovers() {
            SpellVfx vfx = Vfx();
            vfx.Enqueue(new SpellVisual(SpellVisualKind.Rebound), new Combatant(), new Combatant());
            Assert.IsFalse(vfx.HoldsMovers);
            yield return Drain(vfx, 1);
        }

        [UnityTest]
        public IEnumerator AnyVisualKeepsTheArenaPlayingUntilItHasPlayed() {
            // Spell_RunAnimationEffect plays every effect inside the cast (@0x6782f and Cast_Black_Nimbus @0x67a82), so the turn
            // cannot pass while one is on screen; the fight waits on Playing (TASK-1011).
            SpellVfx vfx = Vfx();
            Assert.IsFalse(vfx.Playing, "the control: nothing queued");
            vfx.Enqueue(new SpellVisual(SpellVisualKind.Rebound), new Combatant(), new Combatant());
            Assert.IsTrue(vfx.Playing, "a visual that holds no movers still plays");
            yield return Drain(vfx, 1);
            Assert.IsFalse(vfx.Playing, "and stops once it has played");
        }
    }
}
