namespace BakAgain.Tests.Editor.Core {
    using System.Reflection;
    using BakAgain.Core;
    using BakAgain.Core.Services;
    using NUnit.Framework;

    /// <summary>
    /// When the world loop may act on a dialog's exit request.
    /// </summary>
    /// <remarks>
    /// The original reads <c>nWorldLoopExitRequest</c> at the bottom of a loop pass (MainGameLoop @0x6c1da),
    /// after the dialog that wrote it has returned. The port's pump ran every frame the travel
    /// screen was visible — which it is under a dialog — so Finn's chapter-4 conversation, whose
    /// first page writes Var 17, had chapter 5's scenes start under its remaining pages.
    /// </remarks>
    public class GameFlowWorldLoopTests {
        // Request 2 is the exit that is not a chapter advance: the pump takes it at once and hands
        // its scene to a flow (TASK-1175), so the test reads the decision off the cleared request
        // without a world, a navigator or a scene player.
        private const byte NotAnAdvance = 2;

        private static (GameFlow Flow, GameSession Session) Build() {
            var session = new GameSession();
            var flow = new GameFlow(
                new Microsoft.Extensions.Logging.Abstractions.NullLogger<GameFlow>(),
                null, session, null, null, null, null, null, null, null, null, null, null, null, null);
            return (flow, session);
        }

        private static void Pump(GameFlow flow) =>
            typeof(GameFlow).GetMethod("PumpWorldLoop", BindingFlags.NonPublic | BindingFlags.Instance)
                .Invoke(flow, null);

        [Test]
        public void AnExitRequestWaitsForTheConversationToEnd() {
            var (flow, session) = Build();
            session.ChapterTransitionPending = NotAnAdvance;
            session.DialogsPlaying = 1;

            Pump(flow);
            Assert.AreEqual(NotAnAdvance, session.ChapterTransitionPending, "acted on under a dialog");

            session.DialogsPlaying = 0;
            Pump(flow);
            Assert.AreEqual(0, session.ChapterTransitionPending, "control: taken once it has ended");
        }

        // The wait above makes a stale count fatal: a play counted and never released froze every
        // later teleport and chapter change. Measured in chapter 6: after a load the count read 1
        // with nothing on screen, and the palace ladder's queued move never ran.
        [Test]
        public void NoPlaySurvivesAClearedSession() {
            var (flow, session) = Build();
            session.DialogsPlaying = 1;
            session.ChapterTransitionPending = NotAnAdvance;

            session.Clear();
            session.ChapterTransitionPending = NotAnAdvance;
            Pump(flow);

            Assert.AreEqual(0, session.DialogsPlaying);
            Assert.AreEqual(0, session.ChapterTransitionPending, "the world loop runs again");
        }
    }

    /// <summary>
    /// Chapter 4's setup arm lights the torch it hands Gorath: the original's go_to_chapter_impl @0x41f0a's
    /// <c>updateLightSources(SetLightTimer(0, 0x2a30))</c> is a kind-1 (light) timer on
    /// key 0, the carried light, for six game hours. The port skipped it as a fade (TASK-995).
    /// </summary>
    public class ChapterSetupArmTests {
        [Test]
        public void ChapterFourLightsTheTorchForSixHours() {
            var session = new GameSession();
            var clock = new GameClock(session);

            GameFlow.ApplyChapterSetupArm(session, clock, 4);

            Assert.AreEqual(0x2a30, clock.RemainingTicks(
                GameData.Resources.Dialog.Actions.TimerType.Light, GameData.Resources.Inventory.ItemLight.TimerKey));
        }

        [Test]
        public void AnotherChapterLightsNothing() {
            var session = new GameSession();
            var clock = new GameClock(session);

            GameFlow.ApplyChapterSetupArm(session, clock, 5);

            Assert.AreEqual(0, clock.RemainingTicks(
                GameData.Resources.Dialog.Actions.TimerType.Light, GameData.Resources.Inventory.ItemLight.TimerKey));
        }
    }
}
