namespace GameData.Resources.Combat;

/// <summary>
/// What the player's click does on the combat field — the action arms of
/// <c>combat_arena_resolve_menu_action</c> (ovr168 @0x626ca).
///
/// <para>Distinct from <see cref="CombatAi"/>, which decides a monster's turn, and from
/// <see cref="CombatFormulas"/>, which resolves whatever is chosen. This is the layer between them:
/// which action a click selects, and the gates it has to pass first.</para>
/// </summary>
public static class CombatActionDispatch {
    /// <summary>The melee attacks, which are on different mouse buttons.</summary>
    public enum MeleeAttack {
        /// <summary>Neither — the click did not select an attack.</summary>
        None,

        /// <summary>Left button.</summary>
        Thrust,

        /// <summary>Right button.</summary>
        Swing,
    }

    /// <summary>Mouse button code for a thrust.</summary>
    public const int LeftButton = 1;

    /// <summary>Mouse button code for a swing.</summary>
    public const int RightButton = 2;

    /// <summary>
    /// Which melee attack a click on an enemy selects.
    /// </summary>
    /// <remarks>
    /// <b>The two melee attacks are on the two mouse buttons</b> — left thrusts, right swings — and
    /// nothing on screen says so. A port offering a single "attack" verb loses half the melee
    /// system, and the two are not interchangeable: they have different reach rules, different
    /// stamina requirements and different weapon wear (see
    /// <see cref="CombatFormulas.WeaponWearOnSwing"/> against
    /// <see cref="CombatFormulas.WeaponWearOnThrust"/>).
    /// </remarks>
    public static MeleeAttack AttackFor(int mouseButton) {
        switch (mouseButton) {
            case LeftButton: return MeleeAttack.Thrust;
            case RightButton: return MeleeAttack.Swing;
            default: return MeleeAttack.None;
        }
    }

    /// <summary>
    /// The weapon's accuracy field this attack rolls against.
    /// </summary>
    /// <param name="swingAccuracy"><c>swingAccuracy_armorMod</c> —
    /// <c>ObjectInfo.SwingAccuracy_ArmorMod_BowAccuracy</c>.</param>
    /// <param name="thrustAccuracy"><c>thrustAccuracy</c> — <c>ObjectInfo.ThrustAccuracy</c>.</param>
    /// <remarks>
    /// <b>The fields pair EXACTLY as their names say, and a note here used to claim otherwise.</b>
    /// The swing (<c>resolveSwingAttack</c>, @0x5fc69) rolls
    /// <c>swingAccuracy_armorMod</c> and does <c>swingBase_</c>; the thrust
    /// (<c>resolveThrustAttack</c>, @0x5ff37) rolls <c>thrustAccuracy</c>
    /// and does <c>thrustBase_</c>. Nothing is crossed.
    ///
    /// <para><b>The reason a crossed reading was believable is that THE TWO OLD FUNCTION NAMES ARE
    /// SWAPPED.</b> <c>resolve_melee_swing</c> is the THRUST — it is the left-click arm, it
    /// approaches first, and it reads the thrust fields. <c>melee_attack</c>, whose name says
    /// nothing, is the SWING. Take the to-hit from one body and the damage from the other and you
    /// get a hybrid attack that does not exist, which is what our port did until 2026-08-31.</para>
    ///
    /// <para>The shipped HUD panel corroborates it independently:
    /// <c>combat_arena_hud_melee_panel</c> prints the thrust column from <c>thrustBase_</c> and
    /// <c>thrustAccuracy</c>, and the swing column from <c>swingBase_</c> and
    /// <c>swingAccuracy_armorMod</c>.</para>
    /// </remarks>
    public static int AccuracyOf(MeleeAttack attack, int swingAccuracy, int thrustAccuracy) =>
        attack == MeleeAttack.Thrust ? thrustAccuracy : swingAccuracy;

    /// <summary>
    /// Whether this attack charges the attacker a point of its own pool.
    /// </summary>
    /// <remarks>
    /// <b>Only the swing is billed.</b> <c>applyDamageToActor(attacker, 1, 0, 0, 0, 1)</c>
    /// appears exactly once in the original game —, inside the SWING
    /// (<c>resolveSwingAttack</c>). The thrust
    /// (<c>resolveThrustAttack</c>) never touches the attacker, and the same
    /// asymmetry shows in the callers: the swing arm is gated on
    /// <c>GetAttributeFromActor(attacker, 0x10, 4) &gt; 1</c> at the call site (combat_arena_resolve_menu_action @0x626ca) while the
    /// thrust arm has no such test, and the AI falls back to the thrust
    /// (<c>combatenc_ai_attempt_melee</c> @0x64324) precisely when it cannot afford or land the swing.
    ///
    /// <para>Read the routines rather than their names — the two old names are swapped, as
    /// <see cref="AccuracyOf"/> records at length. Billing both is what a single melee path does,
    /// and it makes every thrust cost a point it should not.</para>
    /// </remarks>
    public static bool BillsTheAttacker(MeleeAttack attack) => attack == MeleeAttack.Swing;

