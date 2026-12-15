namespace GameData.Resources.Combat;

using System;
using System.Collections.Generic;

/// <summary>
/// Walking an actor across the combat grid toward its destination — the loop that spends a turn's
/// movement and fires whatever the actor walks onto.
/// </summary>
/// <remarks>
/// Ported from <c>combat_actor_walkToTargetCell</c>. This is the
/// caller <see cref="CombatMovement.Step"/>'s documentation has always referred to and nobody had
/// written: <c>Step</c> answers "where does one step land", and this answers "what happens over a
/// whole move".
///
/// <para><b>The hazards are the point.</b> They fire per step, on the tile just stepped ONTO, so a
/// path that crosses three crystal tiles hurts three times. A port that checks the destination
/// instead makes crossing a hazard field free as long as you stop somewhere safe.</para>
/// </remarks>
public static class CombatWalk {
    /// <summary>What an actor walked into.</summary>
    public enum HazardKind {
        /// <summary>Crystal ground went off underfoot.</summary>
        CrystalGround,

        /// <summary>A tile trap fired.</summary>
        TileTrap,

        /// <summary>A cannon had line on the tile and shot.</summary>
        CannonShot,
    }

    /// <summary>One hazard firing.</summary>
    public readonly struct Hazard {
        internal Hazard(HazardKind kind, int x, int y, int damage, int sourceX, int sourceY) {
            Kind = kind;
            X = x;
            Y = y;
            Damage = damage;
            SourceX = sourceX;
            SourceY = sourceY;
        }

        /// <summary>Which hazard.</summary>
        public HazardKind Kind { get; }

        /// <summary>The tile the actor was standing on.</summary>
        public int X { get; }

        /// <inheritdoc cref="X"/>
        public int Y { get; }

        /// <summary>
        /// Damage to apply, or 0 for a <see cref="HazardKind.CannonShot"/> — a cannon resolves a
        /// SPELL (<see cref="CannonLine.SpellId"/>) rather than dealing a number, so its magnitude
        /// is not this struct's to state.
        /// </summary>
        public int Damage { get; }

        /// <summary>For a cannon shot, the cannon's tile; otherwise the same as <see cref="X"/>.</summary>
        public int SourceX { get; }

        /// <inheritdoc cref="SourceX"/>
        public int SourceY { get; }
    }

    /// <summary>How a walk ended.</summary>
    /// <summary>An element the walk shoved out of its way.</summary>
    public readonly struct Shove {
        internal Shove(PushResult result, int fromX, int fromY, int toX, int toY,
            int cannonsFired = 0, IReadOnlyList<(int X, int Y)>? firedRun = null, int elementId = 0,
            IReadOnlyList<CannonLine.Shot>? cannonShots = null) {
            Result = result;
            CannonShots = cannonShots ?? Array.Empty<CannonLine.Shot>();
            ElementId = elementId;
            FiredRun = firedRun ?? Array.Empty<(int, int)>();
            FromX = fromX;
            FromY = fromY;
            ToX = toX;
            ToY = toY;
            CannonsFired = cannonsFired;
        }

        /// <summary>
        /// How many cannons had line on the tile the crystal landed on, and so fired.
        /// </summary>
        /// <remarks>
        /// <c>cannon_fireAtCellViaPhantomActor?</c> (@0x2fbac) stands a THROWAWAY combatant on
        /// the landed cell — <c>creatureType = -1</c>, built on the stack — runs the four-direction
        /// cannon scan against it, and takes it away again. Every cannon that sees the cell casts
        /// Flamecast at that stub; see <see cref="CannonShots"/> for where each one flies.
        /// </remarks>
        public int CannonsFired { get; }

        /// <summary>The blasters that fired at the landed diamond, by their cells (see <see cref="CannonsFired"/>).</summary>
        public IReadOnlyList<CannonLine.Shot> CannonShots { get; }

        /// <summary>The crystal run a fired diamond lit, in order; empty unless
        /// <see cref="Result"/> is <see cref="PushResult.CrystalFired"/>.</summary>
        public IReadOnlyList<(int X, int Y)> FiredRun { get; }

        /// <summary>The shoved element's id, which is also its <c>COMBAT.TBL</c> model.</summary>
        public int ElementId { get; }

        /// <summary>What the shove did.</summary>
        public PushResult Result { get; }

        /// <summary>The tile the element was on — where the actor now stands, if it moved.</summary>
        public int FromX { get; }

        /// <inheritdoc cref="FromX"/>
        public int FromY { get; }

        /// <summary>The tile it went to. Meaningless for a shove that did not move it.</summary>
        public int ToX { get; }

        /// <inheritdoc cref="ToX"/>
        public int ToY { get; }
    }

