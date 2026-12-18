namespace BakAgain.Tests.PlayMode.Audio {
    using BakAgain.Audio;
    using Cysharp.Threading.Tasks;
    using GameData.Resources.Audio;
    using NUnit.Framework;
    using System.Collections;
    using UnityEngine;
    using UnityEngine.TestTools;

    /// <summary>A looping effect outlives its scene unless something stops it (forum p=196).</summary>
    public class LoopingSfxTests {
        // One held note, format 0, 96 ticks a quarter.
        private static readonly byte[] Note = {
            0x4D, 0x54, 0x68, 0x64, 0, 0, 0, 6, 0, 0, 0, 1, 0, 0x60,
            0x4D, 0x54, 0x72, 0x6B, 0, 0, 0, 13,
            0, 0x90, 0x3C, 0x40, 0x83, 0x60, 0x80, 0x3C, 0x40, 0, 0xFF, 0x2F, 0,
        };

        private static AudioResource Sfx(string id, bool loops) {
            var resource = new AudioResource(id) { IsLooping = loops };
            resource.Variants[(byte)SoundDriver.GeneralMidi] = new AudioDataResource { MidiData = Note };
            return resource;
        }

        [UnityTest]
        public IEnumerator StoppingTheLoopsLeavesTheOtherEffects() => UniTask.ToCoroutine(async () => {
            var go = new GameObject("Sfx");
            try {
                MidiPlaybackManager midi = MidiPlaybackManager.Instance;
                if (midi == null) midi = go.AddComponent<MidiPlaybackManager>();
                await UniTask.Yield();
                await UniTask.Yield();

                midi.PlaySfx(Sfx("85", true));
                midi.PlaySfx(Sfx("5", false));
                Assert.IsTrue(midi.IsSfxPlaying("85"), "control: the loop sounds");

                midi.StopLoopingSfx();

                Assert.IsFalse(midi.IsSfxPlaying("85"));
                Assert.IsTrue(midi.IsSfxPlaying("5"));
                midi.StopSound("5");
            } finally {
                Object.DestroyImmediate(go);
            }
        });
    }
}