    /// <summary>
    /// The weapon's damage base this attack adds.
    /// </summary>
    /// <remarks>
    /// <c>CalculateMeleeAttackDamage(weapon, attacker, defender, attack_type)</c> reads
    /// <c>thrustBase_</c> for <c>attack_type == 1</c> and <c>swingBase_</c> for 0; the thrust
    /// arm passes 1 and the swing arm passes 0. See <see cref="AccuracyOf"/> for why that is easy to
    /// pair up wrongly.
    /// </remarks>
    public static int DamageBaseOf(MeleeAttack attack, int swingBase, int thrustBase) =>
        attack == MeleeAttack.Thrust ? thrustBase : swingBase;

    /// <summary>
    /// How hard this attack wears the attacker's weapon.
    /// </summary>
    /// <remarks>
    /// <c>ApplyItemDegradation(attacker, 1, 0x100)</c> in the swing against <c>0x80</c> in
    /// the thrust — <b>the heavier attack is twice as hard on the weapon</b>, which is the other
    /// half of the trade the stamina gate makes.
    /// </remarks>
    public static int WearSeverityOf(MeleeAttack attack) =>
        attack == MeleeAttack.Thrust
            ? CombatFormulas.WeaponWearOnThrust
            : CombatFormulas.WeaponWearOnSwing;

    /// <summary>
    /// The combined pool a <b>swing</b> requires, above which it may be made.
    /// </summary>
    /// <remarks>
    /// Strictly greater than one. The thrust has no such test, so an exhausted character can still
    /// thrust but not swing — the heavier attack is the one that runs out first.
    /// resolveSwingAttack @0x5fc69 returns there (0x5fcbc) without a bill, a roll or a swing to see.
    /// </remarks>
    public const int SwingMinimumPool = 1;

    /// <summary>Whether the attacker has the reserves for this attack.</summary>
    public static bool HasReservesFor(MeleeAttack attack, int healthStaminaPool) =>
        attack != MeleeAttack.Swing || healthStaminaPool > SwingMinimumPool;

    /// <summary>
    /// <b>An attack is refused beyond the mover's remaining allowance.</b>
    /// </summary>
    /// <remarks>
    /// Both melee arms sit behind a test of the cursor distance against the same movement-allowance
    /// value the move action uses, so reach and movement are the same budget: you cannot strike
    /// something you could not have walked to.
    /// </remarks>
    public static bool WithinReach(int cursorDistance, int movementAllowance) =>
        cursorDistance <= movementAllowance;

    /// <summary>
    /// <b>A thrust is abandoned if the approach leaves the attacker unable to act.</b>
    /// </summary>
    /// <remarks>
    /// After the approach the arm re-tests the attacker's own cannot-act bit and gives up if it is
    /// now set — walking into a hazard on the way in costs the attack. The swing has no equivalent
    /// because it never moves.
    /// </remarks>
    public static bool ThrustSurvivesTheApproach(bool attackerIncapacitatedAfterApproach) =>
        !attackerIncapacitatedAfterApproach;

    /// <summary>
    /// The combat menu's action ids, <b>in menu order</b>.
    /// </summary>
    /// <remarks>
    /// <b>The ids are not contiguous and the help records are.</b> The dispatcher's first eight
    /// branches — commands 0..7, the ones stored on the actor as <c>menuSelectedItem</c> — come from
    /// ids <c>2, 3, 4, 5, 6, 8, 9, 7</c>: the run skips 7 and returns to it last, so command 6 is
    /// id 9 and command 7 is id 7. The remaining ids are menu controls rather than actor commands
    /// (50 flips the menu page).
    ///
    /// <para>Meanwhile the help records run <c>0xFE</c> upwards with no gaps across all sixteen. So
    /// <b>help is addressed by menu POSITION, never by arithmetic on the action id</b> — anything
    /// derived from the id lands on the wrong record from the sixth entry onwards. Verified branch
    /// by branch against <c>combat_arena_show_message_by_id</c>.</para>
    /// </remarks>
    public static readonly int[] MenuActionIds =
        { 2, 3, 4, 5, 6, 8, 9, 7, 50, 19, 31, 46, 32, 47, 30, 33 };