    public readonly struct WalkResult {
        internal WalkResult(int x, int y, int speedRemaining, bool arrived, bool pathClear,
            IReadOnlyList<Hazard> hazards, Shove? shove = null) {
            X = x;
            Y = y;
            SpeedRemaining = speedRemaining;
            Arrived = arrived;
            PathClear = pathClear;
            Hazards = hazards;
            Shove = shove;
        }

        /// <summary>Where the actor ended up — its start position again after a probe.</summary>
        public int X { get; }

        /// <inheritdoc cref="X"/>
        public int Y { get; }

        /// <summary>
        /// Movement left for the rest of the turn. <b>Unchanged by a probe.</b>
        /// </summary>
        public int SpeedRemaining { get; }

        /// <summary>Whether the actor reached the destination.</summary>
        /// <remarks>
        /// <b>Meaningful after a probe too</b> — there it is exactly "could this actor get there
        /// this turn", the question <see cref="X"/> cannot answer because a probe reports the start
        /// position. Distinct from <see cref="PathClear"/>: a walk whose every step succeeded but
        /// which ran out of movement leaves that true and this false.
        /// </remarks>
        public bool Arrived { get; }

        /// <summary>The original's return value: false once a step was refused outright.</summary>
        public bool PathClear { get; }

        /// <summary>Hazards that fired, in the order they did. Always empty for a probe.</summary>
        public IReadOnlyList<Hazard> Hazards { get; }

        /// <summary>
        /// The element this walk shoved, or null. At most one: a shove ends the move.
        /// </summary>
        public Shove? Shove { get; }
    }

    /// <summary>Walking onto crystal ground costs a flat 100, whatever else is true of the actor.</summary>
    /// <summary>World units the walker's sprite crosses per combat frame: the walk is drawn as a
    /// shape flown at speed 100 (<c>Combat_AnimateProjectileToTarget(..., 100, ...)</c>, the original's animateCombatActorMove @0x64a90).</summary>
    public const int DrawnSpeed = 100;

    /// <summary>
    /// Combat frames the original spends drawing one step of (dx, dy) cells: the octagonal
    /// distance between the cell centres over <see cref="DrawnSpeed"/>, rounded down
    /// (Combat_AnimateProjectileToTarget @0x2236d). 3 for a straight step on the 300-unit grid, 4 for a diagonal.
    /// </summary>
    public static int StepFrames(int dx, int dy, int cellSize) =>
        Math.Max(1, (int)(World.WorldDistance.Octagonal(dx * cellSize, dy * cellSize) / DrawnSpeed));

    public const int CrystalDamage = 100;

    /// <summary>
    /// The cue crossing crystal ground makes — <c>sound_zapped</c> (0x45).
    /// </summary>
    /// <remarks>
    /// <b>It belongs to a short cine, not to the damage.</b> The terrain-3 arm
    /// (<c>combat_actor_walkToTargetCell</c> @0x64e9f) runs <c>combat_actor_play_short_cine</c> BEFORE
    /// <c>applyDamageToActor(actor, 100, ...)</c>, and that routine is ten frames of
    /// pose-3 + overlay, each playing <c>audio_PlaySound(0x45)</c> — so in the original the zap
    /// repeats across the cine rather than sounding once.
    ///
    /// <para>The rules play it once; the other nine ride on the cine's frames, which
    /// <c>SpellVfx.CrystalZapAsync</c> draws (TASK-117).</para>
    /// </remarks>
    public const int CrystalGroundSoundId = 0x45;

    /// <summary>
    /// <c>sound_arrowexp</c> (0x1d) — a tile trap going off, the first line of
    /// <c>triggerTileHazardOnActor</c>.
    /// </summary>
    /// <remarks>
    /// The same id a fired crystal plays (<see cref="TrapPuzzle.FiredSoundId"/>), which is
    /// consistent rather than coincidental: both are a charge on the floor discharging. It is
    /// spelled here as well as there because the two are separate call sites in the original and a
    /// change to one is not a change to the other.
    /// </remarks>
    public const int TileTrapSoundId = 0x1d;

