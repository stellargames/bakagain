namespace BakAgain.Tests.PlayMode.UI.Navigation {
    using System.Collections;
    using System.Collections.Generic;
    using BakAgain.UI.Navigation;
    using Cysharp.Threading.Tasks;
    using NUnit.Framework;
    using UnityEngine.TestTools;

    [BakAgain.Tests.TestSupport.CheckExpectedLog]
    public class ScreenNavigatorTests {
        private sealed class RecordingScreen : IScreen {
            private readonly List<string> _log;
            private readonly string _name;
            public bool Shown;
            public RecordingScreen(string name, List<string> log) { _name = name; _log = log; }
            public UniTask ShowAsync() { Shown = true; _log.Add("show:" + _name); return UniTask.CompletedTask; }
            public UniTask HideAsync() { Shown = false; _log.Add("hide:" + _name); return UniTask.CompletedTask; }
            public int Left;
            public bool ShownWhenLeft;
            public void OnLeftStack() { Left++; ShownWhenLeft = Shown; }
        }

        [UnityTest]
        public IEnumerator Push_HidesCurrentBeforeShowingNew_OnlyTopEnabled() => UniTask.ToCoroutine(async () => {
            var log = new List<string>();
            var nav = new ScreenNavigator();
            var travel = new RecordingScreen("travel", log);
            var menu = new RecordingScreen("menu", log);
            var prefs = new RecordingScreen("prefs", log);

            await nav.ResetTo(travel);
            await nav.Push(menu);
            log.Clear();
            await nav.Push(prefs);

            // Only prefs (the top) is shown; menu was hidden first.
            Assert.IsTrue(prefs.Shown && !menu.Shown && !travel.Shown, "only the top is enabled. log=" + string.Join(",", log));
            int hideMenu = log.IndexOf("hide:menu");
            int showPrefs = log.IndexOf("show:prefs");
            Assert.GreaterOrEqual(hideMenu, 0, "menu hidden. log=" + string.Join(",", log));
            Assert.Less(hideMenu, showPrefs, "current must hide before new shows (dip). log=" + string.Join(",", log));
        });

        [UnityTest]
        public IEnumerator PoppingTheBaseScreenIsRefused() => UniTask.ToCoroutine(async () => {
            // TASK-569's defect: a pop that removes the screen ResetTo installed. Refused (TASK-1191).
            var nav = new ScreenNavigator();
            var travel = new RecordingScreen("travel", new List<string>());
            await nav.ResetTo(travel);
            await nav.Pop();
            Assert.AreSame(travel, nav.Current);
            Assert.IsTrue(travel.Shown);
        });

        [UnityTest]
        public IEnumerator ASecondCancelDuringTheMenusCloseLeavesTheHud() => UniTask.ToCoroutine(async () => {
            // TASK-1191: in game, Options then Esc Esc a frame apart. Both pops are queued before
            // the first has finished; the second used to take the travel HUD and show nothing.
            var nav = new ScreenNavigator();
            var travel = new RecordingScreen("travel", new List<string>());
            var menu = new RecordingScreen("menu", new List<string>());
            await nav.ResetTo(travel);
            await nav.Push(menu);
            UniTask first = nav.Pop();
            UniTask second = nav.Pop();
            await UniTask.WhenAll(first, second);
            Assert.AreSame(travel, nav.Current, "the HUD is still the screen shown");
            Assert.IsTrue(travel.Shown && !menu.Shown);
        });

        [UnityTest]
        public IEnumerator PoppingYourOwnScreenOffAnEmptyStackIsSilent() => UniTask.ToCoroutine(async () => {
            // TASK-635: the chapter change clears the HUD and the cutscene player then pushes and
            // pops its own screen. Emptying the stack that way is the caller finishing.
            var warnings = 0;
            void Count(string message, string trace, UnityEngine.LogType type) {
                if (message.Contains("Pop emptied the stack")) {
                    warnings++;
                }
            }
            UnityEngine.Application.logMessageReceived += Count;
            try {
                var nav = new ScreenNavigator();
                await nav.ResetTo(new RecordingScreen("travel", new List<string>()));
                await nav.Clear();
                await nav.Push(new RecordingScreen("cutscene", new List<string>()));
                await nav.Pop();
                Assert.AreEqual(0, warnings, "popping your own pushed screen is not TASK-569");

                Assert.IsNull(nav.Current, "the caller's own screen came off");
            } finally {
                UnityEngine.Application.logMessageReceived -= Count;
            }
        });

        [UnityTest]
        public IEnumerator Pop_ReShowsPreviousTop() => UniTask.ToCoroutine(async () => {
            var log = new List<string>();
            var nav = new ScreenNavigator();
            var travel = new RecordingScreen("travel", log);
            var menu = new RecordingScreen("menu", log);
            var prefs = new RecordingScreen("prefs", log);
            await nav.ResetTo(travel);
            await nav.Push(menu);
            await nav.Push(prefs);
            log.Clear();
            await nav.Pop();
            Assert.IsTrue(menu.Shown && !prefs.Shown && !travel.Shown, "menu re-shown, prefs hidden. log=" + string.Join(",", log));
            int hidePrefs = log.IndexOf("hide:prefs");
            int showMenu = log.IndexOf("show:menu");
            Assert.Less(hidePrefs, showMenu, "outgoing hides before incoming shows. log=" + string.Join(",", log));
        });

        [UnityTest]
        public IEnumerator PopCount_SkipsTheScreensBetween() => UniTask.ToCoroutine(async () => {
            // TASK-850: a save from the in-game menu drops the save dialog AND the menu, and the menu
            // must not flash back up between them.
            var log = new List<string>();
            var nav = new ScreenNavigator();
            var travel = new RecordingScreen("travel", log);
            var menu = new RecordingScreen("menu", log);
            var save = new RecordingScreen("save", log);
            await nav.ResetTo(travel);
            await nav.Push(menu);
            await nav.Push(save);
            log.Clear();

            await nav.Pop(2);

            Assert.AreEqual("hide:save,show:travel", string.Join(",", log));
            Assert.AreSame(travel, nav.Current);
        });

        [UnityTest]
        public IEnumerator ResetTo_HidesEverythingAndShowsRoot() => UniTask.ToCoroutine(async () => {
            var log = new List<string>();
            var nav = new ScreenNavigator();
            var travel = new RecordingScreen("travel", log);
            var menu = new RecordingScreen("menu", log);
            var main = new RecordingScreen("main", log);
            await nav.ResetTo(travel);
            await nav.Push(menu);
            await nav.ResetTo(main);
            Assert.IsTrue(main.Shown && !menu.Shown && !travel.Shown, "only main shown. log=" + string.Join(",", log));
        });
        /// <summary>
        /// TWO PUSHES OF ONE SINGLETON, TWO POPS, AND THE STACK IS EMPTY. (TASK-569, candidate B)
        /// </summary>
        /// <remarks>
        /// <b>This pins today's behaviour; it does not endorse it.</b> <c>AddTop</c> treats a
        /// re-push of a screen already on the stack as move-to-top — it removes the existing entry
        /// and adds one, so the DEPTH does not change — while each close still pops one. Two
        /// independent openers of the same singleton therefore cost the screen underneath them.
        ///
        /// <para>That matters because <c>InventoryMenu</c> is a singleton with <b>eight</b> push
        /// sites, two of which can fire around one fight: <c>WorldRuntime.OpenCorpseLoot</c> and the
        /// combat inventory. TASK-569 records a fight ending with the navigator completely empty and
        /// the travel screen disabled, which is exactly the end state here.</para>
        ///
        /// <para><b>LATENT, not currently reachable — established 2026-09-20 and kept anyway.</b>
        /// Reaching it needs two pushes with NO pop between them and then two pops, and no caller
        /// does that: every push is paired with one closer, and the one "extra" pop
        /// (<c>InventoryMenu</c> popping itself when a lock opens) is paired with the push that
        /// opened the lock screen. The lock-pick-then-loot sequence looked like a way in until
        /// <c>Serialize</c> was read — it is FIFO and each op runs start-to-finish, so the
        /// fire-and-forget push queues BEHIND the in-flight self-pop and the order is always
        /// pop-then-push.</para>
        ///
        /// <para>So this pins a property of the navigator that its callers do not exercise today.
        /// It is worth keeping as the guard for the day one does — a screen with a second closer,
        /// or a push that skips the queue — and so the asymmetry is not re-derived from scratch a
        /// third time.</para>
        /// </remarks>
        [UnityTest]
        public IEnumerator RePushingOneScreenThenPoppingTwiceEmptiesTheStack() =>
            UniTask.ToCoroutine(async () => {
                var log = new List<string>();
                var nav = new ScreenNavigator();
                var travel = new RecordingScreen("travel", log);
                var inventory = new RecordingScreen("inventory", log);

                await nav.ResetTo(travel);
                await nav.Push(inventory);          // opener one: a corpse loot
                BakAgain.Tests.TestSupport.ExpectedLog.Expect(UnityEngine.LogType.Warning, new System.Text.RegularExpressions.Regex(
                    "pushed while already on the stack"));
                await nav.Push(inventory);          // opener two: the same singleton again

                // Each opener closes what it opened.
                await nav.Pop();
                // Two pushes of one singleton collapse to a single entry, so the second pop would
                // take the travel screen underneath; since TASK-1191 a pop never removes a base.
                await nav.Pop();

                Assert.AreSame(travel, nav.Current, "the base survives the extra pop");
                Assert.IsTrue(travel.Shown);
            });

        /// <summary>The control: two DIFFERENT screens balance exactly.</summary>
        [UnityTest]
        public IEnumerator TwoDifferentScreensPushedAndPoppedLeaveTheBase() =>
            UniTask.ToCoroutine(async () => {
                var log = new List<string>();
                var nav = new ScreenNavigator();
                var travel = new RecordingScreen("travel", log);
                var inventory = new RecordingScreen("inventory", log);
                var sheet = new RecordingScreen("sheet", log);

                await nav.ResetTo(travel);
                await nav.Push(inventory);
                await nav.Push(sheet);
                await nav.Pop();
                await nav.Pop();

                Assert.AreSame(travel, nav.Current, "the base screen survives a balanced pair");
                Assert.IsTrue(travel.Shown);
            });

        /// <summary>
        /// TASK-900: the wait is for the screen to leave the STACK. Preferences -> Enhanced -> Mods
        /// covered Enhanced, Preferences' wait ended, and its unsaved picks were re-copied on return.
        /// </summary>
        [UnityTest]
        public IEnumerator PushAndWaitOutlastsAScreenPushedOverIt() =>
            UniTask.ToCoroutine(async () => {
                var log = new List<string>();
                var nav = new ScreenNavigator();
                var prefs = new RecordingScreen("prefs", log);
                var enhanced = new RecordingScreen("enhanced", log);
                var mods = new RecordingScreen("mods", log);

                await nav.ResetTo(prefs);
                bool done = false;
                nav.PushAndWaitAsync(enhanced).ContinueWith(() => done = true).Forget();
                await UniTask.DelayFrame(2);

                await nav.Push(mods);
                await UniTask.DelayFrame(2);
                Assert.IsFalse(done, "covered, not closed: Enhanced is still on the stack under Mods");

                await nav.Pop();
                await UniTask.DelayFrame(2);
                Assert.IsFalse(done, "Enhanced is back on top and still open");

                await nav.Pop();
                await UniTask.DelayFrame(2);
                Assert.IsTrue(done, "Enhanced left the stack, so the wait ends");
            });

        /// <summary>
        /// TASK-925: a COVERED screen is hidden but not closed. Only leaving the stack tells a
        /// screen its visit is over — once, before it hides, whichever operation removed it.
        /// </summary>
        [UnityTest]
        public IEnumerator OnlyLeavingTheStackClosesAScreen_NotBeingCovered() =>
            UniTask.ToCoroutine(async () => {
                var log = new List<string>();
                var nav = new ScreenNavigator();
                var travel = new RecordingScreen("travel", log);
                var pack = new RecordingScreen("pack", log);
                var sheet = new RecordingScreen("sheet", log);

                await nav.ResetTo(travel);
                await nav.Push(pack);
                await nav.Push(sheet);
                Assert.IsFalse(pack.Shown, "covered: hidden");
                await nav.Pop();
                Assert.AreEqual(0, pack.Left, "covered and uncovered, never closed. log=" + string.Join(",", log));
                Assert.AreEqual(1, sheet.Left, "the sheet closed");

                await nav.Pop();
                Assert.AreEqual(1, pack.Left);
                Assert.IsTrue(pack.ShownWhenLeft, "closed before it hides, collaborators still up");

                // Removed from BENEATH another screen: closed although it was already hidden.
                await nav.Push(pack);
                await nav.Push(sheet);
                await nav.Pop(2);
                Assert.AreEqual(2, pack.Left, "Pop(2) closes the covered one too");
                Assert.AreEqual(2, sheet.Left);

                await nav.Push(pack);
                await nav.Replace(sheet);
                Assert.AreEqual(3, pack.Left, "Replace closes what it replaces");
                await nav.Clear();
                Assert.AreEqual(3, sheet.Left, "Clear closes everything");
                Assert.AreEqual(1, travel.Left);
            });
    }
}
