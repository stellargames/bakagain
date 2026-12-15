namespace GameData.Resources.Combat;

using System;
using System.Collections.Generic;

/// <summary>
/// What a projectile meets on its way across a trap grid: crystal ground stops it.
/// </summary>
/// <remarks>
/// <b>The original runs a cell's effect as the projectile is drawn into it.</b> The flight loop
/// (<c>Combat_AnimateProjectileToTarget</c> @0x2236d) renders the projectile each step, and the grid renderer calls
/// <c>combat_actor_tile_entry_effect(col, row, projectile, 1, 0)</c> for the cell it is in
/// (<c>renderCombatGridScene</c> @0x5dea8). On crystal ground (terrain 3) that effect always ends by writing -1
/// over the projectile's shape (<c>combat_actor_tile_entry_effect</c> @0x5d933); the loop then breaks and clears the hit
/// (<c>Combat_AnimateProjectileToTarget</c> @0x2236d), so nothing behind the ground is struck. Forum p=60 (TASK-1115): a
/// trap's blaster shot crossed the run between two poles and took 60 from the party member behind it;
/// in the original the run flares and swallows the shot.
///
/// <para>Three outcomes on crystal ground, in the original's order: a trap element standing there
/// stops the shot, and a shot of shape 2 (Flamecast's, the original's <c>Spell_ApplyHitWithProjectile</c> @0x66ec9) first collapses the
/// run it holds (<c>crystalChain_collapseUntilIsolated</c>, the same collapse as
/// <see cref="TrapPuzzle.CollapseUntilIsolated"/>); bare ground lights its run for the short cine
/// (<c>crystalRun_markFiring</c> .. <c>crystalRun_clearFiring</c>), which nets the
/// ground back to what it was.</para>
/// </remarks>
public static class ProjectileInterception {
    /// <summary>The projectile shape that collapses a run it reaches through its element.</summary>
    public const int CollapsingShape = 2;

    /// <summary>How a flight ended.</summary>
    public enum Fate {
        /// <summary>Nothing stopped it: it reaches its target.</summary>
        Reaches,

        /// <summary>Bare crystal ground: the run lit and the shot is gone.</summary>
        Zapped,

        /// <summary>A trap element on crystal ground stopped it.</summary>
        Stopped,

        /// <summary>A shape-2 shot reached an element on crystal ground and collapsed its run.</summary>
        Collapsed,
    }

    /// <summary>Where and how a flight ended.</summary>
    public readonly record struct Outcome(Fate Fate, int X, int Y, IReadOnlyList<(int X, int Y)> LitRun);

    /// <summary>A spell's flight speed in world units a step (<c>Spell_ApplyHitWithProjectile</c>, @0x66ec9).</summary>
    public const int SpellSpeed = 0xfa;

    /// <summary>A weapon shot's flight speed (resolveRangedAttack @0x66114); a quarrel of kind 8 flies at 0x5a.</summary>
    public const int ShotSpeed = 300;

    /// <summary>The shape of an ordinary weapon shot (resolveRangedAttack @0x66114): it never collapses a run.</summary>
    public const int ShotShape = 1;

    /// <summary>
    /// Flies a shot cell by cell along <paramref name="path"/> (the cells entered, the target's last)
    /// and applies what the first crystal cell does to the grid.
    /// </summary>
    public static Outcome Fly(TrapPuzzle puzzle, IEnumerable<(int X, int Y)> path, int shape) =>
        Fly(puzzle.Grid, puzzle, path, shape);

    /// <summary>
    /// The same flight on any grid; <paramref name="puzzle"/> is null outside a trap room.
    /// </summary>
    public static Outcome Fly(CombatGrid grid, TrapPuzzle? puzzle, IEnumerable<(int X, int Y)> path, int shape) {
        foreach ((int x, int y) in path) {
            if (Enter(grid, puzzle, x, y, shape) is { } stopped) {
                return stopped;
            }
        }
        return new Outcome(Fate.Reaches, -1, -1, Array.Empty<(int, int)>());
    }