    /// <summary>
    /// Walks toward <paramref name="destX"/>,<paramref name="destY"/>, spending up to
    /// <paramref name="speed"/> steps.
    /// </summary>
    /// <param name="probe">
    /// <b>A dry run.</b> The original's <c>ranged</c> flag: the actor's position is restored at the
    /// end, no hazard fires, and the movement budget is not spent. Used with a scratch combatant to
    /// ask "could I get there" — so a port that fires hazards here damages actors for the AI merely
    /// thinking about a path.
    /// </param>
    /// <param name="puzzle">
    /// The trap puzzle, when the encounter is one. Only cannons need it; pass null for an ordinary
    /// fight, where no cannon can exist.
    /// </param>
    /// <param name="tileTrapDamage">
    /// A tile trap's damage, read from the TILE — it is per-tile data, not a constant. Omitted means
    /// no damage, and the trap still fires and still clears itself.
    /// </param>
    /// <param name="onHazard">
    /// Applies a hazard. The actor's death is read back from it, so this is also what lets a hazard
    /// stop the walk; without it the walk runs its full length and merely reports what it hit.
    /// </param>
    /// <param name="occupiedByLiveCombatant">
    /// Whether a tile holds a LIVING combatant, for cannon line-of-sight. <b>Omitting it means
    /// nobody provides cover</b>, which is right for a lone actor and wrong once a fight has sides —
    /// the grid's own occupancy cannot stand in, because it also carries elements and one element
    /// kind is deliberately transparent to a shot.
    /// </param>
    /// <remarks>
    /// <b>Pushable elements end the walk here rather than being shoved.</b> The original's step
    /// routine resolves the push inline; ours reports <see cref="StepStatus.BlockedByPushable"/> and
    /// leaves it to the caller, matching what <see cref="CombatMovement.Step"/> already documents.
    /// The shove itself is <c>TrapPuzzle.Push</c>. This is the one place the port stops short of the
    /// original's loop, and it is why <see cref="WalkResult.PathClear"/> is worth checking.
    /// </remarks>
    public static WalkResult Walk(CombatGrid grid, Combatant actor, int destX, int destY, int speed,
        bool probe = false, TrapPuzzle? puzzle = null,
        Func<int, int, int>? tileTrapDamage = null,
        Action<Combatant, Hazard>? onHazard = null,
        Func<int, int, bool>? occupiedByLiveCombatant = null,
        List<(int X, int Y)>? trace = null, Action<Shove>? onShove = null) {
        if (grid == null) {
            throw new ArgumentNullException(nameof(grid));
        }
        if (actor == null) {
            throw new ArgumentNullException(nameof(actor));
        }

        trace?.Add((actor.X, actor.Y));
        var hazards = new List<Hazard>();
        int startX = actor.X;
        int startY = actor.Y;

        // *** Charged UP FRONT, from the straight-line distance. *** Not from the steps actually
        // taken: sliding around an obstacle is free, and being blocked outright still costs the full
        // distance to where the actor was trying to go.
        int distance = CombatGrid.ChebyshevDistance(startX, startY, destX, destY);
        int speedRemaining = speed - distance;

        // Gates pushing, and is fixed before the walk — so an element can only be shoved when the
        // actor STARTS adjacent to its destination, not when it becomes adjacent along the way.
        bool adjacentToTarget = distance == 1;

        // A second walk before the arena redraws carries the same slide on; anything else that
        // moved the actor in between (a shove, a teleport) makes the old cells a lie.
        if (!probe && (actor.WalkedCells.Count == 0 || actor.WalkedCells[^1] != (startX, startY))) {
            actor.WalkedCells.Clear();
            actor.WalkedCells.Add((startX, startY));
        }

        int steps = speed;
        var pathClear = true;
        Shove? shove = null;

        while (steps != 0) {
            StepResult step = CombatMovement.Step(
                grid, actor.X, actor.Y, destX, destY, adjacentToTarget, probe);
            pathClear = step.Succeeded;

            // *** A PUSH IS A STEP, AND THE WALK GOES ON AFTER IT. *** The original's step returns 1
            // whether the push moved the diamond (LAB_0408) or was refused and put the actor back
            // (LAB_038e), and walk_path then runs the terrain switch and the blaster scan on wherever
            // the pusher stands (moveCombatActorTowardTarget @0x64bc1 and combat_actor_walkToTargetCell @0x64e9f). So a pusher that steps into the cell the
            // diamond was shielding is shot, and a refused push is scanned on every remaining step.
            // The diamond's own scan (moveCombatActorTowardTarget @0x64bc1) runs inside the step, so it is announced first.
            if (step.Status == StepStatus.BlockedByPushable) {
                Shove? pushed = Shoves(actor, step, puzzle, probe, occupiedByLiveCombatant);
                if (pushed == null) {
                    break;
                }
                if (shove == null) {
                    shove = pushed;
                    onShove?.Invoke(pushed.Value);
                }
                step = pushed.Value.Result is PushResult.Moved or PushResult.CrystalFired
                    ? new StepResult(StepStatus.Moved, step.X, step.Y)
                    : new StepResult(StepStatus.Blocked, actor.X, actor.Y);
            }

            actor.X = step.X;
            actor.Y = step.Y;
            trace?.Add((step.X, step.Y));
            if (!probe && (step.X, step.Y) != actor.WalkedCells[^1]) {
                actor.WalkedCells.Add((step.X, step.Y));
            }

            // Arrival ends the walk — but the hazard below still fires on the arrival tile, because
            // the original zeroes the counter and then falls into the switch in the same iteration.
            if (actor.X == destX && actor.Y == destY) {
                steps = 0;
            } else {
                steps--;
            }

            if (probe) {
                continue;
            }

            FireTerrainHazard(grid, actor, hazards, tileTrapDamage, onHazard);
            FireCannons(puzzle, actor, hazards, onHazard, occupiedByLiveCombatant);

            if (actor.IsDead) {
                steps = 0;
            }
        }

        if (probe) {
            // *** A PROBE REPORTS WHETHER IT GOT THERE. *** That is the whole question a dry run is
            // asked — the original's own is `combat_actor_walkToTargetCell(actor, 1)`, whose non-zero
            // return IS "reachable" (combatGrid_actorCanReachCell @0x2fa36, the bit-1 arm of the move/attack map). This
            // returned a hard-coded false until 2026-09-21, which made `Arrived` unreadable after a
            // probe and left callers to infer reachability from `PathClear` — a different question,
            // true as well for a walk whose every step succeeded and still ran out of movement.
            bool reached = actor.X == destX && actor.Y == destY;
            actor.X = startX;
            actor.Y = startY;
            return new WalkResult(startX, startY, speed, reached, pathClear, hazards);
        }

        return new WalkResult(actor.X, actor.Y, speedRemaining > 0 ? speedRemaining : 0,
            actor.X == destX && actor.Y == destY, pathClear, hazards, shove);
    }

