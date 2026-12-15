namespace BetrayalAtKrondor.Tests.Combat;

using GameData.Resources.Combat;
using System.Collections.Generic;
using System.Linq;
using Xunit;

/// <summary>
/// Walking a turn's movement across the grid, and what fires underfoot.
/// </summary>
public class CombatWalkTests {
    private static Combatant Actor(int x, int y) =>
        new Combatant { PartySlot = 1, X = x, Y = y, Health = 200, Stamina = 0, Speed = 5 };

    private static CombatGrid GridWith(CombatTerrain terrain, params (int X, int Y)[] tiles) {
        var grid = new CombatGrid();
        foreach ((int x, int y) in tiles) {
            grid.SetTerrain(x, y, terrain);
        }
        return grid;
    }

    [Fact]
    public void EveryCrystalTileCrossedFires_NotJustTheOneStoppedOn() {
        // *** The rule a port gets wrong. *** Checking the destination makes crossing a hazard field
        // free so long as you stop somewhere safe.
        CombatGrid grid = GridWith(CombatTerrain.Crystal, (2, 5), (3, 5), (4, 5));
        Combatant actor = Actor(1, 5);

        CombatWalk.WalkResult result = CombatWalk.Walk(grid, actor, 4, 5, speed: 5);

        Assert.Equal(3, result.Hazards.Count);
        Assert.All(result.Hazards, h => Assert.Equal(CombatWalk.HazardKind.CrystalGround, h.Kind));
        Assert.Equal(CombatWalk.CrystalDamage, result.Hazards[0].Damage);
        Assert.True(result.Arrived);
    }

    [Fact]
    public void CrystalGroundIsNotSpentButATileTrapIs() {
        // Same switch in the original, opposite persistence: the crystal case does not touch the
        // tile, the trap case writes terrain 0 over it.
        CombatGrid crystal = GridWith(CombatTerrain.Crystal, (2, 5));
        Combatant a = Actor(1, 5);
        Assert.Single(CombatWalk.Walk(crystal, a, 2, 5, 5).Hazards);
        a.X = 1;
        a.Y = 5;
        Assert.Single(CombatWalk.Walk(crystal, a, 2, 5, 5).Hazards);

        CombatGrid trap = GridWith(CombatTerrain.Trap, (2, 5));
        Combatant b = Actor(1, 5);
        Assert.Single(CombatWalk.Walk(trap, b, 2, 5, 5).Hazards);
        b.X = 1;
        b.Y = 5;
        Assert.Empty(CombatWalk.Walk(trap, b, 2, 5, 5).Hazards);
    }

    [Fact]
    public void ATrapReadsItsDamageFromTheTile_NotFromAConstant() {
        CombatGrid grid = GridWith(CombatTerrain.Trap, (2, 5));
        Combatant actor = Actor(1, 5);

        CombatWalk.WalkResult result =
            CombatWalk.Walk(grid, actor, 2, 5, 5, tileTrapDamage: (x, y) => 37);

        Assert.Equal(37, Assert.Single(result.Hazards).Damage);
    }

    [Fact]
    public void WithNoOverrideATrapDealsTheCELLSOwnCountdown() {
        // triggerTileHazardOnActor reads GetGridCellValue at the actor's cell and hands that
        // number to the damage routine — the countdown IS the charge, which is how Gambit of the
        // Eight gets its "Damage: Variable". 37 above is a test override; this is the real source.
        CombatGrid grid = GridWith(CombatTerrain.Open, (2, 5));
        grid.SetTileEffect(2, 5, CombatTerrain.Trap, 180);
        Combatant actor = Actor(1, 5);

        CombatWalk.WalkResult result = CombatWalk.Walk(grid, actor, 2, 5, 5);

        Assert.Equal(180, Assert.Single(result.Hazards).Damage);
    }

    [Fact]
    public void AFiredTrapClearsBOTHItsKindAndItsCountdown() {
        // apply_to_combat_grid_cell(x, y, 0, -1) clears the pair. Clearing only the terrain leaves
        // a live timer on an Open cell, which the decay tick would then age for nothing — and the
        // cell would expire a second time, reverting terrain that is already Open.
        CombatGrid grid = GridWith(CombatTerrain.Open, (2, 5));
        grid.SetTileEffect(2, 5, CombatTerrain.Trap, 180);
        Combatant actor = Actor(1, 5);

        CombatWalk.Walk(grid, actor, 2, 5, 5);

        Assert.Equal(CombatTerrain.Open, grid.TerrainAt(2, 5));
        Assert.Equal(CombatGrid.NoEffect, grid.EffectTimerAt(2, 5));
    }

