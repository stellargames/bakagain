namespace GameData.Resources.Text;

using Jeffijoe.MessageFormat;
using System;
using System.Collections.Generic;
using System.Globalization;

/// <summary>
/// Sentences the port assembles from pieces, as ICU MessageFormat templates (TASK-776) — so a
/// translation can put the name after the verb, or pluralise a count, which concatenation cannot.
/// </summary>
/// <remarks>
/// <b>The English is still the original's pieces.</b> Each template is composed from the
/// catalog's own EXE strings, quoted so they read as literal text, which keeps English output
/// byte-identical and the game's text out of the repository. The composed templates are catalog
/// entries under <c>port:template:</c>, so a language pack translates them and the POT lists them.
/// Formatting is jeffijoe's MessageFormat.NET (MIT): CLDR plural rules for the catalog's locale.
/// </remarks>
public static class UiTemplates {
    /// <summary>"<c>{name}</c> asked about:" — the keyword prompt's heading (<c>KeywordPrompt</c>).</summary>
    public const string AskedAbout = "port:template:asked_about";

    /// <summary>"<c>{count}</c> quarrels remaining" — the shoot panel's no-target line.</summary>
    public const string QuarrelsRemaining = "port:template:quarrels_remaining";

    /// <summary>"<c>{current}</c> of <c>{max}</c>" — the camp screen's health and stamina.</summary>
    public const string CurrentOfMax = "port:template:current_of_max";

    /// <summary>"Cancel" — the party picker's last row; no EXE entry carries it alone.</summary>
    public const string PartyPickerCancel = "port:template:party_picker_cancel";

    /// <summary>"GoodBye" — the ask-about menu's farewell, a literal in the original's BuildKeywordMenu @0x4ae91.</summary>
    public const string Farewell = "port:template:farewell";

    /// <summary>"OK" — the button of a dialog record with no branches.</summary>
    public const string Ok = "port:template:ok";

    /// <summary>"Give: <c>{n}</c>", with " (All)" at the maximum — the original's quantityPickerDialog @0x59ea1, from the
    /// EXE's own pieces. <c>{max}</c> is <c>yes</c> or <c>no</c>.</summary>
    public const string QuantityGive = "port:template:quantity_give";

    // The boot screens, shown before the game data is found (TASK-775, decision 5: one system).
    public const string BootLoading = "port:template:boot_loading";

    // The game-files setup wizard (TASK-1014).
    public const string BootStepOf = "port:template:boot_step_of";
    public const string BootFrom = "port:template:boot_from";
    public const string BootFromFiles = "port:template:boot_from_files";
    public const string BootWelcomeTitle = "port:template:boot_welcome_title";
    public const string BootWelcomeBody = "port:template:boot_welcome_body";
    public const string BootNoGame = "port:template:boot_no_game";
    public const string BootFindFiles = "port:template:boot_find_files";
    public const string BootWhereLink = "port:template:boot_where_link";
    public const string BootBuyLink = "port:template:boot_buy_link";
    public const string BootStuckLink = "port:template:boot_stuck_link";
    public const string BootChooseFolderTitle = "port:template:boot_choose_folder_title";
    public const string BootChooseFolderBodyAndroid = "port:template:boot_choose_folder_body_android";
    public const string BootChooseFolderBodyShortAndroid = "port:template:boot_choose_folder_body_short_android";
    public const string BootDownloadNote = "port:template:boot_download_note";
    public const string BootChooseFolder = "port:template:boot_choose_folder";
    public const string BootPickOtherAndroid = "port:template:boot_pick_other_android";
    public const string BootPhoneHelpLink = "port:template:boot_phone_help_link";
    public const string BootFoundTitle = "port:template:boot_found_title";
    public const string BootFoundBody = "port:template:boot_found_body";
    public const string BootUseThis = "port:template:boot_use_this";
    public const string BootChooseAnother = "port:template:boot_choose_another";
    public const string BootChooseFolderBodyDesktop = "port:template:boot_choose_folder_body_desktop";
    public const string BootCaseNote = "port:template:boot_case_note";
    public const string BootBrowse = "port:template:boot_browse";
    public const string BootMissing = "port:template:boot_missing";
    public const string BootMissingHint = "port:template:boot_missing_hint";
    public const string BootFoundCount = "port:template:boot_found_count";
    public const string BootDamaged = "port:template:boot_damaged";
    public const string BootEmpty = "port:template:boot_empty";
    public const string BootDamagedInPlace = "port:template:boot_damaged_in_place";
    public const string BootOkCount = "port:template:boot_ok_count";
    public const string BootNotAZip = "port:template:boot_not_a_zip";
    public const string BootCopyErrorFound = "port:template:boot_copy_error_found";
    public const string BootInstallerUnreadable = "port:template:boot_installer_unreadable";
    public const string BootInstallerUnreadableAndroid = "port:template:boot_installer_unreadable_android";
    public const string BootNothingHere = "port:template:boot_nothing_here";
    public const string BootCopyFailed = "port:template:boot_copy_failed";
    public const string BootCopyFailedDesktop = "port:template:boot_copy_failed_desktop";
    public const string BootCopyFailedFound = "port:template:boot_copy_failed_found";
    public const string BootFolder = "port:template:boot_folder";
    public const string BootZipDamaged = "port:template:boot_zip_damaged";
    public const string BootZipTooLarge = "port:template:boot_zip_too_large";
    public const string BootFoundBodyOther = "port:template:boot_found_body_other";
    public const string BootPermission = "port:template:boot_permission";
    public const string BootCopying = "port:template:boot_copying";
    public const string BootCopyError = "port:template:boot_copy_error";
    public const string BootCopyErrorDesktop = "port:template:boot_copy_error_desktop";
    public const string BootNoFolderPicker = "port:template:boot_no_folder_picker";
    public const string BootNoFilePicker = "port:template:boot_no_file_picker";
    public const string BootChooseAgain = "port:template:boot_choose_again";
    public const string BootAllSet = "port:template:boot_all_set";
    public const string BootCopiedNote = "port:template:boot_copied_note";
    public const string BootPlay = "port:template:boot_play";
    public const string BootBack = "port:template:boot_back";
    public const string BootHelpTitleAndroid = "port:template:boot_help_title_android";
    public const string BootHelpTitleDesktop = "port:template:boot_help_title_desktop";
    public const string BootHelpBodyAndroid = "port:template:boot_help_body_android";
    public const string BootHelpBodyWindows = "port:template:boot_help_body_windows";
    public const string BootHelpBodyLinux = "port:template:boot_help_body_linux";
    public const string BootMoreHelpWeb = "port:template:boot_more_help_web";
    public const string BootStuckTitle = "port:template:boot_stuck_title";
    public const string BootStuckBody = "port:template:boot_stuck_body";
    public const string BootAskForum = "port:template:boot_ask_forum";
    public const string BootShareLog = "port:template:boot_share_log";
    public const string BootOpenLogFolder = "port:template:boot_open_log_folder";
    public const string BootCopied = "port:template:boot_copied";
    public const string BootVersionCopy = "port:template:boot_version_copy";
    public const string BootVersionCopyAndroid = "port:template:boot_version_copy_android";
    public const string BootVersion = "port:template:boot_version";
    public const string BootExtracting = "port:template:boot_extracting";
    public const string BootInstallerDamaged = "port:template:boot_installer_damaged";

    // The touch controls' own words; the original had no touch screen.
    public const string TouchMove = "port:template:touch_move";
    public const string TouchCast = "port:template:touch_cast";
    public const string TouchCastHere = "port:template:touch_cast_here";

    /// <summary>The main menu's V banner: "Version <c>{version}</c>" — the port's own version where
    /// the original printed its EXE's "Version 1.02 CD" (VersionBanner).</summary>
    public const string VersionBannerKey = "port:template:version_banner";

    /// <summary>The Preferences screen's bug-report line: "BaK-Again <c>{version}</c>   Log: <c>{log}</c>".</summary>
    public const string BuildInfoKey = "port:template:build_info";

    /// <summary>"<c>{n}</c>%" — every percentage the port builds; "94 %" in a language that spaces it.</summary>
    public const string PercentKey = "port:template:percent";

    /// <summary><paramref name="n"/> as a percentage, through <see cref="PercentKey"/>.</summary>
    /// <remarks>The combat panels redraw every frame, so the untranslated "{n}%" with a whole number
    /// skips MessageFormat: same text, no allocation of a value table per call.</remarks>
    public static string Percent(object n) =>
        n is int whole && (!UiStrings.Catalog.TryGet(PercentKey, out string template) || template == EnglishPercent)
            ? whole.ToString(CultureInfo.InvariantCulture) + "%"
            : Format(PercentKey, ("n", n));

    private const string EnglishPercent = "{n}%";

    /// <summary>The Preferences screen's language button (TASK-782): "Language: <c>{name}</c>".</summary>
    public const string LanguageChoiceKey = "port:template:language_choice";