    /// <summary>
    /// The shortest route from one cell to another within <paramref name="maxSteps"/> steps, start excluded,
    /// or null when there is none (Enhanced combat's party moves, owner 2026-10-29: "do shortest path").
    /// </summary>
    /// <remarks>
    /// A breadth-first search over the walker's own step rules, not new ones: eight directions, a cell is
    /// entered when <see cref="CombatGrid.IsBlocked"/> says it may be (walls, pushables and occupied cells
    /// block; crystal and trap ground does not, it fires), and a diagonal between two crystals is not taken
    /// (<see cref="CombatMovement.Step"/>'s <c>ResolveBlockedDiagonal</c>).
    ///
    /// <para><b>Of several shortest routes, the original's.</b> The search runs from the destination; the
    /// route is then built forward, taking at each cell the step the original's walk would take
    /// (<c>sign(dx), sign(dy)</c> after <c>ResolveBlockedDiagonal</c>, diagonal first) whenever that step is
    /// one closer, and otherwise the first closer neighbour in a fixed order. So wherever the greedy walk is
    /// already shortest the route is exactly its route, and it differs only where the walk detours.</para>
    /// </remarks>
    public static List<(int X, int Y)>? ShortestPath(CombatGrid grid, int fromX, int fromY, int toX, int toY,
        int maxSteps) {
        if (grid == null) {
            throw new ArgumentNullException(nameof(grid));
        }
        if (fromX == toX && fromY == toY) {
            return new List<(int X, int Y)>();
        }
        if (!CombatGrid.InBounds(toX, toY) || grid.IsBlocked(toX, toY) || maxSteps <= 0) {
            return null;
        }
        // Steps to the destination, searched backwards: v reaches u when the walker may step v -> u. The
        // mover's own cell is occupied (by the mover) and is still where the route starts.
        var toGo = new Dictionary<(int, int), int> { [(toX, toY)] = 0 };
        var queue = new Queue<(int X, int Y)>();
        queue.Enqueue((toX, toY));
        while (queue.Count > 0 && !toGo.ContainsKey((fromX, fromY))) {
            (int x, int y) = queue.Dequeue();
            int d = toGo[(x, y)];
            if (d >= maxSteps) {
                continue;
            }
            foreach ((int dx, int dy) in Directions) {
                int vx = x - dx, vy = y - dy;
                if (toGo.ContainsKey((vx, vy)) || !CombatGrid.InBounds(vx, vy)
                    || (grid.IsBlocked(vx, vy) && (vx, vy) != (fromX, fromY)) || !CanStep(grid, vx, vy, dx, dy)) {
                    continue;
                }
                toGo[(vx, vy)] = d + 1;
                queue.Enqueue((vx, vy));
            }
        }
        if (!toGo.TryGetValue((fromX, fromY), out int steps) || steps > maxSteps) {
            return null;
        }
        var path = new List<(int X, int Y)>();
        (int cx, int cy) = (fromX, fromY);
        while ((cx, cy) != (toX, toY)) {
            int closer = toGo[(cx, cy)] - 1;
            (int Dx, int Dy) step = (0, 0);
            foreach ((int, int) dir in OriginalsSteps(grid, cx, cy, toX, toY)) {
                if (Closer(dir)) {
                    step = dir;
                    break;
                }
            }
            cx += step.Dx;
            cy += step.Dy;
            path.Add((cx, cy));

            bool Closer((int Dx, int Dy) dir) =>
                (dir.Dx != 0 || dir.Dy != 0) && toGo.TryGetValue((cx + dir.Dx, cy + dir.Dy), out int left)
                && left == closer && CanStep(grid, cx, cy, dir.Dx, dir.Dy);
        }
        return path;
    }