    [Fact]
    public void AProbeFiresNothing_MovesNobodyAndSpendsNoMovement() {
        // The original saves the position up front and restores it, skips the whole hazard block and
        // never writes the speed back — it is the AI asking "could I get there", with a scratch
        // actor. Firing hazards here would hurt actors for the AI merely thinking.
        CombatGrid grid = GridWith(CombatTerrain.Crystal, (2, 5), (3, 5), (4, 5));
        Combatant actor = Actor(1, 5);

        CombatWalk.WalkResult result = CombatWalk.Walk(grid, actor, 4, 5, speed: 5, probe: true);

        Assert.Empty(result.Hazards);
        Assert.Equal(1, actor.X);
        Assert.Equal(5, actor.Y);
        Assert.Equal(5, result.SpeedRemaining);
    }

    [Fact]
    public void MovementCostsTheSTRAIGHTLINEDistance_EvenWhenNoStepSucceeds() {
        // *** Charged up front, from chebyshev(start, dest). *** An actor walled in on every side
        // still pays the full distance to where it was trying to go; "speed - steps taken" would
        // hand back the whole allowance and let it try again.
        var grid = new CombatGrid();
        grid.SetTerrain(2, 4, CombatTerrain.Wall);
        grid.SetTerrain(2, 5, CombatTerrain.Wall);
        grid.SetTerrain(2, 6, CombatTerrain.Wall);
        Combatant actor = Actor(1, 5);

        CombatWalk.WalkResult result = CombatWalk.Walk(grid, actor, 4, 5, speed: 5);

        Assert.Equal(1, actor.X);
        Assert.False(result.Arrived);
        Assert.False(result.PathClear);
        Assert.Equal(2, result.SpeedRemaining);
    }

    [Fact]
    public void DyingUnderfootEndsTheWalkAndForfeitsTheRest() {
        CombatGrid grid = GridWith(CombatTerrain.Crystal, (2, 5), (3, 5), (4, 5));
        Combatant actor = Actor(1, 5);

        CombatWalk.WalkResult result = CombatWalk.Walk(grid, actor, 4, 5, speed: 5,
            onHazard: (a, h) => a.Flags |= CombatantFlags.Dead);

        Assert.Single(result.Hazards);
        Assert.Equal(2, actor.X);
        Assert.False(result.Arrived);

        // And the forfeit is only of the STEPS, not of the charge: one step was taken out of a
        // distance of three, and the budget is still docked all three. Counting steps taken would
        // hand back 4 here.
        Assert.Equal(2, result.SpeedRemaining);
    }

    [Fact]
    public void TheHazardOnTheARRIVALTileStillFires() {
        // The original zeroes the step counter and falls into the switch in the SAME iteration, so
        // arriving is not an escape from what you arrived on.
        CombatGrid grid = GridWith(CombatTerrain.Crystal, (2, 5));
        Combatant actor = Actor(1, 5);

        CombatWalk.WalkResult result = CombatWalk.Walk(grid, actor, 2, 5, speed: 5);

        Assert.True(result.Arrived);
        Assert.Single(result.Hazards);
    }

    [Fact]
    public void WalkingToTheTileYouAreAlreadyOnStillSetsItOff() {
        // Faithful quirk rather than a design choice: the loop always runs its first iteration, and
        // the hazard is read off wherever the actor stands afterwards.
        CombatGrid grid = GridWith(CombatTerrain.Crystal, (2, 5));
        Combatant actor = Actor(2, 5);

        CombatWalk.WalkResult result = CombatWalk.Walk(grid, actor, 2, 5, speed: 5);

        Assert.Single(result.Hazards);
        Assert.Equal(5, result.SpeedRemaining);
    }