    /// <summary>Once a different language is chosen: "<c>{name}</c> (restart)" — it applies when the
    /// game next starts, and the shorter wording still fits the button.</summary>
    public const string LanguageChoicePendingKey = "port:template:language_choice_pending";

    /// <summary>A pack its header marks <c>X-Status: beta</c>, named on the language button:
    /// "<c>{name}</c> (beta)" — playable, not yet reviewed.</summary>
    public const string LanguageBetaKey = "port:template:language_beta";

    /// <summary>The Preferences screen's Enhanced button: "Enhanced: <c>{state}</c>".</summary>
    public const string EnhancedButtonKey = "port:template:enhanced_button";
    public const string EnhancedStateOn = "port:template:enhanced_state_on";
    public const string EnhancedStateOff = "port:template:enhanced_state_off";
    public const string EnhancedFeatureFullScreen = "port:template:enhanced_feature_full_screen";
    public const string EnhancedFeatureMouseLook = "port:template:enhanced_feature_mouse_look";
    public const string EnhancedFeatureRings = "port:template:enhanced_feature_rings";
    public const string EnhancedFeatureBookFont = "port:template:enhanced_feature_book_font";
    public const string EnhancedFeaturePageTurn = "port:template:enhanced_feature_page_turn";
    public const string EnhancedFeatureInventory = "port:template:enhanced_feature_inventory";
    public const string EnhancedFeatureSky = "port:template:enhanced_feature_sky";
    public const string EnhancedFeatureLighting = "port:template:enhanced_feature_lighting";
    public const string EnhancedFeatureCasting = "port:template:enhanced_feature_casting";
    public const string EnhancedFeatureContinuousMovement = "port:template:enhanced_feature_continuous_movement";
    public const string EnhancedFeatureCombat = "port:template:enhanced_feature_combat";
    public const string EnhancedFeatureFogOfWar = "port:template:enhanced_feature_fog_of_war";

    /// <summary>The Enhanced settings' shadows row: "Shadows: <c>{state}</c>", Off (the On/Off "Off"),
    /// Blobs or Sun.</summary>
    public const string EnhancedShadowsKey = "port:template:enhanced_shadows";
    public const string EnhancedShadowsBlobs = "port:template:enhanced_shadows_blobs";
    public const string EnhancedShadowsSun = "port:template:enhanced_shadows_sun";

    /// <summary>The Enhanced settings screen: its title and headings, the game-files and mods folders
    /// (the start-up prompt's fields, kept here too), and Save/Cancel.</summary>
    public const string EnhancedSettingsTitle = "port:template:enhanced_settings_title";
    public const string EnhancedFeaturesHeading = "port:template:enhanced_features_heading";
    public const string EnhancedFoldersHeading = "port:template:enhanced_folders_heading";
    public const string EnhancedGameFolder = "port:template:enhanced_game_folder";
    public const string EnhancedMods = "port:template:enhanced_mods";
    public const string EnhancedModsFolder = "port:template:enhanced_mods_folder";
    public const string EnhancedBrowse = "port:template:enhanced_browse";
    public const string EnhancedNotSet = "port:template:enhanced_not_set";
    public const string EnhancedBadGameFolder = "port:template:enhanced_bad_game_folder";
    public const string EnhancedSave = "port:template:enhanced_save";
    public const string EnhancedCancel = "port:template:enhanced_cancel";

    /// <summary>The update notice (TASK-1017): the Enhanced settings' switch, and the main menu's line
    /// "Update <c>{version}</c> available. Click to download.", a link to the download page.</summary>
    public const string EnhancedCheckForUpdates = "port:template:enhanced_check_for_updates";
    public const string RestoreShopBuybackBug = "port:template:restore_shop_buyback_bug";
    public const string CombatSpeedKey = "port:template:combat_speed";
    public const string CombatSpeedSlow = "port:template:combat_speed_slow";
    public const string CombatSpeedNormal = "port:template:combat_speed_normal";
    public const string CombatSpeedFast = "port:template:combat_speed_fast";
    public const string CombatSpeedUltra = "port:template:combat_speed_ultra";
    public const string UpdateAvailable = "port:template:update_available";

    /// <summary>The Controls page of the Enhanced settings (TASK-1080): a row per remappable key,
    /// "<c>{action}</c>: <c>{key}</c>", the prompt while one waits for a key, and its buttons.</summary>
    public const string ControlsTitle = "port:template:controls_title";
    public const string ControlsRow = "port:template:controls_row";
    public const string ControlsPressAKey = "port:template:controls_press_a_key";
    public const string ControlsPressAButton = "port:template:controls_press_a_button";
    public const string ControlsUnbound = "port:template:controls_unbound";
    public const string ControlsReset = "port:template:controls_reset";
    public const string ControlsBack = "port:template:controls_back";
    public const string ControlsDone = "port:template:controls_done";
    public const string ControlsForward = "port:template:controls_forward";
    public const string ControlsTurnLeft = "port:template:controls_turn_left";
    public const string ControlsTurnRight = "port:template:controls_turn_right";
    public const string ControlsSwing = "port:template:controls_swing";
    public const string ControlsCombatOverlay = "port:template:controls_combat_overlay";
    public const string ControlsSecondKey = "port:template:controls_second_key";
    public const string ControlsGroupWalk = "port:template:controls_group_walk";
    public const string ControlsGroupCombat = "port:template:controls_group_combat";
    public const string ControlsGroupMenus = "port:template:controls_group_menus";
    public const string ControlsGroupHotkeys = "port:template:controls_group_hotkeys";
    public const string ControlsSkipNote = "port:template:controls_skip_note";
    public const string ControlsPanUp = "port:template:controls_pan_up";
    public const string ControlsPanDown = "port:template:controls_pan_down";
    public const string ControlsPanLeft = "port:template:controls_pan_left";
    public const string ControlsPanRight = "port:template:controls_pan_right";
    public const string ControlsActivate = "port:template:controls_activate";
    public const string ControlsCancel = "port:template:controls_cancel";
    public const string ControlsUp = "port:template:controls_up";
    public const string ControlsDown = "port:template:controls_down";
    public const string ControlsLeft = "port:template:controls_left";
    public const string ControlsRight = "port:template:controls_right";
    public const string ControlsNext = "port:template:controls_next";
    public const string ControlsPrevious = "port:template:controls_previous";
    public const string ControlsPageUp = "port:template:controls_page_up";
    public const string ControlsPageDown = "port:template:controls_page_down";
    public const string ControlsFirst = "port:template:controls_first";
    public const string ControlsLast = "port:template:controls_last";
    public const string ControlsSelect = "port:template:controls_select";
    public const string ControlsInspect = "port:template:controls_inspect";
    public const string ControlsNorthUp = "port:template:controls_north_up";
    public const string ControlsHotkey = "port:template:controls_hotkey";
    public const string ControlsSelectKey = "port:template:controls_select_key";
    public const string ControlsInspectKey = "port:template:controls_inspect_key";
    public const string ControlsShiftLeft = "port:template:controls_shift_left";
    public const string ControlsShiftRight = "port:template:controls_shift_right";
    public const string ControlsCtrl = "port:template:controls_ctrl";
    public const string ControlsGroupModifiers = "port:template:controls_group_modifiers";
    /// <summary>The Controls page's gamepad rows: the pad's menu buttons, its travel-screen buttons and the
    /// stick that walks.</summary>
    public const string ControlsGroupPadMenus = "port:template:controls_group_pad_menus";
    public const string ControlsGroupPadTravel = "port:template:controls_group_pad_travel";
    public const string ControlsWalkStick = "port:template:controls_walk_stick";
    public const string ControlsPadInspect = "port:template:controls_pad_inspect";
    public const string ControlsPadCursor = "port:template:controls_pad_cursor";
    public const string ControlsPadCamp = "port:template:controls_pad_camp";
    public const string ControlsPadCast = "port:template:controls_pad_cast";
    public const string ControlsPadMap = "port:template:controls_pad_map";
    public const string ControlsPadOptions = "port:template:controls_pad_options";
    public const string ControlsPadFirstPortrait = "port:template:controls_pad_first_portrait";
    public const string ControlsPadThirdPortrait = "port:template:controls_pad_third_portrait";