    /// <summary>
    /// What one cell does to a projectile drawn into it (<c>combat_actor_tile_entry_effect</c> with
    /// <c>do_apply = 1</c>, the original's combat_actor_tile_entry_effect @0x5d933), or null when it flies on.
    /// </summary>
    /// <remarks>
    /// Crystal ground is handled as above. A diamond of element 9 or a wrecked pole (0x28) stops it
    /// (terrain 5 and 14); the see-through diamond, 10, does not. Out-of-bounds ground (terrain 2)
    /// stops it, in any fight. Terrain 7 (the reflecting wall) is <c>ReflectorOnPathTo</c>'s.
    /// </remarks>
    public static Outcome? Enter(CombatGrid grid, TrapPuzzle? puzzle, int x, int y, int shape) {
        if (!CombatGrid.InBounds(x, y)) {
            return null;
        }
        switch (grid.TerrainAt(x, y)) {
            case CombatTerrain.Crystal:
                if (puzzle?.ElementAt(x, y) != null) {
                    if (shape != CollapsingShape) {
                        return new Outcome(Fate.Stopped, x, y, Array.Empty<(int, int)>());
                    }
                    puzzle.CollapseUntilIsolated(x, y);
                    return new Outcome(Fate.Collapsed, x, y, Array.Empty<(int, int)>());
                }
                return new Outcome(Fate.Zapped, x, y,
                    puzzle?.TraceCrystalLine(x, y) ?? (IReadOnlyList<(int, int)>)new[] { (x, y) });
            case CombatTerrain.Pushable:
            case (CombatTerrain)CrystalChain.WreckTerrain:
                // ponytail: the original also lets the shot pass when a combatant stands on the tile
                // (combat_actor_tile_entry_effect @0x5d933); an element's tile never holds one here.
                int id = puzzle?.ElementAt(x, y)?.ElementId ?? 0;
                return id == 9 || id == CrystalChain.WreckElementId
                    ? new Outcome(Fate.Stopped, x, y, Array.Empty<(int, int)>())
                    : null;
            case CombatTerrain.OutOfBounds:
                return new Outcome(Fate.Stopped, x, y, Array.Empty<(int, int)>());
            default:
                return null;
        }
    }

    /// <summary>
    /// A blaster's shot at a stub on a pushed see-through diamond: a miss that flies straight on
    /// from the blaster, past the stub, until the ground stops it, it strikes a combatant, or it
    /// leaves the grid (trap audit #8).
    /// </summary>
    /// <remarks>
    /// <c>cannon_fireAtCellViaPhantomActor?</c> stands a class -1 stub on the landed cell (@0x2fbac);
    /// <c>Cast_Spell</c> takes the hit from <c>IsActorOnPassthroughDiamond</c>, 0 for element
    /// 10 (Cast_Spell @0x6850c, the original's IsActorOnPassthroughDiamond @0x2fc0f); a class -1 target gets no deflection, the flight runs
    /// 10000 steps and the first living combatant other than the stub is struck (Combat_AnimateProjectileToTarget @0x2236d).
    /// ponytail: the flight ends at the grid's edge, where the original's ends at the view's edge.
    /// </remarks>
    /// <param name="strikes">Whether a living combatant stands on a cell.</param>
    public static (Outcome? Grounded, (int X, int Y)? Struck) FlyOnPast(CombatGrid grid, TrapPuzzle? puzzle,
        (int X, int Y) blaster, (int X, int Y) stub, Func<int, int, bool> strikes) {
        int dx = Math.Sign(stub.X - blaster.X), dy = Math.Sign(stub.Y - blaster.Y);
        if (dx == 0 && dy == 0) {
            return (null, null);
        }
        for (int x = blaster.X + dx, y = blaster.Y + dy; CombatGrid.InBounds(x, y); x += dx, y += dy) {
            if (Enter(grid, puzzle, x, y, CollapsingShape) is { } grounded) {
                return (grounded, null);
            }
            if ((x, y) != stub && strikes(x, y)) {
                return (null, (x, y));
            }
        }
        return (null, null);
    }

