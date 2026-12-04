namespace BakAgain.Tests.PlayMode.UI {
    using System.Collections;
    using System.Reflection;
    using BakAgain.UI.FullMap;
    using Cysharp.Threading.Tasks;
    using NUnit.Framework;
    using UnityEngine;
    using UnityEngine.TestTools;

    /// <summary>
    /// The chapter goal is a one-shot caption on the next map show. A show that fails before it gets
    /// there (here: no resources injected) must not leave it queued, or the next time the player
    /// opens the map the old chapter goal pops up over it (0.8.7 range review).
    /// </summary>
    public class FullMapCaptionTests {
        [UnityTest]
        public IEnumerator AShowThatFailsDoesNotKeepTheCaptionForTheNextOne() {
            var go = new GameObject("FullMap", typeof(CanvasGroup));
            FullMapView view = go.AddComponent<FullMapView>();
            var shown = false;
            view.SetCaption(() => shown = true);

            LogAssert.ignoreFailingMessages = true;
            var failed = false;
            yield return view.ShowAsync().ToCoroutine(_ => failed = true);
            LogAssert.ignoreFailingMessages = false;

            Assert.IsTrue(failed, "the show has nothing to load from, so it fails");
            Assert.IsFalse(shown);
            object queued = typeof(FullMapView).GetField("_caption", BindingFlags.NonPublic | BindingFlags.Instance)
                .GetValue(view);
            Assert.IsNull(queued, "the failed show took the caption with it");
            Object.Destroy(go);
        }
    }
}
