namespace GameData.Resources.World;

/// <summary>
/// The step counter inside a movement cell, and the cell-boundary flag it raises —
/// <c>worldMove_resetStepTick</c> / <c>_advance</c> / <c>_get</c>
/// (@0x729b0 and <c>worldMove_ticksPerStep</c> @0x729f1).
/// </summary>
/// <remarks>
/// <b>A movement CELL is 1600 units and a step is the player's preference</b>, so at the Small
/// preset (400) it takes four presses to cross one, at Medium two, and at Large exactly one. The
/// counter runs 0..n-1 and the flag is raised only on the press that completes the cell:
/// <code>
/// void worldMove_advanceStepTick(void) {
///     nWorldStepTickCount++;
///     if (nWorldStepTickCount == 0x640 / g_nWorldStepSpeed) worldMove_resetStepTick();
///     else world_step_tick = 0;
/// }
/// </code>
///
/// <para><b>What it gates is not cosmetic.</b> <c>dispatchTriggers_phase1</c> (combTrigger_phase2 @0x7409d)
/// reads the flag and <b>returns outright</b> when it is 0, so an encounter eligible for the Stealth
/// avoidance roll is not evaluated <i>at all</i> on a mid-cell step — not merely un-evaded. Without
/// this gate such an encounter gets one chance per STEP instead of one per CELL, which is four times
/// as many at the Small preset and moves with the player's step-size setting.</para>
///
/// <para><b>Both values are saved</b> (body offsets 52 and 53, parsed as
/// <c>SaveGameMovementData.SubTileStepCount</c> and <c>TileBoundaryCrossed</c>), so they survive a
/// save and a port that keeps them only in scratch state re-arms the gate on every load.</para>
/// </remarks>
public static class WorldStepTick {
    /// <summary>One movement cell, in world units — <c>0x640</c>.</summary>
    public const int CellSize = 0x640;

    /// <summary>The flag's value on a cell boundary.</summary>
    public const int OnBoundary = 1;

    /// <summary>
    /// Steps needed to cross one cell at this step distance — <c>worldMove_ticksPerStep</c>.
    /// </summary>
    /// <remarks>
    /// Guarded against a zero step distance, which the original cannot produce (MOVEMENT.DAT's
    /// smallest preset is 400) but a half-initialised session can — and a divide by zero at the
    /// first footstep is a worse failure than a boundary on every step.
    /// </remarks>
    public static int StepsPerCell(int stepDistance) =>
        stepDistance > 0 ? CellSize / stepDistance : 1;

    /// <summary>The counter and flag after one step — <c>worldMove_advanceStepTick</c>.</summary>
    /// <param name="count">The current <c>nWorldStepTickCount</c>.</param>
    /// <param name="stepDistance">The RESOLVED step distance, not the preference index.</param>
    /// <returns>The new counter and flag.</returns>
    public static (int Count, int Tick) Advance(int count, int stepDistance) {
        int next = count + 1;
        // *** THE ORIGINAL COMPARES FOR EQUALITY, NOT >=, AND THE RESET ZEROES THE COUNT. *** A
        // step distance that changes mid-cell can therefore carry the count past the target, and
        // the original simply keeps counting until the next reset brings it back. Reproduced rather
        // than "fixed" with >=, because a >= would raise the boundary a step early after any
        // preferences change.
        return next == StepsPerCell(stepDistance) ? (0, OnBoundary) : (next, 0);
    }

    /// <summary>The counter and flag after a reset — <c>worldMove_resetStepTick</c>.</summary>
    /// <remarks>
    /// <b>A reset RAISES the flag and zeroes the count.</b> The first step after it advances before
    /// anything reads the flag (MoveParty_impl @0x71902 before the original's combTrigger_phase2 @0x7409d), so at Large step it is a
    /// boundary and at Small or Medium it is not: the count restarts from 0 (TASK-1223 D2).
    /// </remarks>
    public static (int Count, int Tick) Reset() => (0, OnBoundary);

    /// <summary>Whether an encounter may be evaluated on this step — <c>get_word_dseg_3E73</c>.</summary>
    public static bool IsCellBoundary(int tick) => tick != 0;
}