    /// <summary>First help record, for menu position 0.</summary>
    public const int HelpRecordBase = 0xFE;

    /// <summary>Menu position of an action id, or -1 if it is not a menu action.</summary>
    public static int MenuPositionOf(int actionId) {
        for (var i = 0; i < MenuActionIds.Length; i++) {
            if (MenuActionIds[i] == actionId) {
                return i;
            }
        }
        return -1;
    }

    /// <summary>
    /// The help record a right-click on this action plays, or -1 for an id with no menu position.
    /// </summary>
    public static int HelpRecordFor(int actionId) {
        int position = MenuPositionOf(actionId);
        return position < 0 ? -1 : HelpRecordBase + position;
    }

    /// <summary>
    /// <b>A right-click previews and changes nothing; a left-click only STORES the choice.</b>
    /// </summary>
    /// <remarks>
    /// Every command branch has the same two sides: right-click (<c>menu_getButtonClicked() == 2</c>)
    /// plays the help record and returns, and left-click writes <c>menuSelectedItem</c> and returns.
    /// The choice is acted on after the dispatcher, not inside it — so a port that performs the
    /// action in the click handler runs it a step too early.
    /// <para><b>Deliberately callerless.</b> The port resolves a HUD command in HotspotService's command handler; no step between storing the choice and acting on it is modelled.</para>
    /// </remarks>
    public static bool LeftClickOnlyRecordsTheChoice => true;

    /// <summary>
    /// <b>Corrected 2026-09-14: this is the Inspect arm, and it does NOT hand the turn to anyone.</b>
    /// </summary>
    /// <remarks>
    /// The only call of <c>combat_arena_switch_active_actor?</c> is menu state 3 (combat_arena_resolve_menu_action @0x626ca), and it
    /// fires only when the clicked combatant passes <c>IsActorInActorTable</c>: it clears the
    /// current actor's ready bit and animates the clicked combatant's stat rolls. The routine itself
    /// (combat_arena_switch_active_actor? @0x61500) never assigns the current actor. This remark used to say that clicking a party
    /// member passes control — there is no such arm.
    ///
    /// <para><b>Deliberately callerless.</b> HotspotService.ResolveInspectClick clears Ready and shows
    /// the CombatAssessment reveal (TASK-241), which is this rule.</para>
    /// </remarks>
    public static bool SwitchingActorSpendsTheCurrentTurn => true;

    // ---------------------------------------------------------------- round and turn transitions
    // combatenc_begin_round_reset_flags @0x640ff, combat_arena_advance_turn? @0x6141c.

    /// <summary>
    /// What a new round does to every combatant.
    /// </summary>
    /// <remarks>
    /// Three things per actor, and only three: <see cref="CombatantFlags.Ready"/> is set,
    /// <see cref="CombatantFlags.DefendCommand"/> is cleared, and a target that has been put out
    /// of the fight is dropped.
    ///
    /// <para><b>Parry is not touched here.</b> It is cleared when a combatant is next picked to act,
    /// which is what makes Defend last exactly one round rather than until the next round boundary —
    /// a distinction that matters for anyone acting late in the round after the defender.</para>
    /// </remarks>
    public static CombatantFlags BeginRound(CombatantFlags flags) =>
        (flags | CombatantFlags.Ready) & ~CombatantFlags.DefendCommand;

    /// <summary>
    /// <b>Ending a turn faces the actor before spending it.</b>
    /// </summary>
    /// <remarks>
    /// The turn advance turns the outgoing actor toward its target (or the nearest enemy if it has
    /// none) and only then clears its ready flag. So a combatant's final facing is a property of the
    /// turn it just took, not of whatever happens next.
    /// <para><b>Deliberately callerless.</b> DirectionalSprite turns each arena sprite toward its target through ArenaFacing.HeadingTo.</para>
    /// </remarks>
    public static bool TurnEndFacesBeforeSpending => true;

    /// <summary>
    /// <b>The turn loop skips over anyone who cannot act, rather than ending the round.</b>
    /// </summary>
    /// <remarks>
    /// After picking the next actor the advance re-tests its cannot-act bit and, if set, picks again
    /// — a loop, not a single retry. So a round in which several combatants are incapacitated
    /// advances straight past all of them to the first one that can move.
    /// <para><b>Deliberately callerless.</b> CombatEncounter picks the next actor only from those that can act.</para>
    /// </remarks>
    public static bool AdvanceSkipsIncapacitatedActors => true;
}
