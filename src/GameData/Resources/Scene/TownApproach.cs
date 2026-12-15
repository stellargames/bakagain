namespace GameData.Resources.Scene;

using System;
using System.Collections.Generic;
using GameData.Resources.World;

/// <summary>
/// Where a town or background trigger puts the party before its scene opens —
/// <c>approachWalkToScenePosition</c> (ovr180 @0x6dc6a).
///
/// <para>Every shipped <c>DEF_TOWN</c> record asks for this, so it is the normal way a location is
/// entered rather than a special case.</para>
/// </summary>
public static class TownApproach {
    /// <summary>The sub-tile cell east of the tile's edge, from the record's packed offset.</summary>
    /// <remarks>
    /// <b>The offset is two bytes in one field</b> — X low, Y high — like several other fields in
    /// this data. Reading it as a single number sends the party to a cell that does not exist.
    /// </remarks>
    public static int SubTileX(int approachTileOffset) => approachTileOffset & 0xFF;

    /// <inheritdoc cref="SubTileX"/>
    public static int SubTileY(int approachTileOffset) => (approachTileOffset >> 8) & 0xFF;

    /// <summary>
    /// Where the approach walk STARTS, and where the party is left when the location closes.
    /// </summary>
    /// <param name="currentTileX">The tile the party is standing on when the trigger fires.</param>
    /// <param name="currentTileY">As <paramref name="currentTileX"/>.</param>
    /// <param name="approachTileOffset">The record's packed sub-tile offset.</param>
    /// <remarks>
    /// <b>The destination is relative to the party, not absolute.</b> The routine reads the party's
    /// current tile and combines it with the record's sub-tile offsets, so one record serves every
    /// tile its trigger covers — a town gate spanning several tiles walks you to the same spot
    /// <i>within whichever tile you stepped on</i>. Treating the offset as a world position would
    /// send the party to the corner of the map.
    ///
    /// <para>Centred within the sub-cell, via <see cref="WorldPlacement.CentreOf"/> — the same
    /// placement rule as a chapter start or a teleport arrival.</para>
    /// </remarks>
    public static (long X, long Y) DestinationOf(int currentTileX, int currentTileY, int approachTileOffset) => (
        WorldPlacement.CentreOf(currentTileX, SubTileX(approachTileOffset)),
        WorldPlacement.CentreOf(currentTileY, SubTileY(approachTileOffset)));

    /// <summary>
    /// <b>The party turns to face the destination heading before it starts moving.</b>
    /// </summary>
    /// <remarks>
    /// The routine writes the record's heading straight into the camera rotation and only then runs
    /// the travel loop, so the approach is a walk in a fixed direction rather than a turn-as-you-go.
    /// It is NOT what the party is left facing — see <see cref="FacingAfter"/>.
    ///
    /// <para><b>Deliberately callerless.</b> A pinned fact about the approach's order; the remark above says what it decides.</para>
    /// </remarks>
    public static bool HeadingIsSetBeforeWalking => true;

    /// <summary>
    /// <b>The party is left facing AWAY from the door</b> — the record's heading plus 180°.
    /// </summary>
    /// <remarks>
    /// <c>approachWalkToScenePosition</c> @0x6ddc2 puts the camera back at the destination and
    /// writes <c>heading + 0x8000</c> into its yaw before the scene runs (approachWalkToScenePosition @0x6dc6a), so
    /// leaving the location the party looks back the way it came. Measured in the original
    /// (2026-10-02): LaMut's <c>def_town:0</c>, heading 0x4000 (west), leaves it facing east, 0xC000.
    /// </remarks>
    public static short FacingAfter(int heading) => unchecked((short)(heading + 0x8000));

    /// <summary>
    /// <b>Underground, the approach walks in half-size steps.</b>
    /// </summary>
    /// <remarks>
    /// The step is halved when the zone is an underground one, so the same record takes twice as many
    /// steps below ground. It changes only the pacing of the walk, not where it ends.
    /// </remarks>
    public static int StepFor(int step, bool underground) => underground ? step >> 1 : step;

    /// <summary>
    /// The cells the approach walk passes, from the record's cell to where the road ends.
    /// </summary>
    /// <remarks>
    /// <c>approachWalkToScenePosition</c> (@0x6dc6a) puts the camera on the record's cell with
    /// the record's heading, then loops <c>TryAutoTravelStep</c> — the follow-road step
    /// (TryAutoTravelStep @0x71fbc) — until it refuses, turning at each cell centre the way
    /// <c>worldMove_sweepAdjacentCells</c> says. So the walk is road travel, and it is built from
    /// <see cref="RoadTravel"/>'s own rules. Every step from a centre lands on the next centre, so the
    /// cell list is the path at any step size; the step only sets the pace (<see cref="SecondsFor"/>).
    /// <para>Each point carries the heading the walk LEAVES it on. A fork keeps the heading (the
    /// sweep returns 0), so the walk stops there unless the road also runs straight on.</para>
    /// </remarks>
    public static List<(int X, int Y, ushort Heading)> WalkPath(int x, int y, ushort heading,
        Func<int, int, bool> isRoadAt) {
        var path = new List<(int X, int Y, ushort Heading)> { (x, y, heading) };
        // ponytail: the original has no limit and would spin on a road that loops; no shipped
        // approach does, so this only keeps a modded one from hanging the game.
        for (int i = 0; i < MaxWalkCells; i++) {
            if (!RoadTravel.IsCompassHeading(heading) || !RoadTravel.IsOnLatticeLine(heading, x, y)) {
                break;
            }
            (int px, int py) = RoadTravel.ProbeOrigin(x, y, heading);
            if (!RoadTravel.ProbeAdjacentCell(px, py, heading, isRoadAt)) {
                break;
            }
            (int dx, int dy) = RoadTravel.AxisOffset(heading, RoadTravel.CellSize);
            x += dx;
            y += dy;
            if (RoadTravel.FindContinuation(x, y, heading, false, isRoadAt, out ushort turn) == RoadSweep.Turn) {
                heading = turn;
            }
            path.Add((x, y, heading));
        }
        return path;
    }