    /// <summary>
    /// Whether a cell ends the line-of-fire trace (<c>combat_actor_trace_proj_path</c>, @0x5da59),
    /// which runs the same cell effect with <c>do_apply = 0</c>: the current's arm returns at once, so
    /// only an opaque diamond, a wreck and out-of-bounds ground block the line.
    /// </summary>
    /// <remarks>
    /// Terrain 7 (the reflecting wall) is not in it, as in the original: the trace passes
    /// do_apply = 0 and case 7 returns before anything else when that is 0 (combat_actor_tile_entry_effect @0x5d933), so a
    /// Mirrorwall never blocks the line of fire; it only acts on a real flight.
    /// </remarks>
    public static bool BlocksSight(CombatGrid grid, TrapPuzzle? puzzle, int x, int y) =>
        CombatGrid.InBounds(x, y) && grid.TerrainAt(x, y) != CombatTerrain.Crystal
        && Enter(grid, puzzle, x, y, ShotShape) != null;

    /// <summary>
    /// The cells a projectile that HITS is drawn in, from the shooter's cell to the target's
    /// (<c>Combat_AnimateProjectileToTarget</c>, @0x2236d).
    /// </summary>
    /// <remarks>
    /// Both ends are cell centres; the heading is shooter to target; each step moves
    /// <paramref name="speed"/> units and the flight lasts the octagonal distance over the speed. The
    /// shooter's own cell is left out.
    /// ponytail: float trig stands in for the original's sine and arctangent tables, so a line that
    /// clips a cell's corner by a few units can be read differently; use the tables if one matters.
    /// </remarks>
    public static IEnumerable<(int X, int Y)> FlightCells(int fromX, int fromY, int toX, int toY,
        int speed, int cellSize) {
        if (speed <= 0 || cellSize <= 0) {
            yield break;
        }
        long dx = (long)(toX - fromX) * cellSize;
        long dy = (long)(toY - fromY) * cellSize;
        int steps = World.WorldDistance.Octagonal((int)dx, (int)dy) / speed;
        double heading = Math.Atan2(dy, dx);
        double x = fromX * cellSize + cellSize / 2.0;
        double y = fromY * cellSize + cellSize / 2.0;
        (int X, int Y) last = (fromX, fromY);
        for (var i = 0; i < steps; i++) {
            x += speed * Math.Cos(heading);
            y += speed * Math.Sin(heading);
            (int X, int Y) cell = ((int)Math.Floor(x / cellSize), (int)Math.Floor(y / cellSize));
            if (cell != last) {
                last = cell;
                yield return cell;
            }
        }
    }

    /// <summary>
    /// The cells a straight shot enters from <paramref name="from"/> to <paramref name="to"/>, the
    /// target's included and the shooter's not. A cannon only fires along a row or a column
    /// (<see cref="CannonLine"/>), so its flight crosses exactly these cells.
    /// </summary>
    public static IEnumerable<(int X, int Y)> StraightPath((int X, int Y) from, (int X, int Y) to) {
        int dx = Math.Sign(to.X - from.X);
        int dy = Math.Sign(to.Y - from.Y);
        if ((dx != 0 && dy != 0 && Math.Abs(to.X - from.X) != Math.Abs(to.Y - from.Y)) || (dx == 0 && dy == 0)) {
            yield return to;
            yield break;
        }
        for (int x = from.X + dx, y = from.Y + dy; ; x += dx, y += dy) {
            yield return (x, y);
            if (x == to.X && y == to.Y) {
                yield break;
            }
        }
    }
}