    // The walker's own preference of steps (CombatMovement.Step): straight at the target, diagonal first, with a
    // diagonal between two crystals dropped to one axis (ResolveBlockedDiagonal); then its slides -- for a
    // diagonal the vertical then the horizontal, for an orthogonal step the two diagonals past the obstacle --
    // then every other direction in a fixed order.
    private static IEnumerable<(int Dx, int Dy)> OriginalsSteps(CombatGrid grid, int x, int y, int toX, int toY) {
        int dx = Math.Sign(toX - x), dy = Math.Sign(toY - y);
        if (dx != 0 && dy != 0 && grid.IsCrystal(x + dx, y) && grid.IsCrystal(x, y + dy)) {
            if (grid.IsOccupied(x + dx, y)) {
                dx = 0;
            } else {
                dy = 0;
            }
        }
        yield return (dx, dy);
        if (dx != 0 && dy != 0) {
            yield return (0, dy);
            yield return (dx, 0);
        } else {
            yield return (dx + dy, dy + dx);
            yield return (dx - dy, dy - dx);
        }
        foreach ((int, int) dir in Directions) {
            yield return dir;
        }
    }

    private static readonly (int Dx, int Dy)[] Directions = {
        (1, 0), (-1, 0), (0, 1), (0, -1), (1, 1), (-1, 1), (1, -1), (-1, -1),
    };

    // One step of the walker: the cell must be enterable, and a diagonal may not squeeze between two crystals.
    private static bool CanStep(CombatGrid grid, int x, int y, int dx, int dy) =>
        !grid.IsBlocked(x + dx, y + dy)
        && !(dx != 0 && dy != 0 && grid.IsCrystal(x + dx, y) && grid.IsCrystal(x, y + dy));

    /// <summary>
    /// A thrust's approach by the shortest route (Enhanced combat): to the free orthogonal neighbour of the
    /// target whose shortest route is fewest steps and fits <paramref name="maxSteps"/>; ties go to the
    /// original's own try order (<see cref="MeleeApproach"/>: the side nearest the attacker first). Null
    /// when no neighbour can be reached.
    /// </summary>
    public static List<(int X, int Y)>? ShortestApproach(CombatGrid grid, int fromX, int fromY, int targetX,
        int targetY, int maxSteps) {
        List<(int X, int Y)>? best = null;
        foreach ((int x, int y) in ApproachOrder(fromX, fromY, targetX, targetY)) {
            if (grid.IsBlocked(x, y)) {
                continue;
            }
            List<(int X, int Y)>? path = ShortestPath(grid, fromX, fromY, x, y, maxSteps);
            if (path != null && (best == null || path.Count < best.Count)) {
                best = path;
            }
        }
        return best;
    }

    /// <summary>The target's four orthogonal neighbours in <c>combat_actor_step_to_tgt_adj</c>'s try order
    /// (combat_actor_step_to_tgt_adj @0x5e7b7): the side nearest the attacker first, ties to +x, -x, +y, -y.</summary>
    private static IEnumerable<(int X, int Y)> ApproachOrder(int fromX, int fromY, int targetX, int targetY) {
        (int X, int Y)[] neighbours = {
            (targetX + 1, targetY), (targetX - 1, targetY), (targetX, targetY + 1), (targetX, targetY - 1),
        };
        var best = 0;
        for (var i = 1; i < 4; i++) {
            if (CombatGrid.ChebyshevDistance(fromX, fromY, neighbours[i].X, neighbours[i].Y)
                < CombatGrid.ChebyshevDistance(fromX, fromY, neighbours[best].X, neighbours[best].Y)) {
                best = i;
            }
        }
        int[] order = best switch {
            0 => new[] { 0, 2, 3, 1 },
            1 => new[] { 1, 3, 2, 0 },
            2 => new[] { 2, 0, 1, 3 },
            _ => new[] { 3, 1, 0, 2 },
        };
        foreach (int i in order) {
            yield return neighbours[i];
        }
    }