    [Fact]
    public void NoSpeedMeansNoWalkAndNoHazard() {
        CombatGrid grid = GridWith(CombatTerrain.Crystal, (2, 5));
        Combatant actor = Actor(1, 5);

        CombatWalk.WalkResult result = CombatWalk.Walk(grid, actor, 2, 5, speed: 0);

        Assert.Empty(result.Hazards);
        Assert.Equal(1, actor.X);
        Assert.Equal(0, result.SpeedRemaining);
    }

    [Fact]
    public void ACannonOnTheLineShootsTheWalker_ButOnlyOnAPuzzle() {
        // step_search runs after every step, so walking into a cannon's line is enough. Ordinary
        // fights pass no puzzle and cannot have cannons at all.
        var elements = new List<(int, int, int)> { (-11, 0, 5) };  // CannonEast at (0,5)
        TrapPuzzle puzzle = TrapPuzzleBuilder.Build(elements);
        Combatant actor = Actor(4, 5);

        CombatWalk.WalkResult shot = CombatWalk.Walk(puzzle.Grid, actor, 2, 5, speed: 5, puzzle: puzzle);
        Assert.Contains(shot.Hazards, h => h.Kind == CombatWalk.HazardKind.CannonShot);
        // The shot carries the cannon's tile, not the victim's — that is where the original stands
        // its stub caster.
        CombatWalk.Hazard cannon = shot.Hazards[0];
        Assert.Equal(0, cannon.SourceX);
        Assert.NotEqual(cannon.SourceX, cannon.X);

        Combatant again = Actor(4, 5);
        Assert.Empty(CombatWalk.Walk(puzzle.Grid, again, 2, 5, speed: 5).Hazards);
    }

    [Fact]
    public void ACannonFiresOnEveryStepTakenInItsLine() {
        // Two steps down the line is two shots, for the same reason crystal ground fires per tile.
        var elements = new List<(int, int, int)> { (-11, 0, 5) };
        TrapPuzzle puzzle = TrapPuzzleBuilder.Build(elements);
        Combatant actor = Actor(5, 5);

        CombatWalk.WalkResult result =
            CombatWalk.Walk(puzzle.Grid, actor, 3, 5, speed: 5, puzzle: puzzle);

        Assert.Equal(2, result.Hazards.Count);
    }

    [Fact]
    public void ANullGridOrActorIsAProgrammingErrorRatherThanAQuietNoWalk() {
        Assert.Throws<System.ArgumentNullException>(
            () => CombatWalk.Walk(null!, Actor(1, 5), 2, 5, 5));
        Assert.Throws<System.ArgumentNullException>(
            () => CombatWalk.Walk(new CombatGrid(), null!, 2, 5, 5));
    }

    // ---- shoving ---------------------------------------------------------------------------

    [Fact]
    public void WalkingIntoADiamondShovesItAndTakesItsTile() {
        // *** NOTHING PUSHED A DIAMOND UNTIL THIS EXISTED, SO NO TRAP PUZZLE COULD BE SOLVED. ***
        // TryPush had no production caller at all; CombatWalk reported BlockedByPushable and broke.
        // The push belongs here because that is where the original keeps it —
        // moveCombatActorTowardTarget @0x64bc1 calls PushTrapElement itself, one level above the
        // step primitive.
        TrapPuzzle puzzle = TrapPuzzleBuilder.Build(new[] { (9, 4, 5) });
        var actor = new Combatant { X = 3, Y = 5, Speed = 1 };

        CombatWalk.WalkResult result =
            CombatWalk.Walk(puzzle.Grid, actor, 4, 5, actor.Speed, puzzle: puzzle);

        Assert.NotNull(result.Shove);
        Assert.Equal(PushResult.Moved, result.Shove.Value.Result);
        Assert.Equal((4, 5), (actor.X, actor.Y));
        Assert.Equal(CombatTerrain.Pushable, puzzle.Grid.TerrainAt(5, 5));
    }

