namespace BetrayalAtKrondor.Tests.Data;

using GameData.Resources.Config;
using GameData.Resources.Dialog;
using Xunit;

/// <summary>
/// How long a dialog holds itself up, from the text-speed preference
/// (<c>dialog_input_wait_timed</c>, the original's WaitForDialogInput @0x483a8).
/// </summary>
public class DialogTextSpeedTests {
    [Fact]
    public void SlowMeansWaitForThePlayer_NotAVeryLongTimeout() {
        // The engine sets an infinite deadline at speed 0 and only leaves on input.
        Assert.Null(DialogTextSpeed.AutoDismissSeconds(500, TextSpeed.Slow));
    }

    [Fact]
    public void FasterSettingsHoldTheTextForLess() {
        double? medium = DialogTextSpeed.AutoDismissSeconds(100, TextSpeed.Medium);
        double? fast = DialogTextSpeed.AutoDismissSeconds(100, TextSpeed.Fast);

        Assert.NotNull(medium);
        Assert.NotNull(fast);
        Assert.True(fast < medium);
    }

    [Fact]
    public void MoreTextHoldsForLonger() {
        double? shortLine = DialogTextSpeed.AutoDismissSeconds(20, TextSpeed.Medium);
        double? paragraph = DialogTextSpeed.AutoDismissSeconds(400, TextSpeed.Medium);

        Assert.True(paragraph > shortLine);
    }

    [Theory]
    [InlineData(0, TextSpeed.Medium, 112)]   // (0*12 + 150) * 75 / 100
    [InlineData(100, TextSpeed.Medium, 1012)] // (100*12 + 150) * 75 / 100
    [InlineData(100, TextSpeed.Fast, 675)]    // (100*12 + 150) * 50 / 100
    [InlineData(100, TextSpeed.Slow, 1350)]   // scale 100 — the raw reading time
    public void TheTickFormulaIsTheEnginesOwn(int characters, TextSpeed speed, long expected) {
        Assert.Equal(expected, DialogTextSpeed.AutoDismissTicks(characters, speed));
    }

    [Fact]
    public void TheDeadlineCountsTheSixtyHertzTimer_NotTheInterruptRate() {
        // The deadline is `+ g_timer_ticks` (WaitForDialogInput @0x483a8), and g_timer_ticks is bumped by
        // incrementTimers, registered with interval 4 (InitializeGameHardware @0x419ed) — every fourth IRQ0, so
        // 59.17 Hz (GameTick), not 236.7. Measured 2026-10-21 in the original (TASK-912): Timer2
        // advanced 900 while the BIOS tick advanced 277, i.e. 13/4 per BIOS tick.
        double medium = DialogTextSpeed.AutoDismissSeconds(100, TextSpeed.Medium)!.Value;

        Assert.Equal(1012 / GameData.Resources.Animation.GameTick.TicksPerSecond, medium, 6);
    }

    [Fact]
    public void EvenAnEmptyLineGetsAMoment() {
        // The +150 floor: a two-word answer must not vanish the instant it appears.
        Assert.True(DialogTextSpeed.AutoDismissSeconds(0, TextSpeed.Fast) > 0.2);
    }

    [Fact]
    public void NegativeLengthsAreTreatedAsEmpty() {
        Assert.Equal(
            DialogTextSpeed.AutoDismissTicks(0, TextSpeed.Fast),
            DialogTextSpeed.AutoDismissTicks(-5, TextSpeed.Fast));
    }

    [Fact]
    public void ARecordCarrying0x20NeverTimesOut() {
        // `while (deadline > g_timer_ticks || (flags & 0x20))` (WaitForDialogInput @0x483a8): with 0x20 the
        // deadline never ends the wait, whatever the text speed.
        Assert.Null(DialogTextSpeed.AutoDismissSeconds(100, TextSpeed.Fast,
            GameData.Resources.Dialog.DialogEntryFlags.KeepAcceptingKeyboard));
        Assert.NotNull(DialogTextSpeed.AutoDismissSeconds(100, TextSpeed.Fast, 0));
    }