    /// <summary>
    /// Walks <paramref name="actor"/> along <paramref name="path"/> (start excluded), one cell a step, with
    /// <see cref="Walk"/>'s per-step rules: each tile stepped onto fires its hazard (crystal ground, a tile
    /// trap, a cannon's line), a death stops the walk, and the movement is charged as <see cref="Walk"/>
    /// charges it (the straight-line distance to the end). Enhanced combat's shortest-route walk.
    /// </summary>
    public static WalkResult WalkPath(CombatGrid grid, Combatant actor, IReadOnlyList<(int X, int Y)> path,
        int speed, TrapPuzzle? puzzle = null, Func<int, int, int>? tileTrapDamage = null,
        Action<Combatant, Hazard>? onHazard = null, Func<int, int, bool>? occupiedByLiveCombatant = null,
        List<(int X, int Y)>? trace = null) {
        if (grid == null) {
            throw new ArgumentNullException(nameof(grid));
        }
        if (actor == null) {
            throw new ArgumentNullException(nameof(actor));
        }
        trace?.Add((actor.X, actor.Y));
        var hazards = new List<Hazard>();
        (int destX, int destY) = path.Count > 0 ? path[^1] : (actor.X, actor.Y);
        int speedRemaining = speed - CombatGrid.ChebyshevDistance(actor.X, actor.Y, destX, destY);
        if (actor.WalkedCells.Count == 0 || actor.WalkedCells[^1] != (actor.X, actor.Y)) {
            actor.WalkedCells.Clear();
            actor.WalkedCells.Add((actor.X, actor.Y));
        }
        foreach ((int x, int y) in path) {
            actor.X = x;
            actor.Y = y;
            trace?.Add((x, y));
            actor.WalkedCells.Add((x, y));
            FireTerrainHazard(grid, actor, hazards, tileTrapDamage, onHazard);
            FireCannons(puzzle, actor, hazards, onHazard, occupiedByLiveCombatant);
            if (actor.IsDead) {
                break;
            }
        }
        return new WalkResult(actor.X, actor.Y, speedRemaining > 0 ? speedRemaining : 0,
            actor.X == destX && actor.Y == destY, true, hazards);
    }

    /// <summary>
    /// A thrust's walk into contact: <c>combat_actor_melee_approach</c> (@0x5ea16) and
    /// <c>combat_actor_step_to_tgt_adj</c> (@0x5e7b7).
    /// </summary>
    /// <remarks>
    /// <b>The walk aims at one of the target's four orthogonal neighbours, never at the target's own
    /// cell.</b> Aimed at the occupied cell, the greedy step's slide fallback (moveCombatActorTowardTarget @0x64bc1)
    /// steps round the target and back for the rest of the movement — the "strange path" of
    /// TASK-970.
    /// <list type="number">
    /// <item>The neighbour nearest the attacker (Chebyshev) picks the ORDER, ties to the first of
    /// +x, -x, +y, -y.</item>
    /// <item>The first neighbour in that order that is free and whose dry-run walk with
    /// <paramref name="speed"/> answers non-zero is the destination. The dry run's answer is its
    /// last step's (combat_actor_walkToTargetCell @0x64e9f), so a route that merely runs out of movement still counts.</item>
    /// <item>The real walk gets one step more than the probe (<c>combat_moveStepsRemaining++</c>,
    /// the original's combat_actor_melee_approach @0x5ea16).</item>
    /// </list>
    /// </remarks>
    /// <returns>The walk, or null when no neighbour has a route (the turn is not spent).</returns>
    public static WalkResult? MeleeApproach(CombatGrid grid, Combatant attacker, int targetX,
        int targetY, int speed, TrapPuzzle? puzzle = null,
        Action<Combatant, Hazard>? onHazard = null,
        Func<int, int, bool>? occupiedByLiveCombatant = null, bool probe = false,
        List<(int X, int Y)>? trace = null, Action<Shove>? onShove = null) {
        if (grid == null) {
            throw new ArgumentNullException(nameof(grid));
        }
        if (attacker == null) {
            throw new ArgumentNullException(nameof(attacker));
        }

        (int X, int Y)[] neighbours = {
            (targetX + 1, targetY), (targetX - 1, targetY), (targetX, targetY + 1), (targetX, targetY - 1),
        };
        var best = 0;
        for (var i = 1; i < 4; i++) {
            if (CombatGrid.ChebyshevDistance(attacker.X, attacker.Y, neighbours[i].X, neighbours[i].Y)
                < CombatGrid.ChebyshevDistance(attacker.X, attacker.Y, neighbours[best].X, neighbours[best].Y)) {
                best = i;
            }
        }

        // The original's combat_actor_step_to_tgt_adj @0x5e7b7: the try order for each nearest side, as indexes into `neighbours`.
        int[] order = best switch {
            0 => new[] { 0, 2, 3, 1 },
            1 => new[] { 1, 3, 2, 0 },
            2 => new[] { 2, 0, 1, 3 },
            _ => new[] { 3, 1, 0, 2 },
        };
        foreach (int i in order) {
            (int x, int y) = neighbours[i];
            if (grid.IsBlocked(x, y) || !Walk(grid, attacker, x, y, speed, probe: true).PathClear) {
                continue;
            }
            return Walk(grid, attacker, x, y, speed + 1, probe: probe, puzzle: puzzle,
                onHazard: onHazard, occupiedByLiveCombatant: occupiedByLiveCombatant, trace: trace,
                onShove: onShove);
        }
        return null;
    }