    [Fact]
    public void APusherSteppingIntoTheDiamondsCellIsShotByABlasterThatSeesIt() {
        // The push returns through LAB_0408 and walk_path still runs the terrain switch and
        // cannon_fireAtActorInLine? on the pusher's new cell (moveCombatActorTowardTarget @0x64bc1 and combat_actor_walkToTargetCell @0x64e9f). The diamond at
        // (4,5) shielded that cell from the blaster at the top of column 4; pushing it away exposes
        // the pusher.
        TrapPuzzle puzzle = TrapPuzzleBuilder.Build(new[] { (9, 4, 5), (-12, 4, 0) });
        var actor = new Combatant { PartySlot = 1, X = 3, Y = 5, Speed = 1, Health = 200 };
        var order = new List<string>();

        CombatWalk.WalkResult result = CombatWalk.Walk(puzzle.Grid, actor, 4, 5, actor.Speed, puzzle: puzzle,
            onHazard: (_, h) => order.Add(h.Kind.ToString()), onShove: s => order.Add("shove " + s.Result));

        Assert.Equal(PushResult.Moved, result.Shove!.Value.Result);
        Assert.Contains(result.Hazards, h => h.Kind == CombatWalk.HazardKind.CannonShot && (h.X, h.Y) == (4, 5));
        Assert.Equal(new[] { "shove Moved", "CannonShot" }, order);   // the diamond's own scan comes first (moveCombatActorTowardTarget @0x64bc1)
    }

    [Fact]
    public void AFailedPushStillRunsTheBlasterScanOnTheCellThePusherStandsOn() {
        // A refused push puts the actor back and returns 1 (moveCombatActorTowardTarget @0x64bc1, LAB_038e), so the walk
        // goes on and step_search runs on the start cell every remaining step.
        TrapPuzzle puzzle = TrapPuzzleBuilder.Build(new[] { (9, 4, 5), (9, 5, 5), (-12, 3, 0) });
        var actor = new Combatant { PartySlot = 1, X = 3, Y = 5, Speed = 2, Health = 200 };

        CombatWalk.WalkResult result = CombatWalk.Walk(puzzle.Grid, actor, 4, 5, actor.Speed, puzzle: puzzle);

        Assert.Equal(PushResult.Blocked, result.Shove!.Value.Result);
        Assert.Equal((3, 5), (actor.X, actor.Y));
        Assert.Equal(2, result.Hazards.Count(h => h.Kind == CombatWalk.HazardKind.CannonShot));
    }

    [Fact]
    public void AShoveThatFiresACrystalCarriesTheRunItLit() {
        // What the arena draws the crystal beam over (TASK-1002).
        TrapPuzzle puzzle = TrapPuzzleBuilder.Build(new[] { (9, 4, 5) });
        puzzle.Grid.SetTerrain(5, 5, CombatTerrain.Crystal);
        puzzle.Grid.SetTerrain(6, 5, CombatTerrain.Crystal);
        puzzle.Grid.SetTerrain(7, 5, CombatTerrain.Crystal);
        var actor = new Combatant { X = 3, Y = 5, Speed = 1 };

        CombatWalk.WalkResult result =
            CombatWalk.Walk(puzzle.Grid, actor, 4, 5, actor.Speed, puzzle: puzzle);

        Assert.Equal(PushResult.CrystalFired, result.Shove!.Value.Result);
        Assert.Equal(new[] { (5, 5), (6, 5), (7, 5) }, result.Shove.Value.FiredRun);
        Assert.Equal(9, result.Shove.Value.ElementId);   // the model the arena keeps drawing until the burst ends
    }

    [Fact]
    public void AShoveThatCannotMoveLeavesTheActorWhereItWas() {
        // The original backs the actor out and shows "the path is blocked". We never advance it in
        // the first place, which reaches the same end state with one fewer way to get it wrong.
        TrapPuzzle puzzle = TrapPuzzleBuilder.Build(new[] { (9, 4, 5), (9, 5, 5) });
        var actor = new Combatant { X = 3, Y = 5, Speed = 1 };

        CombatWalk.WalkResult result =
            CombatWalk.Walk(puzzle.Grid, actor, 4, 5, actor.Speed, puzzle: puzzle);

        Assert.Equal(PushResult.Blocked, result.Shove!.Value.Result);
        Assert.Equal((3, 5), (actor.X, actor.Y));
    }

