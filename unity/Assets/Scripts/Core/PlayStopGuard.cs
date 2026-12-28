#if UNITY_EDITOR
namespace BakAgain.Core {
    using Cysharp.Threading.Tasks;
    using System.Collections.Generic;
    using System.Reflection;
    using UnityEngine;

    /// <summary>
    /// Editor only: drops every UniTask still waiting when Play stops, so the game does not run on in
    /// the open scene (TASK-1363).
    /// </summary>
    /// <remarks>
    /// Leaving Play Mode, the Editor destroys the game, restores the scene and then runs one more
    /// frame; UniTask itself runs what is left once more on EnteredEditMode. A flow waiting for a frame
    /// woke there: a cutscene's dialog counted as dismissed, the chapter went on, and its screens and
    /// music player were created in the open scene, where the next Play found them.
    /// The queues are internal to UniTask, hence the reflection.
    /// </remarks>
    internal static class PlayStopGuard {
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void Watch() {
            Application.quitting -= DropPending;
            Application.quitting += DropPending;
        }

        private static void DropPending() {
            int found = 0;
            foreach (object queue in Queues()) {
                queue.GetType().GetMethod("Clear").Invoke(queue, null);
                found++;
            }
            if (found == 0) {
                Debug.LogError("PlayStopGuard: UniTask's queues were not found; the game may run on after Play stops.");
            }
        }

        /// <summary>UniTask's frame queues: the waiting continuations and the running promises.</summary>
        internal static IEnumerable<object> Queues() {
            foreach (string name in new[] { "yielders", "runners" }) {
                if (typeof(PlayerLoopHelper).GetField(name, BindingFlags.NonPublic | BindingFlags.Static)
                        ?.GetValue(null) is not System.Array queues) {
                    continue;
                }
                foreach (object queue in queues) {
                    if (queue != null) yield return queue;
                }
            }
        }
    }
}
#endif