    /// <summary>
    /// Shove the element the step ran into, and step onto the tile it leaves.
    /// </summary>
    /// <remarks>
    /// <b>The push lives HERE, one level above the step primitive, because that is where the
    /// original keeps it.</b> <c>moveCombatActorTowardTarget</c> @0x64bc1 tests the blocked cell for
    /// <c>grid_element_trap_diamond</c> and calls <c>PushTrapElement</c> itself;
    /// <c>CombatMovement.Step</c>'s counterpart never sees a shove. This method is what
    /// <see cref="CombatWalk"/>'s old remark called stopping short of the original's loop.
    ///
    /// <para>Three things the original does that are easy to miss, all kept:</para>
    /// <list type="number">
    /// <item><b>It only shoves when the actor started adjacent to its destination</b> —
    /// <c>combat_walkTargetAdjacent</c>, already computed as <c>adjacentToTarget</c> by the caller
    /// and folded into <see cref="CombatMovement.Step"/>'s decision to report a pushable at all.</item>
    /// <item><b>The actor's position is advanced optimistically and reverted when the push
    /// fails</b>, with <c>UI_ShowPathIsBlocked</c> shown. We never advance it early, so the revert
    /// is simply not stepping — same end state, one fewer way to get it wrong.</item>
    /// <item><b>A successful shove ENDS the move</b> (<c>return 1</c>), it does not spend one step
    /// and walk on. The caller breaks out of the loop either way.</item>
    /// </list>
    ///
    /// <para><b>A probe never shoves.</b> A dry run that moved objects would rearrange the puzzle
    /// for whoever asked "could I get there". The original takes an earlier exit for the same case.
    /// <i>Unverified:</i> it answers 1 there, i.e. reachable, where we leave <c>PathClear</c> false
    /// — the flag it tests is not identified, so this is left as it was rather than changed on a
    /// guess.</para>
    ///
    /// <para><b>The cannon check the original runs afterwards is deliberately not modelled.</b> It
    /// aims at the tile the DIAMOND landed on, not the actor's, and it gets there by standing a
    /// phantom actor on it — so the spell it fires lands on a throwaway and damages nobody
    /// (<c>cannon_fireAtCellViaPhantomActor?</c> @0x2fbac). Routing it through the hazard path would
    /// shoot the WALKER for a cannon aimed at an object. Whether the firing has effects beyond the
    /// damage is an open question on <c>Cast_Spell</c> and is recorded there.</para>
    /// </remarks>
    private static Shove? Shoves(Combatant actor, StepResult step, TrapPuzzle? puzzle,
        bool probe, Func<int, int, bool>? occupiedByLiveCombatant = null) {
        if (probe || puzzle == null) {
            return null;
        }

        int dx = step.X - actor.X;
        int dy = step.Y - actor.Y;
        int elementId = puzzle.ElementAt(step.X, step.Y)?.ElementId ?? 0;
        PushResult result = puzzle.TryPush(step.X, step.Y, dx, dy, out IReadOnlyList<(int X, int Y)> firedRun);
        IReadOnlyList<CannonLine.Shot> cannons = Array.Empty<CannonLine.Shot>();
        // Occupancy is the caller's, exactly as it is for an ordinary step — CombatRuntime puts the
        // combatant back and re-applies through MoveTo. TryPush has already cleared the ELEMENT's
        // tile, which is the puzzle's to own.
        if (result == PushResult.Moved || result == PushResult.CrystalFired) {
            actor.X = step.X;
            actor.Y = step.Y;
        }

        // *** A CANNON FIRES AT A PUSHED CRYSTAL, NOT ONLY AT A PERSON. *** "The cannons fire a
        // single blast each time a person OR CRYSTAL is moved into their path", and "the posts can
        // be deactivated if hit by a cannon's fireball". The shot passes through a transparent
        // crystal and strikes whatever stands beyond, so pushing the CLEAR crystal into a cannon's
        // line is how a board with no safe lane is opened up -- the designed answer to the later
        // puzzles, and one this port had no expression for at all.
        //
        // Only a crystal that came to REST in the line counts: one that landed on crystal ground is
        // already gone (CrystalFired), and there is nothing in the path to shoot at.
        if (result == PushResult.Moved) {
            cannons = FireCannonsAtPushedCrystal(
                puzzle, step.X + dx, step.Y + dy, occupiedByLiveCombatant);
        }

        return new Shove(result, step.X, step.Y, step.X + dx, step.Y + dy, cannons.Count, firedRun, elementId,
            cannons);
    }

