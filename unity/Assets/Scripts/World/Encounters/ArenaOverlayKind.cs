namespace BakAgain.World.Encounters {
    /// <summary>
    /// What one line of the arena overlay is, since the three are drawn by the same component but
    /// mean different things to the player.
    /// </summary>
    public enum ArenaOverlayKind {
        /// <summary>A cell boundary of the 8x13 tactical grid — <c>drawCombatGridOutline</c>.</summary>
        Grid = 0,

        /// <summary>A crystal chain link — <c>crystalChain_drawLinks</c>. Shares the grid's flag.</summary>
        Link = 1,

        /// <summary>
        /// An edge of the ring under the acting combatant. <b>Not behind the G toggle</b>: it is the
        /// only thing on screen that says where the character whose turn it is stands.
        /// </summary>
        ActingCell = 2,

        /// <summary>
        /// An edge of the ring under the enemy the cursor is on, while a click would attack them.
        /// </summary>
        /// <remarks>
        /// <b>The original draws it yellow while the acting cell stays green</b>, and it comes up at
        /// the same moment the Thrust/Swing prompt replaces the stat panel — so the outline and the
        /// prompt are one signal, not two. Ours is raised from the same predicate that prints the
        /// melee preview for exactly that reason (TASK-586).
        ///
        /// <para>Not behind the G toggle either: it answers "will this click hit", which a player
        /// needs whether or not they have asked for the grid.</para>
        /// </remarks>
        TargetCell = 3,

        /// <summary>
        /// The cursor on a cell the acting combatant can walk to — the original's COMBAT.TBL marker
        /// kind 1 (pen 226), chosen by <c>CombatGrid_IsCellFlagged</c> (combat_arena_resolve_menu_action @0x626ca).
        /// </summary>
        MoveCell = 4,

        /// <summary>
        /// A cell the touch aids' cursor or selection is on that is neither a target nor movable. The
        /// original's own "none" marker (kind 0xffff) is drawn for the mouse cursor too; here it is
        /// only shown for touch, where there is no cursor to say which cell is meant.
        /// </summary>
        NoneCell = 5,

        /// <summary>
        /// The cursor on a target an armed spell or shot would take — the original's COMBAT.TBL marker
        /// kind 4 (pen 208, cyan). It is the turn loop's <c>stateA</c> 4 (cast, shoot and item use,
        /// the original's combat_arena_show_message_by_id @0x61f79), kept only while <c>combat_arena_disp_spell_action</c> accepts the cell
        /// and turned to the empty marker (-1) when it does not (combat_arena_disp_spell_action @0x62360) — TASK-929.
        /// </summary>
        AimCell = 6,

        /// <summary>
        /// The cursor while a cell is being picked rather than aimed at -- the original's COMBAT.TBL
        /// marker kind 3 (pen 175, near-white): Inspect armed, on every cell of the grid (stateA 3,
        /// The original's combat_arena_show_message_by_id @0x61f79, never refused by combat_arena_disp_spell_action), and the summon /
        /// decoy tile pick on an in-range unblocked cell (combat_pick_summon_tile, @0x6758f).
        /// TASK-931.
        /// </summary>
        PickCell = 7,

        // The enhanced combat board's marks (TASK-972), drawn by ArenaBoardMarks, redrawn from the model.

        /// <summary>A cell the acting hero can walk to, filled.</summary>
        ReachFill = 8,

        /// <summary>A foe a Thrust would reach.</summary>
        ThrustMark = 9,

        /// <summary>A foe a Swing would reach (straight-side neighbours only).</summary>
        SwingMark = 10,

        /// <summary>The forecast walk, a dotted line through the cells.</summary>
        Path = 11,

        /// <summary>The foe under the cursor.</summary>
        Target = 12,

        /// <summary>The cell of whoever is acting.</summary>
        Actor = 13,

        /// <summary>Where the forecast walk ends: a Move's stop, or the side a Thrust walks to first.</summary>
        WalkEnd = 14,
    }
}