    [Fact]
    public void AProbeNeverShoves() {
        // A dry run that moved objects would rearrange the puzzle for whoever asked "could I get
        // there".
        TrapPuzzle puzzle = TrapPuzzleBuilder.Build(new[] { (9, 4, 5) });
        var actor = new Combatant { X = 3, Y = 5, Speed = 1 };

        CombatWalk.WalkResult result =
            CombatWalk.Walk(puzzle.Grid, actor, 4, 5, actor.Speed, probe: true, puzzle: puzzle);

        Assert.Null(result.Shove);
        Assert.Equal(CombatTerrain.Pushable, puzzle.Grid.TerrainAt(4, 5));
        Assert.Equal((3, 5), (actor.X, actor.Y));
    }

    /// <summary>
    /// A probe answers whether it GOT THERE, which is the only thing a dry run is asked.
    /// </summary>
    /// <remarks>
    /// The original's probe is <c>combat_actor_walkToTargetCell(actor, 1)</c> and its non-zero
    /// return is exactly "reachable" — that is what sets bit 1 of the move/attack map
    /// (combatGrid_actorCanReachCell @0x2fa36), which the wandering routine rerolls against. Ours returned a
    /// hard-coded false, so <c>Arrived</c> could not be read after a probe at all (TASK-615).
    ///
    /// <para>The out-of-reach half is the control: without it "always false" would pass the first
    /// assertion's negation and "always true" would pass this one alone.</para>
    /// </remarks>
    [Fact]
    public void AProbeReportsWhetherItReachedTheTile() {
        CombatGrid grid = GridWith(CombatTerrain.Open);
        Combatant actor = Actor(1, 5);        // Speed 5

        CombatWalk.WalkResult near = CombatWalk.Walk(grid, actor, 4, 5, actor.Speed, probe: true);
        Assert.True(near.Arrived, "three tiles away with speed 5 is reachable");

        // Twelve tiles of Chebyshev distance against five of movement: the walker runs out.
        CombatWalk.WalkResult far = CombatWalk.Walk(grid, actor, 1, 12, actor.Speed, probe: true);
        Assert.False(far.Arrived, "beyond the actor's movement is NOT reachable this turn");

        // And the probe still moved nobody, whichever answer it gave.
        Assert.Equal(1, actor.X);
        Assert.Equal(5, actor.Y);
    }

    /// <summary>
    /// Owner, 2026-10-01: combat movement looked instantaneous. The original draws the walker across
    /// every cell it steps (animateCombatActorMove @0x64a90, once per step), so the view needs the cells.
    /// </summary>
    [Fact]
    public void AWalkRecordsEveryCellItStepsThrough() {
        Combatant actor = Actor(1, 5);

        CombatWalk.Walk(new CombatGrid(), actor, 3, 7, speed: 5);

        Assert.Equal(new[] { (1, 5), (2, 6), (3, 7) }, actor.WalkedCells);
    }

    [Fact]
    public void AProbeRecordsNoWalk() {
        Combatant actor = Actor(1, 5);

        CombatWalk.Walk(new CombatGrid(), actor, 3, 5, speed: 5, probe: true);

        Assert.Empty(actor.WalkedCells);
    }

    [Fact]
    public void ASecondWalkBeforeTheRedrawCarriesOn() {
        Combatant actor = Actor(1, 5);
        CombatWalk.Walk(new CombatGrid(), actor, 2, 5, speed: 5);
        CombatWalk.Walk(new CombatGrid(), actor, 3, 5, speed: 5);
        Assert.Equal(new[] { (1, 5), (2, 5), (3, 5) }, actor.WalkedCells);

        actor.X = 6;   // moved by something that is not a walk: the old path no longer leads here
        CombatWalk.Walk(new CombatGrid(), actor, 7, 5, speed: 5);
        Assert.Equal(new[] { (6, 5), (7, 5) }, actor.WalkedCells);
    }

    /// <summary>
    /// The walker is drawn as a shape flying at 100 world units a frame (animateCombatActorMove @0x64a90) over the
    /// octagonal distance between cell centres (Combat_AnimateProjectileToTarget @0x2236d): 3 frames for a 300-unit
    /// straight step, 4 for a diagonal (300 + 3*300/8 = 412).
    /// </summary>
    [Theory]
    [InlineData(1, 0, 3)]
    [InlineData(0, -1, 3)]
    [InlineData(1, 1, 4)]
    [InlineData(-1, 1, 4)]
    public void AStepTakesTheOriginalsFrameCount(int dx, int dy, int frames) =>
        Assert.Equal(frames, CombatWalk.StepFrames(dx, dy, cellSize: 300));
}

