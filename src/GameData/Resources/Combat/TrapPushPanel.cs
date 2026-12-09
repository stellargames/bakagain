namespace GameData.Resources.Combat;

using System.Collections.Generic;

/// <summary>
/// The two lines a trap puzzle puts on the combat HUD's parchment in place of the stats panel, at
/// (0x50, 0x9a) in black: "Object will be pushed." while the cursor is on a diamond the acting member
/// can shove (<c>combat_actor_show_push_prompt</c>, CACTOR.C:1575, drawn from COMBAT.C:2547-2550), and
/// "Path is blocked!" when a shove is refused (<c>combat_actor_path_blocked_msg</c>, CACTOR.C:1585, from
/// CMBTAI.C:136), for up to <see cref="BlockedFrames"/> frames or until a click (CACTOR.C:1599).
/// </summary>
public static class TrapPushPanel {
    public static string ObjectPushed => Text.UiStrings.Get("base:uistring:world.object_pushed");
    public static string PathBlocked => Text.UiStrings.Get("base:uistring:world.path_blocked");

    public const int TextX = 0x50, TextY = 0x9a;

    /// <summary>Frames "Path is blocked!" holds (CACTOR.C:1599).</summary>
    public const int BlockedFrames = 5;

    public static IReadOnlyList<HudPanelLine> Lines(string text) => new[] { new HudPanelLine(text, TextX, TextY) };

    /// <summary>The prompt shows over a pushable cell the acting member could move to (COMBAT.C:2547-2548).</summary>
    public static bool ShowsPushPrompt(CombatTerrain cursorTerrain, bool cursorCellMovable) =>
        cursorTerrain == CombatTerrain.Pushable && cursorCellMovable;
}
