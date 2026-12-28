#if UNITY_EDITOR
namespace BakAgain.Tests.Editor.Core {
    using BakAgain.Core;
    using NUnit.Framework;
    using System.Linq;

    /// <summary>The Editor's stop guard reaches into UniTask by name; a package update may rename what it uses.</summary>
    public class PlayStopGuardTests {
        [Test]
        public void UniTasksWaitingAndRunningQueues_AreFound_AndCanBeCleared() {
            object[] queues = PlayStopGuard.Queues().ToArray();
            CollectionAssert.IsSubsetOf(new[] { "ContinuationQueue", "PlayerLoopRunner" },
                queues.Select(q => q.GetType().Name).ToArray());
            Assert.IsTrue(queues.All(q => q.GetType().GetMethod("Clear") != null));
        }
    }
}
#endif
