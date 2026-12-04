namespace BakAgain.Tests.PlayMode.World {
    using System.Collections;
    using BakAgain.World.Encounters;
    using Cysharp.Threading.Tasks;
    using GameData.Resources.Combat;
    using NUnit.Framework;
    using UnityEngine;
    using UnityEngine.TestTools;

    /// <summary>
    /// A dying or routed combatant's sprite is lifted out of the arena before the redraw clears it
    /// (WorldRuntime.DrawCombatantsAsync). Its lingering look must go with it: its glow used to stay a
    /// sibling under the old arena, die with it, and throw from Update every frame after (TASK-1182).
    /// </summary>
    public class LingeringVfxOutlivesTheArenaTests {
        [UnityTest]
        public IEnumerator ASpriteLiftedOutOfTheArenaKeepsItsLingeringLook() {
            var arena = new GameObject("CombatArena");
            var sprite = new GameObject("Combatant");
            sprite.transform.SetParent(arena.transform, false);
            var vfx = new SpellVfx(_ => null, () => null, () => null, () => null,
                (_, _) => UniTask.FromResult<GameObject>(null), () => Quaternion.identity, (_, _) => null);
            LingeringSpellVfx look = vfx.Attach(sprite.transform, new LingeringVisual(LingeringVisualKind.Sparkle, 15));

            sprite.transform.SetParent(null, worldPositionStays: true);   // the stand-in / run-off
            Object.Destroy(arena);                                       // ClearArena
            int age = look.Age;
            for (var i = 0; i < 30; i++) {
                yield return null;
            }

            Assert.Greater(look.Age, age, "the look keeps drawing on the lifted sprite");
            Object.Destroy(sprite);
            yield return null;
        }
    }
}