    /// <summary>The Mods screen (mod system spec 4.6): a row per installed mod, "[<c>{on}</c>] <c>{name}</c>
    /// <c>{version}</c>", its buttons and a line per problem (<c>{other}</c>: the mod or game version it
    /// names); and the missing-mods dialog on load, a line per mod the save was made with.</summary>
    public const string ModsTitle = "port:template:mods_title";
    public const string ModsInstalled = "port:template:mods_installed";
    public const string ModsRow = "port:template:mods_row";
    public const string ModsUp = "port:template:mods_up";
    public const string ModsDown = "port:template:mods_down";
    public const string ModsUninstall = "port:template:mods_uninstall";
    public const string ModsUninstallConfirm = "port:template:mods_uninstall_confirm";
    public const string ModsInstallFile = "port:template:mods_install_file";
    public const string ModsInboxHint = "port:template:mods_inbox_hint";
    public const string ModsInstallFailed = "port:template:mods_install_failed";
    public const string ModsProblemMissingDependency = "port:template:mods_problem_missing_dependency";
    public const string ModsProblemDependencyVersion = "port:template:mods_problem_dependency_version";
    public const string ModsProblemConflict = "port:template:mods_problem_conflict";
    public const string ModsProblemGameVersion = "port:template:mods_problem_game_version";
    public const string ModsNone = "port:template:mods_none";
    public const string ModsMissingTitle = "port:template:mods_missing_title";
    public const string ModsMismatchTitle = "port:template:mods_mismatch_title";
    public const string ModsMissingLine = "port:template:mods_missing_line";
    public const string ModsMajorLine = "port:template:mods_major_line";
    public const string ModsLoadAnyway = "port:template:mods_load_anyway";
    public const string ModsCancel = "port:template:mods_cancel";

    /// <summary>The Enhanced cast screen's hint line, for picking a spell and for choosing its power,
    /// by mouse and by finger; and the "of {max}" under the power readout in the ring.</summary>
    public const string EnhancedCastHintPick = "port:template:enhanced_cast_hint_pick";
    public const string EnhancedCastHintPickTouch = "port:template:enhanced_cast_hint_pick_touch";
    public const string EnhancedCastHintPower = "port:template:enhanced_cast_hint_power";
    public const string EnhancedCastHintPowerTouch = "port:template:enhanced_cast_hint_power_touch";
    public const string EnhancedCastPowerOf = "port:template:enhanced_cast_power_of";

    /// <summary>A foe's plate on the enhanced combat board: how many of its kind the party has seen (TASK-972).</summary>
    public const string EnhancedCombatSeen = "port:template:enhanced_combat_seen";

    /// <summary>Why a combat stone is greyed (or warned) this turn (TASK-972): {name} is the hero, {condition} the affliction.</summary>
    public const string EnhancedAvailFoeAdjacent = "port:template:enhanced_avail_foe_adjacent";
    public const string EnhancedAvailNoQuarrels = "port:template:enhanced_avail_no_quarrels";
    public const string EnhancedAvailNoCrossbow = "port:template:enhanced_avail_no_crossbow";
    public const string EnhancedAvailNotACaster = "port:template:enhanced_avail_not_a_caster";
    public const string EnhancedAvailHeroDown = "port:template:enhanced_avail_hero_down";
    public const string EnhancedAvailRetreatForbidden = "port:template:enhanced_avail_retreat_forbidden";
    public const string EnhancedAvailTerrain = "port:template:enhanced_avail_terrain";
    public const string EnhancedAvailNoSkill = "port:template:enhanced_avail_no_skill";
    public const string EnhancedAvailCannotNow = "port:template:enhanced_avail_cannot_now";
    public const string EnhancedAvailAutoRefused = "port:template:enhanced_avail_auto_refused";
    public const string EnhancedAvailNoHealCondition = "port:template:enhanced_avail_no_heal_condition";
    public const string EnhancedForecastOutOfReach = "port:template:enhanced_forecast_out_of_reach";
    public const string EnhancedForecastSwingNeedsFoeBeside = "port:template:enhanced_forecast_swing_needs_foe_beside";
    public const string EnhancedForecastTooWeakToSwing = "port:template:enhanced_forecast_too_weak_to_swing";
    public const string EnhancedForecastPackNote = "port:template:enhanced_forecast_pack_note";

    /// <summary>The Enhanced combat HUD's labels (TASK-972 phase 1, desktop band and phone docks).</summary>
    public const string HudPartyTitle = "port:template:enhanced_hud_party_title";
    public const string HudWatching = "port:template:enhanced_hud_watching";
    public const string HudFightLog = "port:template:enhanced_hud_fight_log";
    public const string HudRound = "port:template:enhanced_hud_round";
    public const string HudDown = "port:template:enhanced_hud_down";
    public const string HudInspected = "port:template:enhanced_hud_inspected";
    public const string HudUnknown = "port:template:enhanced_hud_unknown";
    public const string HudEndsTurn = "port:template:enhanced_hud_ends_turn";
    public const string HudEndsTurnShort = "port:template:enhanced_hud_ends_turn_short";
    public const string HudTurnOf = "port:template:enhanced_hud_turn_of";
    public const string HudTurnHint = "port:template:enhanced_hud_turn_hint";
    public const string HudCurrentOfMax = "port:template:enhanced_hud_current_of_max";
    public const string HudCurrentBase = "port:template:enhanced_hud_current_base";
    public const string HudWeaponLine = "port:template:enhanced_hud_weapon_line";
    public const string HudArmourLine = "port:template:enhanced_hud_armour_line";
    public const string HudChooseTarget = "port:template:enhanced_hud_choose_target";
    /// <summary>In place of the sentence above while something stands between the caster or shooter and the foe under the cursor (TASK-1347).</summary>
    public const string HudNoClearLine = "port:template:enhanced_hud_no_clear_line";
    public const string HudWalksThenThrusts = "port:template:enhanced_hud_walks_then_thrusts";
    public const string HudThrust = "port:template:enhanced_hud_thrust";
    public const string HudSwing = "port:template:enhanced_hud_swing";
    public const string HudMove = "port:template:enhanced_hud_move";
    public const string HudInspect = "port:template:enhanced_hud_inspect";
    public const string HudHit = "port:template:enhanced_hud_hit";
    public const string HudDamage = "port:template:enhanced_hud_damage";
    public const string HudCost = "port:template:enhanced_hud_cost";
    public const string HudWalk = "port:template:enhanced_hud_walk";
    public const string HudSwingHint = "port:template:enhanced_hud_swing_hint";
    /// <summary>The swing hint once the player moved the swing to <c>{key}</c> (TASK-1080).</summary>
    public const string HudSwingHintKey = "port:template:enhanced_hud_swing_hint_key";
    /// <summary>Under an Inspect forecast: what Inspect shows, and that a second right click does it.</summary>
    public const string HudInspectHint = "port:template:enhanced_hud_inspect_hint";
    /// <summary>The phone's Inspect forecast: what Inspect shows, and how to do it on a touch screen.</summary>
    public const string HudInspectHintTouch = "port:template:enhanced_hud_inspect_hint_touch";
    public const string HudFree = "port:template:enhanced_hud_free";
    public const string HudNone = "port:template:enhanced_hud_none";
    public const string HudStaminaCost = "port:template:enhanced_hud_stamina_cost";
    public const string HudStaminaCostShort = "port:template:enhanced_hud_stamina_cost_short";
    public const string HudSquares = "port:template:enhanced_hud_squares";
    public const string HudAboutPercent = "port:template:enhanced_hud_about_percent";
    public const string HudHitPercent = "port:template:enhanced_hud_hit_percent";
    public const string HudDamageRange = "port:template:enhanced_hud_damage_range";
    public const string HudDamageOpen = "port:template:enhanced_hud_damage_open";
    public const string HudAboutDamage = "port:template:enhanced_hud_about_damage";
    public const string HudRestGain = "port:template:enhanced_hud_rest_gain";
    public const string HudConfirm = "port:template:enhanced_hud_confirm";
    public const string HudConfirmEmpty = "port:template:enhanced_hud_confirm_empty";
    public const string HudAllies = "port:template:enhanced_hud_allies";
    public const string HudChip = "port:template:enhanced_hud_chip";
    public const string HudHoldToInspect = "port:template:enhanced_hud_hold_to_inspect";
    public const string HudNoConditions = "port:template:enhanced_hud_no_conditions";
    public const string HudStoneCast = "port:template:enhanced_hud_stone_cast";
    public const string HudStoneShoot = "port:template:enhanced_hud_stone_shoot";
    public const string HudStoneRetreat = "port:template:enhanced_hud_stone_retreat";
    public const string HudStoneDefend = "port:template:enhanced_hud_stone_defend";
    public const string HudStonePack = "port:template:enhanced_hud_stone_pack";
    public const string HudStoneRest = "port:template:enhanced_hud_stone_rest";
    public const string HudStoneAuto = "port:template:enhanced_hud_stone_auto";
    public const string HudStoneStop = "port:template:enhanced_hud_stone_stop";
    // A phone tile held: what it does, in touch words. The original's help records (DIAL_Z00, from
    // HelpRecordBase 0xFE) say "Left clicking on this button..."; these say the same with "Tap".
    public const string HudStoneHelpCast = "port:template:enhanced_hud_stone_help_cast";
    public const string HudStoneHelpShoot = "port:template:enhanced_hud_stone_help_shoot";
    public const string HudStoneHelpRetreat = "port:template:enhanced_hud_stone_help_retreat";
    public const string HudStoneHelpDefend = "port:template:enhanced_hud_stone_help_defend";
    public const string HudStoneHelpPack = "port:template:enhanced_hud_stone_help_pack";
    public const string HudStoneHelpRest = "port:template:enhanced_hud_stone_help_rest";
    public const string HudStoneHelpAuto = "port:template:enhanced_hud_stone_help_auto";
    public const string HudReset = "port:template:enhanced_hud_reset";
    /// <summary>The phone HUD's button that shows or hides the arena grid (the G key).</summary>
    public const string HudGrid = "port:template:enhanced_hud_grid";
    public const string HudHealthCost = "port:template:enhanced_hud_health_cost";
    public const string HudHealthCostShort = "port:template:enhanced_hud_health_cost_short";
    public const string HudJoin = "port:template:enhanced_hud_join";
    /// <summary>The desktop ledger's header over a forecast: the action and its target ("Inspect Brigand A").</summary>
    public const string HudForecastTitle = "port:template:enhanced_hud_forecast_title";
    public const string HudShortHealth = "port:template:enhanced_hud_short_health";
    public const string HudShortStamina = "port:template:enhanced_hud_short_stamina";
    public const string HudShortSpeed = "port:template:enhanced_hud_short_speed";
    public const string HudShortStrength = "port:template:enhanced_hud_short_strength";
    public const string HudShortMissile = "port:template:enhanced_hud_short_missile";
    public const string HudShortMelee = "port:template:enhanced_hud_short_melee";
    public const string HudShortCast = "port:template:enhanced_hud_short_cast";
    public const string HudShortDefense = "port:template:enhanced_hud_short_defense";