    [Fact]
    public void AnAutoAdvanceRecordClosesItselfEvenAtSlow() {
        // The original's WaitForDialogInput @0x483a8: under flags & 0x40 the deadline is set before the text-speed test, so
        // it runs at Slow too, divided by chapter / 5 + 3. Measured in the original (TASK-912):
        // dial_z27:1203 drew 213 characters in chapter 1 and closed with no input after 902 ticks.
        double? seconds = DialogTextSpeed.AutoDismissSeconds(213, TextSpeed.Slow,
            GameData.Resources.Dialog.DialogEntryFlags.AutoAdvanceTimer, chapter: 1);

        Assert.NotNull(seconds);
        Assert.Equal(902 / GameData.Resources.Animation.GameTick.TicksPerSecond, seconds!.Value, 6);
    }

    [Fact]
    public void AnAutoAdvanceRecordGetsBrieferAsTheChaptersGoOn() {
        // `/ (nChapter / 5 + 3)`: chapters 5-9 divide by 4.
        double early = DialogTextSpeed.AutoDismissSeconds(213, TextSpeed.Slow,
            GameData.Resources.Dialog.DialogEntryFlags.AutoAdvanceTimer, chapter: 4)!.Value;
        double late = DialogTextSpeed.AutoDismissSeconds(213, TextSpeed.Slow,
            GameData.Resources.Dialog.DialogEntryFlags.AutoAdvanceTimer, chapter: 5)!.Value;

        Assert.Equal(902 / GameData.Resources.Animation.GameTick.TicksPerSecond, early, 6);
        Assert.Equal(676 / GameData.Resources.Animation.GameTick.TicksPerSecond, late, 6);
    }

    [Fact]
    public void AutoAdvanceIsDecidedBefore0x20() {
        // The 0x40 branch returns before the `while (... || (flags & 0x20))` loop is reached.
        Assert.NotNull(DialogTextSpeed.AutoDismissSeconds(100, TextSpeed.Slow,
            GameData.Resources.Dialog.DialogEntryFlags.AutoAdvanceTimer
            | GameData.Resources.Dialog.DialogEntryFlags.KeepAcceptingKeyboard, chapter: 1));
    }

    [Fact]
    public void OnlyTheDrawnCharactersCount() {
        // g_wTextWrapXAccum sums `lines[fl].end - lines[fl].start` (font_DrawWrappedTextBlock @0x4b93f): tabs, line
        // breaks and markup are not drawn. Read live in the original after dial_z27:1203: 213,
        // where the extracted text is 220 long (two tabs, one line break, `<i/>`).
        const string text = "\tThe trip was <i/>dull.\n\tWith only the occasional cold draft to chill their bones as they moved through the pass, it was a relief to finally feel the more temperate winds typical to the southern reaches of the Kingdom...";

        Assert.Equal(220, text.Length);
        Assert.Equal(213, DialogTextSpeed.DrawnCharacters(text));
    }

    // TASK-1113: every page waits with a deadline from ITS OWN drawn characters, and a page before
    // the last is waited with flags 0 (ExecuteDialog @0x494bb and WaitForDialogInput @0x483a8), so at Medium/Fast it turns by
    // itself; only Slow waits for the player. The port suppressed the deadline on every page but the
    // last, and timed the last by the whole record.
    [Fact]
    public void APageBeforeTheLastTimesOutAtMediumButNotAtSlow() {
        Assert.Equal(DialogTextSpeed.AutoDismissSeconds(40, TextSpeed.Medium),
            DialogTextSpeed.PageDeadlineSeconds(40, TextSpeed.Medium, DialogEntryFlags.AutoAdvanceTimer, 0,
                lastPage: false, paged: true));
        Assert.Null(DialogTextSpeed.PageDeadlineSeconds(40, TextSpeed.Slow, 0, 0, lastPage: false, paged: true));
    }

    [Fact]
    public void ThePagedLastPageLosesAutoAdvanceButKeepsItsOwnLength() {
        // Slow: a paged record's last page waits (its 0x40 was cleared up front).
        Assert.Null(DialogTextSpeed.PageDeadlineSeconds(30, TextSpeed.Slow, DialogEntryFlags.AutoAdvanceTimer, 0,
            lastPage: true, paged: true));
        // Medium: timed by the 30 characters on it, not the record's total.
        Assert.Equal(DialogTextSpeed.AutoDismissSeconds(30, TextSpeed.Medium),
            DialogTextSpeed.PageDeadlineSeconds(30, TextSpeed.Medium, 0, 0, lastPage: true, paged: true));
    }
}
