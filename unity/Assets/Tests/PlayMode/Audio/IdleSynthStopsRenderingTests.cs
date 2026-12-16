namespace BakAgain.Tests.PlayMode.Audio {
    using System.Reflection;
    using BakAgain.Audio;
    using NUnit.Framework;
    using UnityEngine;

    /// <summary>
    /// A sound-effect player whose sound has ended stops running the synthesizer once the reverb has rung
    /// out, and starts again on the next Play (TASK-1306: three players rendered silence all session).
    /// </summary>
    public class IdleSynthStopsRenderingTests {
        private static readonly MethodInfo Filter =
            typeof(MidiSynthPlayer).GetMethod("OnAudioFilterRead", BindingFlags.Instance | BindingFlags.NonPublic);

        [Test]
        public void AFinishedSoundGoesQuietAfterItsTailAndWakesOnPlay() {
            var go = new GameObject("Sfx");
            try {
                MidiSynthPlayer player = go.AddComponent<MidiSynthPlayer>();
                player.Load(OneShortNote());
                player.Play(loop: false);
                var buffer = new float[1024 * 2];

                Render(player, buffer, 1);
                Assert.IsFalse(player.Quiet, "the note is sounding");
                float loudest = 0;
                foreach (float v in buffer) loudest = Mathf.Max(loudest, Mathf.Abs(v));
                Assert.Greater(loudest, 0f, "and is heard");

                Render(player, buffer, AudioSettings.outputSampleRate * 5 / 1024);   // 5 s: note, then 3 s of tail
                Assert.IsTrue(player.Quiet, "over and rung out: rendering stops");

                player.Play(loop: false);
                Render(player, buffer, 1);
                Assert.IsFalse(player.Quiet, "the next Play renders again");
            } finally {
                Object.DestroyImmediate(go);
            }
        }

        private static void Render(MidiSynthPlayer player, float[] buffer, int times) {
            for (int i = 0; i < times; i++) {
                Filter.Invoke(player, new object[] { buffer, 2 });
            }
        }

        // Format 0, 96 ticks a quarter: middle C for 48 ticks, then end of track.
        private static byte[] OneShortNote() => new byte[] {
            0x4D, 0x54, 0x68, 0x64, 0, 0, 0, 6, 0, 0, 0, 1, 0, 96,
            0x4D, 0x54, 0x72, 0x6B, 0, 0, 0, 12,
            0x00, 0x90, 0x3C, 0x64,
            0x30, 0x80, 0x3C, 0x00,
            0x00, 0xFF, 0x2F, 0x00,
        };
    }
}