    /// <summary>The Enhanced fight log's lines: an action's verb with actor and target, and its result (TASK-972).</summary>
    public const string EnhancedLogThrust = "port:template:enhanced_log_thrust";
    public const string EnhancedLogSwing = "port:template:enhanced_log_swing";
    public const string EnhancedLogShoot = "port:template:enhanced_log_shoot";
    public const string EnhancedLogCast = "port:template:enhanced_log_cast";
    public const string EnhancedLogNoActor = "port:template:enhanced_log_no_actor";
    public const string EnhancedLogHit = "port:template:enhanced_log_hit";
    public const string EnhancedLogMiss = "port:template:enhanced_log_miss";
    public const string EnhancedLogAbsorbed = "port:template:enhanced_log_absorbed";
    public const string EnhancedLogCastsSpell = "port:template:enhanced_log_casts_spell";
    public const string EnhancedLogGain = "port:template:enhanced_log_gain";
    public const string EnhancedLogFoe = "port:template:enhanced_log_foe";
    public const string EnhancedLogDefends = "port:template:enhanced_log_defends";
    public const string EnhancedLogRests = "port:template:enhanced_log_rests";
    public const string EnhancedLogFalls = "port:template:enhanced_log_falls";

    /// <summary>The Enhanced cast screen's Cast and Back tablets, shown while a power is chosen, and the
    /// caster's two pools under their portrait.</summary>
    public const string EnhancedCastCast = "port:template:enhanced_cast_cast";
    public const string EnhancedCastBack = "port:template:enhanced_cast_back";
    public const string EnhancedCastHealth = "port:template:enhanced_cast_health";
    public const string EnhancedCastStamina = "port:template:enhanced_cast_stamina";

    /// <summary>The caster's two lines on one, under the portrait: <c>{health}</c> and <c>{stamina}</c> are those templates.</summary>
    public const string EnhancedCastPool = "port:template:enhanced_cast_pool";

    /// <summary>The Enhanced inventory's buttons and labels. The portrait labels name people; the bar's
    /// hint names the item under the mouse (the owner's call, TASK-1019 — it used to be that only
    /// examining an item named it).</summary>
    public const string EnhancedInvGiveTo = "port:template:enhanced_inv_give_to";
    public const string EnhancedInvBuyFor = "port:template:enhanced_inv_buy_for";
    public const string EnhancedInvHasIt = "port:template:enhanced_inv_has_it";
    public const string EnhancedInvGetAll = "port:template:enhanced_inv_get_all";
    public const string EnhancedInvShareAll = "port:template:enhanced_inv_share_all";

    /// <summary>An Enhanced caption whose choice waits for the next start (the font is bound at
    /// start): "<c>{text}</c> (restart)", as <see cref="LanguageChoicePendingKey"/>.</summary>
    public const string EnhancedPendingKey = "port:template:enhanced_pending";

    /// <summary>The Enhanced travel HUD's status line: "Day <c>{day}</c> · <c>{hour}</c>:<c>{minute}</c>", the minute two digits.</summary>
    public const string EnhancedStatusKey = "port:template:enhanced_status";

    /// <summary>
    /// An amount in prose (TASK-777): <c>{case}</c> is <c>sovereigns</c>, <c>royals</c> or <c>both</c>,
    /// <c>{s}</c> and <c>{r}</c> the counts, each a CLDR plural in the pack's own language. English
    /// is never formatted from it — the original's quirks ("0 sovereign") stay in MoneyFormatter —
    /// it is the translator's reference.
    /// </summary>
    public const string MoneyProse = "port:template:money_prose";

    /// <summary>Whether <paramref name="catalog"/> is English, whose grammar is the original's code.</summary>
    public static bool IsEnglish(UiStringCatalog catalog) =>
        string.IsNullOrEmpty(catalog.Locale) || catalog.Locale == "en" || catalog.Locale.StartsWith("en-", StringComparison.Ordinal);

    /// <summary><paramref name="pattern"/> — a translator's own MessageFormat text — filled in, in the
    /// ambient catalog's language; the text itself when it will not parse.</summary>
    public static string FormatPattern(string pattern, params (string Name, object Value)[] args) {
        var values = new Dictionary<string, object?>();
        foreach ((string name, object value) in args) {
            values[name] = value;
        }
        try {
            return Formatter.FormatMessage(pattern, values, Culture(UiStrings.Catalog.Locale));
        } catch (Exception) {
            return pattern;
        }
    }

    /// <summary>"<c>{using}</c>, <c>{state}</c>" — an item's status line when it is both in use and
    /// broken or repairable; the original's UI_showItem @0x5a778 strcat's the ", " (TASK-775).</summary>
    public const string ItemUsingAndState = "port:template:item_using_and_state";

    /// <summary>CHEAT CENTRAL's subtitle.</summary>
    public const string CheatCentralSubtitle = "port:template:cheat_central_subtitle";

    // The Enhanced camp screen's info panel (TASK-980): the rest rules in words, then one line per member
    // from CampOutlookRule. Every statement is the original's rule; the sources are in TASK-979 and TASK-980.
    public const string CampInfoPool = "port:template:enhanced_camp_info_pool";
    public const string CampInfoRate = "port:template:enhanced_camp_info_rate";
    public const string CampInfoConditions = "port:template:enhanced_camp_info_conditions";
    public const string CampInfoNearDeath = "port:template:enhanced_camp_info_near_death";
    public const string CampInfoModes = "port:template:enhanced_camp_info_modes";
    public const string CampOutlookFullyRested = "port:template:enhanced_camp_outlook_fully_rested";
    public const string CampOutlookNearDeath = "port:template:enhanced_camp_outlook_near_death";
    public const string CampOutlookLosesGround = "port:template:enhanced_camp_outlook_loses_ground";
    public const string CampOutlookNoGain = "port:template:enhanced_camp_outlook_no_gain";
    public const string CampOutlookBeyondCamp = "port:template:enhanced_camp_outlook_beyond_camp";
    public const string CampOutlookHealthFirst = "port:template:enhanced_camp_outlook_health_first";
    public const string CampOutlookStaminaNext = "port:template:enhanced_camp_outlook_stamina_next";

