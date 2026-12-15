namespace GameData.Resources.Combat;

using System.Collections.Generic;

/// <summary>
/// The two lines a trap puzzle puts on the combat HUD's parchment in place of the stats panel, in
/// black: "Object will be pushed." while the cursor is on a diamond the acting member can shove (<c>UI_DisplayObjectWillBePushed</c>, @0x5e58d, drawn from the original's runCombatEncounter @0x62aaa), and
/// "Path is blocked!" when a shove is refused (<c>UI_DisplayPathIsBlocked</c>, @0x5e5cb, from
/// the original's moveCombatActorTowardTarget @0x64bc1), for up to <see cref="BlockedFrames"/> frames or until a click (UI_ShowPathIsBlocked @0x5e609).
/// </summary>
public static class TrapPushPanel {
    public static string ObjectPushed => Text.UiStrings.Get("base:uistring:world.object_pushed");
    public static string PathBlocked => Text.UiStrings.Get("base:uistring:world.path_blocked");

    /// <summary>The line's y, the original's pixel row as the sibling panels keep theirs; x is
    /// <see cref="CombatPanelLayout.TrapPromptX"/>.</summary>
    private const int TextY = 0x9a;

    /// <summary>Frames "Path is blocked!" holds (UI_ShowPathIsBlocked @0x5e609).</summary>
    public const int BlockedFrames = 5;

    public static IReadOnlyList<HudPanelLine> Lines(string text, CombatPanelLayout? layout = null) =>
        new[] { new HudPanelLine(text, (layout ?? CombatPanelLayout.Current).TrapPromptX, TextY) };

    /// <summary>The prompt shows over a pushable cell the acting member could move to (runCombatEncounter @0x62aaa).</summary>
    public static bool ShowsPushPrompt(CombatTerrain cursorTerrain, bool cursorCellMovable) =>
        cursorTerrain == CombatTerrain.Pushable && cursorCellMovable;
}
