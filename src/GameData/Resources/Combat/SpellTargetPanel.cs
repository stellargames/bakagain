namespace GameData.Resources.Combat;

using System.Collections.Generic;

/// <summary>
/// The parchment while a combat spell waits for its target — <c>combat_arena_draw_tgt_info_hud</c>
/// (combat_arena_draw_tgt_info_hud @0x60a71): "Choose a target", the spell's name, and for a damage spell over a living
/// enemy its accuracy and damage. Same plaque and pens as <see cref="ShootTargetPanel"/>.
/// </summary>
public static class SpellTargetPanel {
    /// <summary>The one damage-kind spell the panel never rates: <c>param_2 != 0x2c</c>.</summary>
    public const int UnratedSpellId = 0x2c;

    /// <summary>Whether the accuracy and damage lines appear: a living encounter actor under the
    /// cursor, a kind-0 spell, and not spell 0x2c.</summary>
    // The spell panel's own EXE entries (the first of the two blocks; keyed "_melee" by an old
    // misreading, kept for key stability — see ExeStringManifest), so a pack translates them.
    public static string Prompt => Text.UiStrings.Get("base:uistring:combat.choose_target_melee");
    public static string AccuracyLabel => Text.UiStrings.Get("base:uistring:combat.accuracy_label_melee");
    public static string DamageLabel => Text.UiStrings.Get("base:uistring:combat.damage_label_melee");

    public static bool ShowsTargetStats(bool liveEnemy, int spellKind, int spellId) =>
        liveEnemy && spellKind == 0 && spellId != UnratedSpellId;

    /// <param name="layout">The columns (the shoot panel's); <see cref="CombatPanelLayout.Current"/> when null.</param>
    public static IReadOnlyList<HudPanelLine> Lines(string? spellName, bool showStats, int accuracy, int damage,
        CombatPanelLayout? layout = null) {
        layout ??= CombatPanelLayout.Current;
        int y = ShootTargetPanel.PromptY;
        var lines = new List<HudPanelLine> {
            new HudPanelLine(Prompt, ShootTargetPanel.CentreX, y, HudPanelAlign.Centre),
        };
        if (!string.IsNullOrEmpty(spellName)) {
            y += ShootTargetPanel.LineStep;
            lines.Add(new HudPanelLine(spellName, ShootTargetPanel.CentreX, y, HudPanelAlign.Centre));
        }
        y += ShootTargetPanel.StatsGap;
        if (!showStats) {
            return lines;
        }
        // The spell panel prints the chance as computed: no 2% floor, unlike the shot's.
        lines.Add(new HudPanelLine(AccuracyLabel, layout.TargetLabelX, y));
        lines.Add(new HudPanelLine(Text.UiTemplates.Percent(accuracy), layout.TargetValueX, y));
        y += ShootTargetPanel.LineStep;
        lines.Add(new HudPanelLine(DamageLabel, layout.TargetLabelX, y));
        lines.Add(new HudPanelLine(damage.ToString(), layout.TargetValueX, y));
        return lines;
    }
}