    // The Enhanced settings book (spec 2026-11-26-enhanced-settings-bookmarks).
    public const string SettingsPageGeneral = "port:template:settings_page_general";
    public const string SettingsPageDisplay = "port:template:settings_page_display";
    public const string SettingsPageGameplay = "port:template:settings_page_gameplay";
    public const string SettingsPageCombat = "port:template:settings_page_combat";
    public const string SettingsPageAudio = "port:template:settings_page_audio";
    public const string SettingsPageControls = "port:template:settings_page_controls";
    public const string SettingsPageGameFiles = "port:template:settings_page_game_files";
    public const string SettingsEnhanced = "port:template:settings_enhanced";
    public const string SettingsShadowsHeading = "port:template:settings_shadows_heading";
    public const string SettingsCombatSpeedHeading = "port:template:settings_combat_speed_heading";
    public const string SettingsMusicVolume = "port:template:settings_music_volume";
    public const string SettingsSoundVolume = "port:template:settings_sound_volume";
    public const string SettingsOk = "port:template:settings_ok";
    public const string SettingsKeepChanges = "port:template:settings_keep_changes";
    public const string SettingsYes = "port:template:settings_yes";
    public const string SettingsNo = "port:template:settings_no";
    public const string SettingsHintIdle = "port:template:settings_hint_idle";
    public const string SettingsHintIdleTouch = "port:template:settings_hint_idle_touch";
    public const string SettingsLanguageHeading = "port:template:settings_language_heading";
    public const string SettingsFullScreen = "port:template:settings_full_screen";
    public const string SettingsResolution = "port:template:settings_resolution";
    public const string HintFullScreen = "port:template:settings_hint_full_screen";
    public const string HintResolution = "port:template:settings_hint_resolution";
    public const string HintLanguage = "port:template:settings_hint_language";
    public const string HintEnhanced = "port:template:settings_hint_enhanced";
    public const string HintCheckUpdates = "port:template:settings_hint_check_updates";
    public const string HintFullScreenTravel = "port:template:settings_hint_full_screen_travel";
    public const string HintSky = "port:template:settings_hint_sky";
    public const string HintLighting = "port:template:settings_hint_lighting";
    public const string HintShadows = "port:template:settings_hint_shadows";
    public const string HintHealthRings = "port:template:settings_hint_health_rings";
    public const string HintBookFont = "port:template:settings_hint_book_font";
    public const string HintTurningPages = "port:template:settings_hint_turning_pages";
    public const string HintContinuousWalking = "port:template:settings_hint_continuous_walking";
    public const string HintInventory = "port:template:settings_hint_inventory";
    public const string HintCasting = "port:template:settings_hint_casting";
    public const string HintFogOfWar = "port:template:settings_hint_fog_of_war";
    public const string HintRestoreShopBuybackBug = "port:template:settings_hint_restore_shop_buyback_bug";
    public const string HintEnhancedCombat = "port:template:settings_hint_enhanced_combat";
    public const string HintCombatSpeed = "port:template:settings_hint_combat_speed";
    public const string HintMusicVolume = "port:template:settings_hint_music_volume";
    public const string HintSoundVolume = "port:template:settings_hint_sound_volume";
    public const string HintMouseLook = "port:template:settings_hint_mouse_look";
    public const string HintKeyList = "port:template:settings_hint_key_list";
    public const string HintGameFolder = "port:template:settings_hint_game_folder";
    public const string HintInstalledMods = "port:template:settings_hint_installed_mods";
    public const string HintDevOverrides = "port:template:settings_hint_dev_overrides";
    public const string HintDevFolder = "port:template:settings_hint_dev_folder";