/// <summary>
/// A thrust at an enemy that is not beside the attacker: which cell it walks to, and the path.
/// </summary>
/// <remarks>
/// Every case is a path recorded in the ORIGINAL (TASK-970, t931.G01 SAVE02, the chapter-1 fight),
/// read cell by cell from each combatant's <c>pCombatData->x_on_grid/y_on_grid</c> while the walk ran.
/// </remarks>
public class MeleeApproachTests {
    private static (CombatGrid Grid, Combatant Attacker) Board(int ax, int ay, int speed,
        params (int X, int Y)[] others) {
        var grid = new CombatGrid();
        grid.SetOccupied(ax, ay, true);
        foreach ((int x, int y) in others) {
            grid.SetOccupied(x, y, true);
        }
        return (grid, new Combatant { PartySlot = 1, X = ax, Y = ay, Health = 40, Speed = speed });
    }

    private static List<(int X, int Y)> Path(CombatGrid grid, Combatant a, int tx, int ty) {
        Assert.NotNull(CombatWalk.MeleeApproach(grid, a, tx, ty, a.Speed));
        return a.WalkedCells;
    }

    [Fact]
    public void ADiagonalEnemy_OneStraightStepToTheNearerOrthogonalNeighbour() {
        // Owyn (4,1) thrusts at E#0 (5,2). Original: (4,1) -> (4,2), and the blow. The port walked
        // at the enemy's own cell and bounced around it: (4,2) (5,3) (4,2) (5,3).
        (CombatGrid grid, Combatant owyn) = Board(4, 1, 4, (2, 1), (6, 2), (5, 2), (6, 7));
        Assert.Equal(new List<(int, int)> { (4, 1), (4, 2) }, Path(grid, owyn, 5, 2));
    }

    [Fact]
    public void TheNearestNeighbourTaken_FallsToTheNextInTheOriginalsOrder() {
        // Locklear (2,1) at E#0 (5,2), Owyn already on (4,2): (4,2) is nearest but held, so the
        // order for "approach from -x" offers (5,1) next. Original: (3,1) (4,1) (5,1).
        (CombatGrid grid, Combatant locklear) = Board(2, 1, 4, (4, 2), (6, 2), (5, 2), (6, 7));
        Assert.Equal(new List<(int, int)> { (2, 1), (3, 1), (4, 1), (5, 1) },
            Path(grid, locklear, 5, 2));
    }

    [Fact]
    public void ATieBetweenNeighbours_GoesToTheFirstInXPlusXMinusYPlusYMinusOrder() {
        // Gorath (6,2) at E#1 (4,4): (5,4) and (4,3) are both 2 away; +x wins. Original: (5,3) (5,4).
        (CombatGrid grid, Combatant gorath) = Board(6, 2, 3, (5, 1), (4, 2), (5, 2), (4, 4));
        Assert.Equal(new List<(int, int)> { (6, 2), (5, 3), (5, 4) }, Path(grid, gorath, 4, 4));
    }

    [Fact]
    public void AProbedApproachTracesTheSamePath_AndMovesNobody() {
        (CombatGrid grid, Combatant locklear) = Board(2, 1, 4, (4, 2), (6, 2), (5, 2), (6, 7));
        var trace = new List<(int X, int Y)>();
        Assert.NotNull(CombatWalk.MeleeApproach(grid, locklear, 5, 2, locklear.Speed, probe: true, trace: trace));
        Assert.Equal(new List<(int, int)> { (2, 1), (3, 1), (4, 1), (5, 1) }, trace);
        Assert.Equal((2, 1), (locklear.X, locklear.Y));
        Assert.Empty(locklear.WalkedCells);
    }

    [Fact]
    public void EveryNeighbourHeld_NoApproach() {
        (CombatGrid grid, Combatant a) = Board(2, 2, 5, (5, 1), (4, 2), (6, 2), (5, 3), (5, 2));
        Assert.Null(CombatWalk.MeleeApproach(grid, a, 5, 2, a.Speed));
        Assert.Equal((2, 2), (a.X, a.Y));
    }
}
