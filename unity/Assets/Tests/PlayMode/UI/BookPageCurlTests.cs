namespace BakAgain.Tests.PlayMode.UI {
    using BakAgain.Book;
    using BakAgain.Core;
    using BakAgain.CutScenes;
    using BakAgain.Tests.TestSupport;
    using BakAgain.UI;
    using BakAgain.UI.InputCore;
    using Cysharp.Threading.Tasks;
    using GameData.Resources.Animation;
    using NUnit.Framework;
    using System.Collections;
    using System.IO;
    using System.Threading;
    using UnityEngine;
    using UnityEngine.TestTools;
    using UnityEngine.UI;

    /// <summary>
    /// The Enhanced page turn (TASK-872): the page on screen is grabbed, turned over the spine, and the
    /// sheet goes when the turn ends, leaving the next page. No book around the page: no turn.
    /// </summary>
    [RequiresShippedGameData] // the backdrop loads the player's DIALOG.SCX on start
    public class BookPageCurlTests {
        private GameObject _host;

        // The boot preloads the table and the crease the turn shows; so does each test.
        [UnitySetUp]
        public IEnumerator SetUp() => UniTask.ToCoroutine(async () => {
            using (new IsolatedResourceLocators()) {
                ResourceManagementInitializer.InitializeResourceManagement();
            }
            await BookSpreadBackdrop.PreloadAsync();
        });

        [TearDown]
        public void TearDown() {
            Object.DestroyImmediate(_host);
            _host = null;
            if (BookSpreadBackdrop.Exists) {
                Object.DestroyImmediate(BookSpreadBackdrop.Instance.gameObject);
            }
            if (BookPageCurl.Exists) {
                Object.DestroyImmediate(BookPageCurl.Instance.gameObject);
            }
        }

        // The page in its book, two frames on: the first page a run shows reads black at the end of
        // its first frame (why is not known; frames before the Show do not help), and the turn grabs
        // the screen.
        private static async UniTask ShowInBook(RawImage page) {
            BookSpreadBackdrop.Show(page, (Texture2D)page.texture, facingPage: (Texture2D)page.texture);
            await UniTask.Yield();
            await UniTask.Yield();
        }

        // A left-bound parchment, half a 4:3 stage, on an overlay canvas as BookView draws it.
        private RawImage BookPage() {
            _host = new GameObject("CurlHost");
            var canvas = _host.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            // BookView's order (10): at 0 the page tied with the root scope's boot screens (VContainer
            // instantiates it in every scene), and the "Loading" panel won the tie and covered it (TASK-1274).
            canvas.sortingOrder = 10;
            var image = new GameObject("Page").AddComponent<RawImage>();
            image.transform.SetParent(_host.transform, false);
            image.rectTransform.sizeDelta = new Vector2(Screen.height * 4f / 3f, Screen.height) * 0.5f;
            var page = new Texture2D(40, 30, TextureFormat.RGBA32, false);
            var pixels = new Color32[40 * 30];
            for (int i = 0; i < pixels.Length; i++) {
                bool torn = i % 40 == 39 && i / 40 % 5 != 0;   // the outer edge frayed, the spine straight
                pixels[i] = torn ? new Color32(0, 0, 0, 255) : new Color32(200, 180, 120, 255);
            }
            page.SetPixels32(pixels);
            page.Apply();
            image.texture = page;
            return image;
        }

        [Test]
        public void AStandingSheet_IsNotShadedInTheGutter_TheCreaseDoesThat() {
            const float edgeOn = Mathf.PI / 2;
            Assert.AreEqual(1f, BookPageCurl.SheetShade(edgeOn, 0, 100), 1e-4f);
            Assert.Less(BookPageCurl.SheetShade(edgeOn, 100, 100), 0.7f);
            Assert.AreEqual(1f, BookPageCurl.SheetShade(Mathf.PI, 100, 100), 1e-4f, "a sheet lying flat has no shade");
        }

        [UnityTest]
        public IEnumerator APageInABook_TurnsOverAndTheSheetGoes() => UniTask.ToCoroutine(async () => {
            RawImage page = BookPage();
            await ShowInBook(page);
            BookPageCurl curl = BookPageCurl.Instance;

            Assert.IsTrue(await curl.CaptureAsync(), "a page with the book drawn around it can be turned");
            Assert.IsTrue(InputGate.IsBlocked, "the control: a held grab takes no input");
            int frames = 0;
            bool shownMidTurn = false, blockedMidTurn = false;
            await curl.PlayAsync(() => {
                shownMidTurn |= curl.GetComponent<Canvas>().enabled;
                blockedMidTurn |= InputGate.IsBlocked;
                return ++frames > 5;
            });

            Assert.IsTrue(shownMidTurn, "the sheet is drawn while the page turns");
            Assert.IsFalse(blockedMidTurn, "a key ends a book's own page turn, so it must reach the book");
            Assert.IsFalse(curl.GetComponent<Canvas>().enabled, "and gone once it has");
        });

        [UnityTest]
        public IEnumerator APageWithNoBookAroundIt_IsNotTurned() => UniTask.ToCoroutine(async () => {
            BookPage();

            Assert.IsFalse(await BookPageCurl.Instance.CaptureAsync(), "nothing is drawn around it to turn it over: cut");
        });

        // New Game clears the menu before it pushes the next screen; the grab is held for that push,
        // and let go by it when it does not turn.
        [UnityTest]
        public IEnumerator AHeldGrab_IsLetGoByATransitionThatDoesNotTurn() => UniTask.ToCoroutine(async () => {
            bool enhanced = GameOptions.Enhanced, turning = GameOptions.GetFeature(EnhancedFeature.PageTurn);
            GameOptions.Enhanced = true;
            GameOptions.SetFeature(EnhancedFeature.PageTurn, true);
            try {
                RawImage page = BookPage();
                await ShowInBook(page);

                await BookPageCurl.HoldAsync();
                Assert.IsTrue(BookPageCurl.Instance.GetComponent<Canvas>().enabled, "the grab holds the screen");
                bool changed = false;
                bool turned = await BookPageCurl.TryTurnAsync(_host, () => { changed = true; return UniTask.CompletedTask; });

                Assert.IsFalse(turned);
                Assert.IsFalse(changed);
                Assert.IsFalse(BookPageCurl.Instance.GetComponent<Canvas>().enabled, "and lets go");
            } finally {
                GameOptions.Enhanced = enhanced;
                GameOptions.SetFeature(EnhancedFeature.PageTurn, turning);
            }
        });

        // The navigator asks before every transition; anything but a screen that draws an SCX page is
        // left to it, untouched.
        [UnityTest]
        public IEnumerator AScreenThatDrawsNoPage_IsLeftToTheCaller() => UniTask.ToCoroutine(async () => {
            RawImage page = BookPage();
            await ShowInBook(page);
            bool changed = false;

            bool turned = await BookPageCurl.TryTurnAsync(_host, () => { changed = true; return UniTask.CompletedTask; });

            Assert.IsFalse(turned);
            Assert.IsFalse(changed, "the caller makes the change itself");
        });

        // A page grabbed while the last turn is still playing (a book skipped mid-turn) is a grab of
        // the screen, and outlives the turn it interrupted.
        [UnityTest]
        public IEnumerator AGrabTakenMidTurn_SurvivesTheTurnItInterrupts() => UniTask.ToCoroutine(async () => {
            RawImage page = BookPage();
            await ShowInBook(page);
            BookPageCurl curl = BookPageCurl.Instance;
            Assert.IsTrue(await curl.CaptureAsync());
            UniTask turning = curl.PlayAsync();
            await UniTask.Yield();

            Assert.IsTrue(await curl.CaptureAsync(), "grabbed mid-turn");
            await turning;
            for (int i = 0; i < 3; i++) {
                await UniTask.Yield();
            }

            Assert.IsTrue(curl.GetComponent<Canvas>().enabled, "the interrupted turn leaves the new grab up");
            Assert.IsNotNull(curl.GetComponentInChildren<RawImage>().texture, "with its picture");
        });

        // A clip that ran under the turning sheet would lose its first half second (a book closed onto a cutscene).
        [UnityTest]
        [Category("Graphics")]
        public IEnumerator AClipWaitsUntilThePageHasLanded() => UniTask.ToCoroutine(async () => {
            RawImage page = BookPage();
            await ShowInBook(page);
            using var mods = new TempOverrideDirectory();
            string list = mods.Write("Clips/C11", "clips.json",
                "{\"Clips\":[{\"File\":\"steps.webm\",\"First\":1,\"Last\":4,\"X\":0,\"Y\":0,\"Width\":1600,\"Height\":600}]}");
            File.Copy(Path.Combine(Application.dataPath, "Tests", "Fixtures~", "Clips", "steps.webm"),
                Path.Combine(Path.GetDirectoryName(list), "steps.webm"));
            using CutsceneClips clips = CutsceneClips.Open("C11.TTM", new[] { new Frame(), new Frame(), new Frame(), new Frame(), new Frame() }, page);
            await clips.ReadyAsync();
            BookPageCurl curl = BookPageCurl.Instance;
            Assert.IsTrue(await curl.CaptureAsync());
            UniTask turning = curl.PlayAsync();
            Assert.IsTrue(curl.GetComponent<Canvas>().enabled, "the control: the page is turning");

            await clips.BeforeFrameAsync(0, CancellationToken.None);

            Assert.IsFalse(curl.GetComponent<Canvas>().enabled, "the page has landed");
            Assert.IsTrue(clips.Overlay.enabled, "and the clip starts");
            await turning;
        });
    }
}