    private static readonly (string Key, Func<UiStringCatalog, string> English)[] Templates = {
        (SettingsPageGeneral, _ => "General"),
        (SettingsPageDisplay, _ => "Display"),
        (SettingsPageGameplay, _ => "Gameplay"),
        (SettingsPageCombat, _ => "Combat"),
        (SettingsPageAudio, _ => "Audio"),
        (SettingsPageControls, _ => "Controls"),
        (SettingsPageGameFiles, _ => "Game Files"),
        (SettingsEnhanced, _ => "Enhanced"),
        (SettingsShadowsHeading, _ => "Shadows:"),
        (SettingsCombatSpeedHeading, _ => "Combat speed:"),
        (SettingsMusicVolume, _ => "Music volume:"),
        (SettingsSoundVolume, _ => "Sound volume:"),
        (SettingsOk, _ => "OK"),
        (SettingsKeepChanges, _ => "Keep your changes?"),
        (SettingsYes, _ => "Yes"),
        (SettingsNo, _ => "No"),
        (SettingsHintIdle, _ => "Point at a setting to see what it changes."),
        (SettingsHintIdleTouch, _ => "Tap a setting to see what it changes."),
        (SettingsLanguageHeading, _ => "Language:"),
        (SettingsFullScreen, _ => "Full screen"),
        (SettingsResolution, _ => "Resolution: {size}"),
        (HintFullScreen, _ => "The game fills your screen instead of a window."),
        (HintResolution, _ => "The size of the window, or how sharp the picture is in full screen. Changes with OK."),
        (HintLanguage, _ => "The language of the game's text. Takes effect at the next start."),
        (HintEnhanced, _ => "Switches every Enhanced feature on or off at once. Off is the original game."),
        (HintCheckUpdates, _ => "The main menu asks bakagain.org whether a newer BaK-Again is out."),
        (HintFullScreenTravel, _ => "Travel fills the whole window, the buttons and portraits laid over the view."),
        (HintSky, _ => "Sun, moons, stars and clouds in the sky, and distant hills fading into it."),
        (HintLighting, _ => "Sunlight and its colour on the world through the day. Brightness stays the original's."),
        (HintShadows, _ => "Shadows under people and things: none, soft blobs, or cast by the sun."),
        (HintHealthRings, _ => "Rings round the portraits show health and stamina. Needs full-screen travel."),
        (HintBookFont, _ => "A smooth book font for all text instead of the original's pixel font. Takes effect at the next start."),
        (HintTurningPages, _ => "Book pages turn with a curl."),
        (HintContinuousWalking, _ => "Holding forward or back glides the party instead of stepping, at the original's pace."),
        (HintInventory, _ => "The inventory fills the window, with examine and give made plain."),
        (HintCasting, _ => "The casting screen fills the window, its ring of spells set in stone."),
        (HintFogOfWar, _ => "The map shows only where you have been. Older saves always show the whole map."),
        (HintRestoreShopBuybackBug, _ => "As in the original, an item you sell stays on the shelf for good and can be bought again and again."),
        (HintEnhancedCombat, _ => "Fights keep the full-screen view and get the Enhanced combat buttons."),
        (HintCombatSpeed, _ => "How fast fights play. Normal matches the original in DOSBox at 15,000 cycles."),
        (HintMusicVolume, _ => "How loud the music plays. Switch it on or off in Preferences."),
        (HintSoundVolume, _ => "How loud the sound effects play. Switch them on or off in Preferences."),
        (HintMouseLook, _ => "Drag with the mouse or a finger to look around while travelling."),
        (HintKeyList, _ => "Click a key, then press the new one. Escape keeps the old key."),
        (HintGameFolder, _ => "Where your copy of the original game is. Takes effect at the next start."),
        (HintInstalledMods, _ => "Install, order and switch on mods."),
        (HintDevOverrides, _ => "Loads loose files from a folder over the game's own, for mod makers. Takes effect at the next start."),
        (HintDevFolder, _ => "The folder dev overrides are loaded from."),
        (AskedAbout, c => "{name}" + Literal(c.Get("base:uistring:dialog.asked_about_suffix"))),
        (QuarrelsRemaining, c => "{count} " + Literal(c.Get("base:uistring:combat.quarrels_remaining"))),
        (CurrentOfMax, c => "{current}" + Literal(c.Get("base:uistring:encamp.current_of_max_separator")) + "{max}"),
        // Port text with no EXE source: the English lives here, and a pack translates it by key.
        (PartyPickerCancel, _ => "Cancel"),
        (MoneyProse, _ => "{case, select, royals {{r, plural, one {# royal} other {# royals}}} "
            + "sovereigns {{s, plural, one {# sovereign} other {# sovereigns}}} "
            + "other {{s, plural, one {# sovereign} other {# sovereigns}} and {r, plural, one {# royal} other {# royals}}}}"),
        (LanguageChoiceKey, _ => "Language: {name}"),
        (LanguageChoicePendingKey, _ => "{name} (restart)"),
        (LanguageBetaKey, _ => "{name} (beta)"),
        (EnhancedButtonKey, _ => "Enhanced: {state}"),
        (EnhancedStateOn, _ => "On"),
        (EnhancedStateOff, _ => "Off"),
        (EnhancedFeatureFullScreen, _ => "Full-screen travel"),
        (EnhancedFeatureMouseLook, _ => "Mouse and touch look"),
        (EnhancedFeatureRings, _ => "Health rings"),
        (EnhancedFeatureBookFont, _ => "Book font"),
        (EnhancedFeaturePageTurn, _ => "Turning pages"),
        (EnhancedFeatureInventory, _ => "Inventory"),
        (EnhancedFeatureSky, _ => "Sky"),
        (EnhancedFeatureLighting, _ => "Lighting"),
        (EnhancedFeatureCasting, _ => "Casting"),
        (EnhancedFeatureContinuousMovement, _ => "Continuous walking"),
        (EnhancedFeatureCombat, _ => "Enhanced combat"),
        (EnhancedFeatureFogOfWar, _ => "Fog of war"),
        (EnhancedShadowsKey, _ => "Shadows: {state}"),
        (EnhancedShadowsBlobs, _ => "Blobs"),
        (EnhancedShadowsSun, _ => "Sun"),
        (EnhancedSettingsTitle, _ => "Enhanced"),
        (EnhancedFeaturesHeading, _ => "Features"),
        (EnhancedFoldersHeading, _ => "Game files and mods"),
        (EnhancedGameFolder, _ => "Game files"),
        (EnhancedMods, _ => "Dev overrides"),
        (EnhancedModsFolder, _ => "Dev overrides folder"),
        (EnhancedBrowse, _ => "Browse"),
        (EnhancedNotSet, _ => "not set"),
        (EnhancedBadGameFolder, _ => "That folder does not hold the game's files."),
        (EnhancedSave, _ => "Save"),
        (EnhancedCheckForUpdates, _ => "Check for updates"),
        (RestoreShopBuybackBug, _ => "Restore shop buyback bug"),
        (CombatSpeedKey, _ => "Combat speed: {state}"),
        (CombatSpeedSlow, _ => "Slow"),
        (CombatSpeedNormal, _ => "Normal"),
        (CombatSpeedFast, _ => "Fast"),
        (CombatSpeedUltra, _ => "Ultra"),
        (UpdateAvailable, _ => "Update {version} available. Click to download."),
        (ControlsTitle, _ => "Controls"),
        (ControlsRow, _ => "{action}: {key}"),
        (ControlsPressAKey, _ => "press a key (Escape: keep)"),
        (ControlsPressAButton, _ => "a button, or Delete"),
        (ControlsUnbound, _ => "none"),
        (ControlsReset, _ => "Reset to defaults"),
        (ControlsBack, _ => "Walk back"),
        (ControlsDone, _ => "Done"),
        (ControlsForward, _ => "Walk forward"),
        (ControlsTurnLeft, _ => "Turn left"),
        (ControlsTurnRight, _ => "Turn right"),
        (ControlsSwing, _ => "Swing"),
        (ControlsCombatOverlay, _ => "Combat grid"),
        (ControlsSecondKey, _ => "{action} (2nd key)"),
        (ControlsGroupWalk, _ => "Walking"),
        (ControlsGroupCombat, _ => "Combat"),
        (ControlsGroupMenus, _ => "Menus"),
        (ControlsGroupHotkeys, _ => "Hotkeys"),
        (ControlsSkipNote, _ => "Any other key skips a scene or turns a page."),
        (ControlsPanUp, _ => "Pan the view up"),
        (ControlsPanDown, _ => "Pan the view down"),
        (ControlsPanLeft, _ => "Pan the view left"),
        (ControlsPanRight, _ => "Pan the view right"),
        (ControlsActivate, _ => "Choose"),
        (ControlsCancel, _ => "Cancel"),
        (ControlsUp, _ => "Up"),
        (ControlsDown, _ => "Down"),
        (ControlsLeft, _ => "Left"),
        (ControlsRight, _ => "Right"),
        (ControlsNext, _ => "Next"),
        (ControlsPrevious, _ => "Previous"),
        (ControlsPageUp, _ => "Page up"),
        (ControlsPageDown, _ => "Page down"),
        (ControlsFirst, _ => "First"),
        (ControlsLast, _ => "Last"),
        (ControlsSelect, _ => "Click"),
        (ControlsInspect, _ => "Inspect"),
        (ControlsNorthUp, _ => "Map: north up"),
        (ControlsHotkey, _ => "Hotkey {letter}"),
        (ControlsSelectKey, _ => "Click (key)"),
        (ControlsInspectKey, _ => "Inspect (key)"),
        (ControlsShiftLeft, _ => "Shift (left)"),
        (ControlsShiftRight, _ => "Shift (right)"),
        (ControlsCtrl, _ => "Ctrl"),
        (ControlsGroupModifiers, _ => "Modifiers"),
        (ControlsGroupPadMenus, _ => "Gamepad: menus"),
        (ControlsGroupPadTravel, _ => "Gamepad: travel"),
        (ControlsWalkStick, _ => "Walk (stick)"),
        (ControlsPadInspect, _ => "Inspect"),
        (ControlsPadCursor, _ => "Pointer on/off"),
        (ControlsPadCamp, _ => "Camp"),
        (ControlsPadCast, _ => "Cast a spell"),
        (ControlsPadMap, _ => "Map"),
        (ControlsPadOptions, _ => "Options / skip"),
        (ControlsPadFirstPortrait, _ => "First portrait"),
        (ControlsPadThirdPortrait, _ => "Third portrait"),
        (EnhancedCancel, _ => "Cancel"),
        (ModsTitle, _ => "Mods"),
        (ModsInstalled, _ => "Installed mods"),
        (ModsRow, _ => "[{on}] {name} {version}"),
        (ModsUp, _ => "Up"),
        (ModsDown, _ => "Down"),
        (ModsUninstall, _ => "Uninstall"),
        (ModsUninstallConfirm, _ => "Uninstall? press again"),
        (ModsInstallFile, _ => "Install from file…"),
        (ModsInstallFailed, _ => "Could not install: {reason}"),
        (ModsInboxHint, _ => Literal("Put mod zips in the game's mods folder; they install at the next start.")),
        (ModsProblemMissingDependency, _ => "Needs {other}"),
        (ModsProblemDependencyVersion, _ => "Needs {other}, wrong version"),
        (ModsProblemConflict, _ => "Conflicts with {other}"),
        (ModsProblemGameVersion, _ => "Needs game {other}"),
        (ModsNone, _ => "No mods installed."),
        (ModsMissingTitle, _ => "This save was made with mods that are not active:"),
        (ModsMismatchTitle, _ => "This save was made with different versions of these mods:"),
        (ModsMissingLine, _ => "{name} {version}"),
        (ModsMajorLine, _ => "{name} {version} (installed: {installed})"),
        (ModsLoadAnyway, _ => "Load anyway"),
        (ModsCancel, _ => "Cancel"),
        (EnhancedCastHintPick, _ => "Point at a symbol to read it; click it to cast."),
        (EnhancedCastHintPickTouch, _ => "Touch a symbol to read it; lift your finger on it to choose it, then Cast."),
        (EnhancedCastHintPower, _ => "Point at a lit gem for the power, then click it or Cast. Back returns to the spells."),
        (EnhancedCastHintPowerTouch, _ => "Slide along the lit gems for the power, then Cast. Back, or a tap off the ring, returns to the spells."),
        (EnhancedCastPowerOf, _ => "of {max}"),
        (EnhancedCombatSeen, _ => "\u2212{count} seen"),
        (EnhancedAvailFoeAdjacent, _ => "foe beside {name}"),
        (EnhancedAvailNoQuarrels, _ => "no quarrels"),
        (EnhancedAvailNoCrossbow, _ => "no crossbow"),
        (EnhancedAvailNotACaster, _ => "not a spellcaster"),
        (EnhancedAvailHeroDown, _ => "{name} is down"),
        (EnhancedAvailRetreatForbidden, _ => "no retreat from this fight"),
        (EnhancedAvailTerrain, _ => "bad ground for {name}"),
        (EnhancedAvailNoSkill, _ => "{name} has no crossbow skill"),
        (EnhancedAvailCannotNow, _ => "{name} cannot now"),
        (EnhancedAvailAutoRefused, _ => "auto is refused here"),
        (EnhancedAvailNoHealCondition, _ => "no heal: {condition}"),
        (EnhancedForecastOutOfReach, _ => "out of reach"),
        (EnhancedForecastSwingNeedsFoeBeside, _ => "a swing needs a foe beside you"),
        (EnhancedForecastTooWeakToSwing, _ => "too weak to swing"),
        (EnhancedForecastPackNote, _ => "ends the turn unless the item needs a target"),
        (HudPartyTitle, _ => "The party"),
        (HudWatching, _ => "watching"),
        (HudFightLog, _ => "Fight log"),
        (HudRound, _ => "round {n}"),
        (HudDown, _ => "down"),
        (HudInspected, _ => "inspected"),
        (HudUnknown, _ => "?"),
        (HudEndsTurn, _ => "ends {name}''s turn"),
        (HudEndsTurnShort, _ => "ends turn"),
        (HudTurnOf, _ => "{name}''s turn"),
        (HudTurnHint, _ => "tap a foe or a square"),
        (HudCurrentOfMax, _ => "{current}/{max}"),
        (HudCurrentBase, _ => "{current} ({base})"),
        // The two base damages, labelled as the original's inspect labels them (UI_showItemStats @0x5a1da,
        // "%d+Strength" under Thrust and under Swing): "Dmg -7/3" read as a range. Short enough for the
        // desktop card's line; the hit chance is the forecast's. Written Strength-first with the sum
        // ("Str−7 = 5"), which the owner found clearer than "-7+Str" (2026-11-01); {thrust} and {swing}
        // carry their sign.
        (HudWeaponLine, _ => "Thrust Str{thrust} = {thrustTotal} · Swing Str{swing} = {swingTotal}"),
        (HudChooseTarget, _ => "{action}: choose a target"),
        (HudNoClearLine, _ => "{action}: no clear line to {target}"),
        // A Thrust that walks first says so (owner, 2026-10-29: "explain the move+attack combo").
        // A count, so a plural for the translator, as the other counted strings (HudSquares, MoneyProse).
        (HudWalksThenThrusts, _ => "{n, plural, one {Walks #, then thrusts} other {Walks #, then thrusts}}"),
        (HudArmourLine, _ => "Armour {n}"),
        (HudThrust, _ => "Thrust"),
        (HudSwing, _ => "Swing"),
        (HudMove, _ => "Move"),
        (HudInspect, _ => "Inspect"),
        (HudHit, _ => "Hit"),
        (HudDamage, _ => "Damage"),
        (HudCost, _ => "Cost"),
        (HudWalk, _ => "Walk"),
        // Under the desktop forecast: how to swing rather than thrust (owner, 2026-11-01: "no clear way").
        (HudSwingHint, _ => "Click to thrust \u00b7 Shift+click or middle-click to swing"),
        (HudSwingHintKey, _ => "Click to thrust \u00b7 {shift}+click or {key} to swing"),
        (HudInspectHint, _ => "Learn its Health, Stamina, skills and Defense. Right-click again to inspect."),
        (HudInspectHintTouch, _ => "Learn its Health, Stamina, skills and Defense. Tap Inspect to look."),
        (HudFree, _ => "free"),
        (HudNone, _ => "none"),
        (HudStaminaCost, _ => "{n} Stamina"),
        (HudStaminaCostShort, _ => "−{n} Stamina"),
        (HudSquares, _ => "{n, plural, one {# square} other {# squares}}"),
        (HudAboutPercent, _ => "about {n}%"),
        (HudHitPercent, _ => "{n}% to hit"),
        (HudDamageRange, _ => "{low}–{high}"),
        (HudDamageOpen, _ => "{low}+"),
        (HudAboutDamage, _ => "about {n}"),
        (HudRestGain, _ => "+{n}"),
        (HudConfirm, _ => "{action} ▶"),
        (HudConfirmEmpty, _ => "nothing chosen"),
        (HudAllies, _ => "{n, plural, one {+# ally} other {+# allies}}"),
        (HudChip, _ => "HP {health}/{max} · ST {stamina} · SPD {speed}"),
        (HudHoldToInspect, _ => "hold to inspect"),
        (HudNoConditions, _ => "No conditions"),
        (HudStoneCast, _ => "Cast"),
        (HudStoneShoot, _ => "Shoot"),
        (HudStoneRetreat, _ => "Retreat"),
        (HudStoneDefend, _ => "Defend"),
        (HudStonePack, _ => "Pack"),
        (HudStoneRest, _ => "Rest"),
        (HudStoneAuto, _ => "Auto"),
        // The Auto stone while auto-resolve runs: pressing it again takes control back.
        (HudStoneStop, _ => "Stop"),
        (HudStoneHelpCast, _ => "Tap to let the current character cast a magic spell."),
        (HudStoneHelpShoot, _ => "Tap to let the current character fire a crossbow."),
        (HudStoneHelpRetreat, _ => "Tap and the whole party attempts a strategic retreat."),
        (HudStoneHelpDefend, _ => "Tap and the current character defends for one turn."),
        (HudStoneHelpPack, _ => "Tap to open the current character's inventory."),
        (HudStoneHelpRest, _ => "Tap and the current character rests for one round."),
        (HudStoneHelpAuto, _ => "Tap and the party fights on its own; tap again to take control back."),
        (HudReset, _ => "Reset view"),
        (HudGrid, _ => "Grid"),
        (HudHealthCost, _ => "{n} Health"),
        (HudHealthCostShort, _ => "−{n} Health"),
        (HudJoin, _ => "{a} · {b}"),
        (HudForecastTitle, _ => "{action} {target}"),
        (HudShortHealth, _ => "HP"),
        (HudShortStamina, _ => "ST"),
        (HudShortSpeed, _ => "SPD"),
        (HudShortStrength, _ => "STR"),
        (HudShortMissile, _ => "MIS"),
        (HudShortMelee, _ => "MEL"),
        (HudShortCast, _ => "CST"),
        (HudShortDefense, _ => "DEF"),
        (EnhancedLogThrust, _ => "{actor} thrusts at {target}: {result}"),
        (EnhancedLogSwing, _ => "{actor} swings at {target}: {result}"),
        (EnhancedLogShoot, _ => "{actor} shoots {target}: {result}"),
        (EnhancedLogCast, _ => "{actor} casts at {target}: {result}"),
        (EnhancedLogNoActor, _ => "{target}: {result}"),
        (EnhancedLogHit, _ => "hit {count}"),
        (EnhancedLogMiss, _ => "miss"),
        (EnhancedLogAbsorbed, _ => "absorbed"),
        (EnhancedLogCastsSpell, _ => "{actor} casts {spell}"),
        (EnhancedLogGain, _ => "{target} gains {count}"),
        (EnhancedLogFoe, _ => "{creature} {letter}"),
        (EnhancedLogDefends, _ => "{actor} defends"),
        (EnhancedLogRests, _ => "{actor} rests"),
        (EnhancedLogFalls, _ => "{target} falls!"),
        (EnhancedCastCast, _ => "Cast"),
        (EnhancedCastBack, _ => "Back"),
        (EnhancedCastHealth, _ => "Health {current}/{max}"),
        (EnhancedCastStamina, _ => "Stamina {current}/{max}"),
        (EnhancedCastPool, _ => "{health} · {stamina}"),
        (EnhancedInvGiveTo, _ => "Give to {name}"),
        (EnhancedInvBuyFor, _ => "Buy for {name}"),
        (EnhancedInvHasIt, _ => "Has it"),
        (EnhancedInvGetAll, _ => "Get all"),
        (EnhancedInvShareAll, _ => "Share all"),
        (EnhancedPendingKey, _ => "{text} (restart)"),
        (EnhancedStatusKey, _ => "Day {day} · {hour}:{minute}"),
        (PercentKey, _ => EnglishPercent),
        (TouchMove, _ => "Move"),
        (TouchCast, _ => "Cast"),
        (TouchCastHere, _ => "Cast here"),
        (VersionBannerKey, _ => "Version {version}"),
        (BuildInfoKey, _ => "BaK-Again {version}   Log: {log}"),
        (BootLoading, _ => Literal("Loading Betrayal at Krondor... please wait.")),
        (BootStepOf, _ => "STEP {n} OF 3"),
        (BootFrom, _ => "from “{name}”"),
        (BootFromFiles, _ => Literal("from the selected files")),
        (BootWelcomeTitle, _ => Literal("Welcome to BaK-Again")),
        (BootWelcomeBody, _ => Literal("BaK-Again plays Betrayal at Krondor with the files from your own copy of the game. Point it at them once and you're ready.")),
        (BootNoGame, _ => Literal("Don't own the game? It's cheap on GOG.")),
        (BootFindFiles, _ => Literal("Find my game files")),
        (BootWhereLink, _ => Literal("Where do I get them?")),
        (BootBuyLink, _ => Literal("Buy on GOG")),
        (BootStuckLink, _ => Literal("Still stuck?")),
        (BootChooseFolderTitle, _ => Literal("Choose your game folder")),
        (BootChooseFolderBodyAndroid, _ => Literal("The game folder holds KRONDOR.001, FRP.SX and STARTUP.GAM. Choose the folder with those three files, then tap Use this folder and Allow.")),
        (BootChooseFolderBodyShortAndroid, _ => Literal("Choose the folder with KRONDOR.001, FRP.SX and STARTUP.GAM.")),
        (BootDownloadNote, _ => Literal("Android won't let an app use the Download folder itself, so put the files in a folder of their own, for example Download/BaK.")),
        (BootChooseFolder, _ => Literal("Choose folder")),
        (BootPickOtherAndroid, _ => Literal("Pick files, a .zip or the GOG installer")),
        (BootPhoneHelpLink, _ => Literal("Get them on my phone")),
        (BootFoundTitle, _ => Literal("Found your game")),
        (BootFoundBody, _ => Literal("Betrayal at Krondor from GOG is installed on this PC.")),
        (BootUseThis, _ => Literal("Use this")),
        (BootChooseAnother, _ => Literal("Choose something else")),
        (BootChooseFolderBodyDesktop, _ => Literal("Choose the folder with your game files, a .zip, or the GOG installer.")),
        (BootCaseNote, _ => Literal("Upper or lower case doesn't matter.")),
        (BootBrowse, _ => Literal("Browse…")),
        (BootMissing, _ => "{file} is missing."),
        (BootMissingHint, _ => Literal("It sits in the same folder as KRONDOR.001 in your game. Copy it over too, then choose again.")),
        (BootFoundCount, _ => "Found {found} of 3."),
        (BootDamaged, _ => "{file}" + Literal(" is cut short. Copy it again; if that doesn't help, your copy is damaged: reinstall or download the game again from GOG.")),
        (BootEmpty, _ => "{file} is empty. Copy it again."),
        (BootDamagedInPlace, _ => "{file} is cut short: your copy is damaged. Reinstall or download the game again from GOG."),
        (BootOkCount, _ => "{ok, plural, one {# of 3 is OK.} other {# of 3 are OK.}}"),
        (BootNotAZip, _ => Literal("BaK-Again reads .zip files only. Unzip it first, then choose the folder.")),
        (BootCopyErrorFound, _ => Literal("Couldn't copy the files from that zip or installer. Use this, or choose something else.")),
        (BootInstallerUnreadable, _ => Literal("This is the installer, not the game files. Install it first, then choose the folder it installed to.")),
        (BootInstallerUnreadableAndroid, _ => Literal("This version of the installer can't be read yet. Tap Still stuck? and ask on the forum, or install the game on a PC and copy its three files.")),
        (BootNothingHere, _ => Literal("No game files here.")),
        (BootCopyFailed, _ => Literal("Couldn't copy the files: the phone needs about ") + "{mb} MB free."),
        (BootCopyFailedDesktop, _ => Literal("Couldn't copy the files: this computer needs about ") + "{mb} MB free."),
        (BootCopyFailedFound, _ => Literal("Couldn't copy the files: this computer needs about ") + "{mb} MB free. " + Literal("Use this, or choose something else.")),
        (BootFolder, _ => "Folder: {path}"),
        (BootZipDamaged, _ => Literal("This zip file is damaged. Download it again.")),
        (BootZipTooLarge, _ => Literal("This zip is too big to search. Unzip it and choose the folder with KRONDOR.001 in it.")),
        (BootFoundBodyOther, _ => Literal("Betrayal at Krondor is installed on this computer.")),
        (BootPermission, _ => Literal("The app isn't allowed to read that place. Choose it again and allow access, or use the other way to pick your files.")),
        (BootCopying, _ => Literal("Copying the files…")),
        (BootCopyError, _ => Literal("Couldn't copy the files. Choose them again; if it keeps failing, copy them to the phone first.")),
        (BootCopyErrorDesktop, _ => Literal("Couldn't copy the files. Choose them again.")),
        (BootNoFolderPicker, _ => Literal("This phone has no folder picker. Try “Pick files, a .zip or the GOG installer” instead.")),
        (BootNoFilePicker, _ => Literal("This phone has no file picker. Try Choose folder instead.")),
        (BootChooseAgain, _ => Literal("Choose again")),
        (BootAllSet, _ => Literal("All set")),
        (BootCopiedNote, _ => Literal("The files are copied into the app, so you can delete the originals if you like.")),
        (BootPlay, _ => Literal("Play")),
        (BootBack, _ => Literal("‹ Back")),
        (BootHelpTitleAndroid, _ => Literal("How do I get them on my phone?")),
        (BootHelpTitleDesktop, _ => Literal("Where do I get them?")),
        (BootHelpBodyAndroid, _ => Literal("1. With a USB cable\nConnect the phone to your PC. On the phone, swipe down from the top and tap the USB notification, then choose “File transfer”. On the PC, make a folder named BaK inside the phone's Download folder and copy KRONDOR.001, FRP.SX and STARTUP.GAM into it. On the PC they are in:\nC:\\GOG Games\\Betrayal at Krondor\n(or wherever you installed the game)\nThen tap Choose folder, Download, BaK.\n\n2. With Google Drive, Dropbox or OneDrive\nUpload the three files, or a .zip with them, to your drive. Then tap “Pick files, a .zip or the GOG installer” and choose them from the drive.\n\n3. With a USB stick or SD card\nCopy the three files into a folder on it and plug it into the phone (many phones need a small USB adapter for a stick, and an SD card needs a card slot). Then tap Choose folder and pick that folder.\n\n4. Have the GOG installer? Use it directly\nOn a PC, download the Windows installer (setup_betrayal_at_krondor….exe) from your GOG library and put it on the phone as in 1 or 2. Then tap “Pick files, a .zip or the GOG installer” and choose it. No need to install the game first.")),
        (BootHelpBodyWindows, _ => Literal("BaK-Again needs three files from your own copy of Betrayal at Krondor: KRONDOR.001, FRP.SX and STARTUP.GAM.\n\nIf you bought it on GOG, pick the installer itself, or the folder GOG installed the game to. By default that is C:\\GOG Games\\Betrayal at Krondor.\n\nIf you have the CD or an old DOS install, pick the folder you installed the game to, the one with KRONDOR.001 in it.")),
        (BootHelpBodyLinux, _ => Literal("BaK-Again needs three files from your own copy of Betrayal at Krondor: KRONDOR.001, FRP.SX and STARTUP.GAM. Upper or lower case doesn't matter.\n\nIf you bought it on GOG, pick the installer itself (no Wine needed), or the folder GOG installed the game to. With Heroic it is usually ~/Games/Heroic/Betrayal at Krondor.\n\nIf you have the CD or an old DOS install, pick the folder you installed the game to, the one with KRONDOR.001 in it.")),
        (BootMoreHelpWeb, _ => Literal("More help with pictures on bakagain.org")),
        (BootStuckTitle, _ => Literal("Still stuck?")),
        (BootStuckBody, _ => Literal("Ask on the forum. People there have set it up on the same kind of device. A log helps them see what went wrong.")),
        (BootAskForum, _ => Literal("Ask on the forum")),
        (BootShareLog, _ => Literal("Share log")),
        (BootOpenLogFolder, _ => Literal("Open log folder")),
        (BootCopied, _ => Literal("Copied")),
        (BootVersionCopyAndroid, _ => Literal("Tap the version to copy it.")),
        (BootVersionCopy, _ => Literal("Click the version to copy it.")),
        (BootVersion, _ => "BaK-Again {version}"),
        (BootExtracting, _ => "Extracting… {percent}%"),
        (BootInstallerDamaged, _ => Literal("This installer file is damaged. Download it again from your GOG library.")),
        (Farewell, _ => "GoodBye"),
        (Ok, _ => "OK"),
        (QuantityGive, c => Literal(c.Get("base:uistring:quantity.give_prefix")) + "{n}{max, select, yes {"
            + Literal(c.Get("base:uistring:quantity.all_suffix")) + "} other {}}"),
        (CheatCentralSubtitle, _ => Literal("Enjoy with caution...")),
        (CampInfoPool, _ => "Health and stamina are one pool. Rest fills health first, then stamina."),
        (CampInfoRate, _ => "Camping heals about a point an hour, and only up to four fifths of the pool. An inn heals fully."),
        (CampInfoConditions, _ => "Healing speeds camping up. Sickness, plague, poison and hunger slow it down, or drain the pool instead."),
        (CampInfoNearDeath, _ => "Someone near death barely recovers until it wears off, a little each day."),
        (CampInfoModes, _ => "A stone on the dial rests until that hour. Camp until Healed stops once everyone is at four fifths."),
        (CampOutlookFullyRested, _ => "{name} is fully rested."),
        (CampOutlookNearDeath, _ => "{name} is near death and will barely recover for now."),
        (CampOutlookLosesGround, _ => "{name} loses ground while resting until cured."),
        (CampOutlookNoGain, _ => "{name} won''t recover by resting until cured."),
        (CampOutlookBeyondCamp, _ => "Camping can''t help {name} further. An inn can."),
        (CampOutlookHealthFirst, _ => "{name}''s health comes back first, then stamina."),
        (CampOutlookStaminaNext, _ => "{name}''s stamina is coming back."),
        (ItemUsingAndState, _ => "{using}, {state}"),
    };