    private const int MaxWalkCells = 1000;

    /// <summary>
    /// Seconds one frame of the walk takes on screen.
    /// </summary>
    /// <remarks>
    /// The original renders one overhead frame per step and per turn increment and has no clock in
    /// the loop (approachWalkToScenePosition @0x6dc6a, the original's HandleMoveEvent @0x71aae), so its pace is the machine's. What does not
    /// depend on the machine is what a frame costs against a held step in the world loop, which the
    /// port already paces at 8.84 steps a second (<c>ClassicMovementDriver.RepeatStepsPerSecond</c>,
    /// TASK-431). Measured on one Spice86 run (t926 SAVE01, TASK-965): an approach frame cost 0.664M
    /// cycles and a held step 1.164M, so a frame is 0.570 of a step: 0.0645 s. LaMut's walk is 52
    /// frames, 3.35 s. (Until TASK-965 this was 0.23 s a step from a wall-clock capture, 5.9 s.)
    /// </remarks>
    public const double SecondsPerFrame = 0.0645;

    /// <summary>The walk's frames: the first and last (approachWalkToScenePosition @0x6dc6a), one per world step,
    /// and one per <paramref name="turnStride"/> of each bend (<c>HandleMoveEvent</c>).</summary>
    /// <param name="step">The world step, already through <see cref="StepFor"/>.</param>
    /// <param name="turnStride">The Preferences turn angle (<c>g_nWorldGridStride</c>); 0 turns at once.</param>
    public static int FramesFor(List<(int X, int Y, ushort Heading)> path, int step, int turnStride) {
        if (step <= 0) {
            return 0;
        }
        int frames = 2 + ((path.Count - 1) * StepsPerCell(step));
        for (int i = 1; i < path.Count; i++) {
            frames += TurnFrames(path[i - 1].Heading, path[i].Heading, turnStride);
        }
        return frames;
    }

    /// <summary>The longest the walk may take on screen (TASK-1020, owner 2026-11-01). At Small step and
    /// Small turn LaMut's walk is 154 frames, 10 s at <see cref="SecondsPerFrame"/>; past this the frames
    /// are drawn faster instead.</summary>
    public const double MaxSeconds = 3.0;

    /// <summary>What one turn frame costs on screen against a step frame (TASK-1020). At Large step a cell
    /// is one frame and a 45-degree bend at Small turn eight, so at full weight the walk spent most of its
    /// time turning on the spot.</summary>
    public const double TurnFrameWeight = 0.5;

    /// <summary>The walk's length in beats, the unit <see cref="PoseAt"/> takes: <see cref="FramesFor"/>
    /// with each turn frame weighted by <see cref="TurnFrameWeight"/>.</summary>
    public static double BeatsFor(List<(int X, int Y, ushort Heading)> path, int step, int turnStride) {
        if (step <= 0) {
            return 0;
        }
        double beats = 2 + ((path.Count - 1) * StepsPerCell(step));
        for (int i = 1; i < path.Count; i++) {
            beats += TurnBeats(path[i - 1].Heading, path[i].Heading, turnStride);
        }
        return beats;
    }

    /// <summary>Seconds a beat takes: <see cref="SecondsPerFrame"/>, or less when the walk would
    /// otherwise outlast <see cref="MaxSeconds"/>.</summary>
    public static double SecondsPerBeat(double beats) => beats <= 0 ? SecondsPerFrame : Math.Min(SecondsPerFrame, MaxSeconds / beats);

    /// <summary>How long the walk lasts.</summary>
    public static double SecondsFor(List<(int X, int Y, ushort Heading)> path, int step, int turnStride) {
        double beats = BeatsFor(path, step, turnStride);
        return beats * SecondsPerBeat(beats);
    }

    /// <summary>The walk's position and heading <paramref name="beats"/> beats into it: a hold
    /// frame, then per cell the steps there and the turn at its centre, then a hold frame. The turn is
    /// eased through its beats rather than held a stride at a time (TASK-1020).</summary>
    public static (int X, int Y, ushort Heading) PoseAt(List<(int X, int Y, ushort Heading)> path,
        int step, int turnStride, double beats) {
        beats -= 1;   // the first frame, drawn before the first step
        int perCell = StepsPerCell(Math.Max(1, step));
        for (int i = 1; i < path.Count; i++) {
            (int ax, int ay, ushort heading) = path[i - 1];
            (int bx, int by, ushort next) = path[i];
            if (beats < perCell) {
                double t = Math.Max(0, beats) / perCell;
                return ((int)Math.Round(ax + ((bx - ax) * t)), (int)Math.Round(ay + ((by - ay) * t)), heading);
            }
            beats -= perCell;
            double turn = TurnBeats(heading, next, turnStride);
            if (beats < turn) {
                int delta = unchecked((short)(next - heading));
                return (bx, by, unchecked((ushort)(heading + (int)Math.Round(delta * beats / turn))));
            }
            beats -= turn;
        }
        return path[path.Count - 1];
    }

    private static double TurnBeats(ushort from, ushort to, int turnStride) => TurnFrames(from, to, turnStride) * TurnFrameWeight;

    private static int StepsPerCell(int step) => Math.Max(1, RoadTravel.CellSize / step);

    private static int TurnFrames(ushort from, ushort to, int turnStride) =>
        turnStride <= 0 ? 0 : Math.Abs((int)unchecked((short)(to - from))) / turnStride;
}