    /// <summary>
    /// Every cannon that can now see the crystal fires. Returns the ones that did.
    /// </summary>
    /// <remarks>
    /// <b>This is <c>cannon_fireAtCellViaPhantomActor?(landedX, landedY, -1)</c></b> — the original's moveCombatActorTowardTarget @0x64bc1,
    /// run immediately after <c>PushTrapElement</c> shoves the element. The name is
    /// an old one and it is wrong: nothing about it is pathfinding. It stands a throwaway combatant
    /// on the cell the crystal landed on, scans all four cannon directions
    /// (<c>cannon_fireAtActorInLine?</c> with <c>dest = -1</c>), and fires every cannon that sees it.
    ///
    /// <para><b>The stub takes nothing, but the shot can go on.</b> The shot is
    /// <c>castCombatSpell(stub, 4, 0x14, -2)</c> resolved against that throwaway. At an
    /// opaque diamond (9) it is a hit on the stub, which takes no damage. At the see-through one (10)
    /// it is a miss that flies straight on and strikes the first combatant beyond, unless the ground
    /// stops it (<see cref="ProjectileInterception.FlyOnPast"/>, trap audit #8). The runtime flies it.</para>
    ///
    /// <para><b>The crystal survives the shot</b> and can be pushed again. What destroys it is
    /// landing on crystal GROUND, where <c>PushTrapElement</c> sets its tile to
    /// 0xff — the "disintegrates any crystal pushed between them" rule, and a different one.</para>
    /// </remarks>
    private static IReadOnlyList<CannonLine.Shot> FireCannonsAtPushedCrystal(TrapPuzzle? puzzle, int x, int y,
        Func<int, int, bool>? occupiedByLiveCombatant) {
        if (puzzle == null || !CombatGrid.InBounds(x, y)) {
            return Array.Empty<CannonLine.Shot>();
        }

        return CannonLine.ShotsOn(puzzle, x, y, occupiedByLiveCombatant);
    }

    private static void FireTerrainHazard(CombatGrid grid, Combatant actor, List<Hazard> hazards,
        Func<int, int, int>? tileTrapDamage, Action<Combatant, Hazard>? onHazard) {
        CombatTerrain terrain = grid.TerrainAt(actor.X, actor.Y);
        Hazard hazard;

        switch (terrain) {
            case CombatTerrain.Crystal:
                // The sweep either side of this is a visual: the run is flipped to a lit kind and
                // straight back, so nothing reads it in between. Only the damage lands, and the
                // ground is NOT consumed — crossing it again hurts again.
                hazard = new Hazard(HazardKind.CrystalGround, actor.X, actor.Y, CrystalDamage,
                    actor.X, actor.Y);
                break;

            case CombatTerrain.Trap:
                // *** ONE-SHOT, unlike the crystal. *** The trigger clears the tile's effect, so the
                // tile is spent. Opposite persistence to crystal ground, on the same switch.
                //
                // *** THE DAMAGE IS THE CELL'S OWN TIMER. *** triggerTileHazardOnActor reads
                // GetGridCellValue at the actor's cell and hands that number straight to
                // applyDamageToActor — the countdown IS the charge. So a Gambit of the Eight
                // cast at 18 lays a 180-point mine and one cast at 2 lays a 20-point one, which is
                // what SPELLDOC means by "Damage: Variable". Nothing extracted it before, so every
                // trap dealt 0; the caller override stays for tests that want a fixed number.
                int damage = tileTrapDamage?.Invoke(actor.X, actor.Y)
                    ?? grid.EffectTimerAt(actor.X, actor.Y);
                hazard = new Hazard(HazardKind.TileTrap, actor.X, actor.Y, damage, actor.X, actor.Y);
                // Both halves, as the original does: apply_to_combat_grid_cell(x, y, 0, -1) clears
                // the kind AND the countdown. Clearing only the terrain leaves a live timer on an
                // Open cell, which the decay tick would then age for nothing.
                grid.SetTileEffect(actor.X, actor.Y, CombatTerrain.Open, CombatGrid.NoEffect);
                break;

            default:
                return;
        }

        hazards.Add(hazard);
        onHazard?.Invoke(actor, hazard);
    }

    private static void FireCannons(TrapPuzzle? puzzle, Combatant actor, List<Hazard> hazards,
        Action<Combatant, Hazard>? onHazard, Func<int, int, bool>? occupiedByLiveCombatant) {
        if (puzzle == null) {
            return;
        }

        foreach (CannonLine.Shot shot in
                 CannonLine.ShotsOn(puzzle, actor.X, actor.Y, occupiedByLiveCombatant)) {
            var hazard = new Hazard(HazardKind.CannonShot, actor.X, actor.Y, 0, shot.X, shot.Y);
            hazards.Add(hazard);
            onHazard?.Invoke(actor, hazard);
        }
    }
}