    /// <summary>Whether a catalog key is one of these templates (its text is MessageFormat, not plain).</summary>
    public static bool IsTemplate(string key) => key.StartsWith("port:template:", StringComparison.Ordinal);

    private static readonly MessageFormatter Formatter = new MessageFormatter(true, CultureInfo.InvariantCulture, null);

    /// <summary>The templates' English, composed from <paramref name="exe"/>'s pieces.</summary>
    public static IEnumerable<KeyValuePair<string, string>> EnglishFor(UiStringCatalog exe) {
        foreach ((string key, Func<UiStringCatalog, string> english) in Templates) {
            yield return new KeyValuePair<string, string>(key, english(exe));
        }
    }

    /// <summary><paramref name="key"/>'s template from the ambient catalog, filled in.</summary>
    public static string Format(string key, params (string Name, object Value)[] args) =>
        Format(UiStrings.Catalog, key, args);

    /// <summary><paramref name="key"/>'s template from <paramref name="catalog"/>, filled in.</summary>
    /// <remarks>A catalog without the template (a bare mod catalog) composes it from its own
    /// pieces; a template that will not parse shows as its raw text rather than throwing.</remarks>
    public static string Format(UiStringCatalog catalog, string key, params (string Name, object Value)[] args) {
        if (!catalog.TryGet(key, out string template) || string.IsNullOrEmpty(template)) {
            template = Array.Find(Templates, t => t.Key == key).English?.Invoke(catalog) ?? string.Empty;
        }
        var values = new Dictionary<string, object?>();
        foreach ((string name, object value) in args) {
            values[name] = value;
        }
        try {
            return Formatter.FormatMessage(template, values, Culture(catalog.Locale));
        } catch (Exception) {
            return template;
        }
    }

    /// <summary>Text as a MessageFormat literal: apostrophes doubled, braces quoted.</summary>
    private static string Literal(string text) =>
        text.Replace("'", "''").Replace("{", "'{'").Replace("}", "'}'");

    private static CultureInfo Culture(string locale) {
        try {
            // gettext writes pt_BR, .NET knows pt-BR.
            return CultureInfo.GetCultureInfo(string.IsNullOrEmpty(locale) ? "en" : locale.Replace('_', '-'));
        } catch (CultureNotFoundException) {
            return CultureInfo.InvariantCulture;
        }
    }
}
