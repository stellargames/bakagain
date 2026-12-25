namespace GameData.Resources.Combat;

using System;
using GameData.Resources.Layout;

/// <summary>
/// The Enhanced combat camera's pose: an eye orbiting the board's centre (TASK-972 phase 1).
/// Engine-free and in the party-relative frame of <see cref="CombatArenaPlacement"/> (X across,
/// Y away, before the party's heading), in world units; the Unity driver rotates and places it.
/// Yaw 0 looks along +Y; yaw grows toward +X.
/// </summary>
public sealed class ArenaOrbit {
    private readonly EnhancedCombatLayout _layout;
    private readonly (double X, double Y) _centre;
    private (double X, double Y) _focus, _glideFrom, _glideTo;
    private double _glideSeconds, _glideElapsed;
    private readonly double _startYaw, _startPitch, _startZoom;
    private double _startDistance;
    private double _zoom;
    private bool _farthest;   // chosen, not reached because a refit pulled a close view in

    /// <param name="distance">The whole-board fit: zoom 1, and the farthest the camera may go.</param>
    /// <param name="startZoom">Where the fight opens and Reset returns to, as a factor of <paramref name="distance"/>.</param>
    public ArenaOrbit(EnhancedCombatLayout layout, (double X, double Y) boardCentre,
        double startYawDegrees, double startPitchDegrees, double distance, double startZoom = 1, bool trap = false) {
        _layout = layout;
        IsTrap = trap;
        _centre = _focus = boardCentre;
        _startYaw = YawDegrees = startYawDegrees;
        // Clamped here, not only on Drag: an out-of-range start would otherwise jump on the first drag.
        _startPitch = PitchDegrees = Math.Clamp(startPitchDegrees, layout.PitchMinDegrees, layout.PitchMaxDegrees);
        _startDistance = distance;
        _zoom = _startZoom = Math.Clamp(startZoom, layout.ZoomMin, layout.ZoomMax);
        _farthest = _zoom >= layout.ZoomMax;
        PitchFloorDegrees = layout.PitchMinDegrees;
    }

    /// <summary>The lowest pitch a drag may reach; the driver sets it from the lens
    /// (<see cref="EnhancedCombatLayout.HorizonFromTop"/>). Starts at the layout's minimum.</summary>
    public double PitchFloorDegrees { get; set; }

    /// <summary>A trap board: the yaw is held near the start and quarter turns do nothing.</summary>
    public bool IsTrap { get; }

    public double YawDegrees { get; private set; }
    public double PitchDegrees { get; private set; }
    public double Distance => _startDistance * _zoom;
    /// <summary>
    /// What the camera turns around: the board's centre at the farthest zoom (the whole board in view),
    /// leaning toward <see cref="Focus"/> as it comes closer, onto it at the closest -- so a close view
    /// shows the acting hero rather than the board's empty middle.
    /// </summary>
    public (double X, double Y) Centre => CentreFocusedOn(_focus);

    /// <summary>What <see cref="Centre"/> would be at this zoom with the focus on <paramref name="focus"/>.</summary>
    public (double X, double Y) CentreFocusedOn((double X, double Y) focus) {
        double t = _layout.ZoomMax > _layout.ZoomMin
            ? Math.Clamp((_layout.ZoomMax - _zoom) / (_layout.ZoomMax - _layout.ZoomMin), 0, 1) : 0;
        if (IsTrap) {
            // A trap's farthest zoom frames the width only, so along the board the view follows the focus at
            // every zoom, never back past the middle (owner, round 6: the far rows were out of reach).
            return (_centre.X + ((focus.X - _centre.X) * t), Math.Max(focus.Y, _centre.Y));
        }
        return t == 0 ? _centre : (_centre.X + ((focus.X - _centre.X) * t), _centre.Y + ((focus.Y - _centre.Y) * t));
    }

    /// <summary>The middle of the playable board: what the camera turns around at the farthest zoom.</summary>
    public (double X, double Y) BoardMiddle => _centre;

    /// <summary>
    /// The whole-board distance for the pose as it is now: zoom 1, and the farthest the camera may go. It moves
    /// with the yaw, the pitch and the window, so the driver refits it after each of them. A close view
    /// keeps its own distance (it must not drift in and out while orbiting), pulled in when it is past the new
    /// limit; a view at the farthest zoom stays there, so the whole board stays in view.
    /// </summary>
    public void Refit(double wholeBoardDistance) {
        if (wholeBoardDistance > 0) {
            double distance = _farthest ? double.MaxValue : Distance;
            _startDistance = wholeBoardDistance;
            _zoom = Math.Clamp(distance / wholeBoardDistance, _layout.ZoomMin, _layout.ZoomMax);
        }
    }

    /// <summary>Where a close view leans now (see <see cref="Focus"/>).</summary>
    public (double X, double Y) FocusPoint => _focus;

    /// <summary>
    /// Moves the focus by (<paramref name="right"/>, <paramref name="forward"/>) as the camera sees them: right
    /// across the screen and forward away from the eye, along the ground (board frame).
    /// </summary>
    public (double X, double Y) PanTarget(double right, double forward) {
        double yaw = YawDegrees * Math.PI / 180;
        (double fx, double fy) = (Math.Sin(yaw), Math.Cos(yaw));
        return (_focus.X + (right * fy) + (forward * fx), _focus.Y - (right * fx) + (forward * fy));
    }

    /// <summary>The point a close view centres on (the acting hero's cell), in the board's frame.</summary>
    public void Focus((double X, double Y) point) {
        _focus = _glideTo = point;
        _glideSeconds = 0;
    }

    /// <summary>Starts a glide of the focus from where it is now to <paramref name="point"/>; <see cref="Advance"/>
    /// moves it, eased in and out (smoothstep). A glide of 0 seconds or less is <see cref="Focus"/>.</summary>
    public void GlideFocus((double X, double Y) point, double seconds) {
        if (seconds <= 0) {
            Focus(point);
            return;
        }
        _glideFrom = _focus;
        _glideTo = point;
        _glideSeconds = seconds;
        _glideElapsed = 0;
    }

    /// <summary>Moves a running glide on by <paramref name="seconds"/>; false once it has arrived (or none runs).</summary>
    public bool Advance(double seconds) {
        if (_glideSeconds <= 0) {
            return false;
        }
        _glideElapsed += seconds;
        double t = Math.Clamp(_glideElapsed / _glideSeconds, 0, 1);
        double e = t * t * (3 - (2 * t));
        _focus = (_glideFrom.X + ((_glideTo.X - _glideFrom.X) * e), _glideFrom.Y + ((_glideTo.Y - _glideFrom.Y) * e));
        if (t >= 1) {
            _glideSeconds = 0;
            return false;
        }
        return true;
    }

    /// <summary>The middle of the PLAYABLE cells: an underground fight's blocked rows are not the board.
    /// <paramref name="lastRow"/>, when given, ends the board there (a trap's exit row).</summary>
    public static (double X, double Y) BoardCentre(int cellSize, bool underground, int lastRow = -1) {
        lastRow = LastRow(underground, lastRow);
        (int a0, int y0) = CombatArenaPlacement.CellOffset(0, 0, cellSize);
        (int a1, int y1) = CombatArenaPlacement.CellOffset(CombatGrid.Width - 1, lastRow, cellSize);
        return ((a0 + a1) / 2.0, (y0 + y1) / 2.0);
    }

    /// <summary>The outer corners of the PLAYABLE cells, in the same frame as <see cref="BoardCentre"/>.</summary>
    public static (double X, double Y)[] BoardCorners(int cellSize, bool underground, int lastRow = -1) {
        lastRow = LastRow(underground, lastRow);
        double half = cellSize / 2.0;
        (int a0, int y0) = CombatArenaPlacement.CellOffset(0, 0, cellSize);
        (int a1, int y1) = CombatArenaPlacement.CellOffset(CombatGrid.Width - 1, lastRow, cellSize);
        return new[] { (a0 - half, y0 - half), (a1 + half, y0 - half), (a0 - half, y1 + half), (a1 + half, y1 + half) };
    }

    private static int LastRow(bool underground, int lastRow) {
        int playable = (underground ? CombatGrid.UndergroundPlayableRows : CombatGrid.Height) - 1;
        return lastRow < 0 ? playable : Math.Min(lastRow, playable);
    }

    /// <summary>The pose that sees the board from an eye at (<paramref name="eyeX"/>, <paramref name="eyeY"/>,
    /// <paramref name="eyeHeight"/>), the board's centre taken at ground level.</summary>
    public static ArenaOrbit From(EnhancedCombatLayout layout, (double X, double Y) boardCentre,
        double eyeX, double eyeY, double eyeHeight) {
        double dx = boardCentre.X - eyeX, dy = boardCentre.Y - eyeY;
        double horizontal = Math.Sqrt((dx * dx) + (dy * dy));
        return new ArenaOrbit(layout, boardCentre,
            Math.Atan2(dx, dy) * 180 / Math.PI,
            Math.Atan2(eyeHeight, horizontal) * 180 / Math.PI,
            Math.Sqrt((horizontal * horizontal) + (eyeHeight * eyeHeight)));
    }

    /// <summary>Turned, tilted or zoomed since the start or the last <see cref="Reset"/>: Reset would do something.</summary>
    public bool Moved => YawDegrees != _startYaw || PitchDegrees != _startPitch || _zoomed;

    private bool _zoomed;   // not _zoom != _startZoom: a refit moves _zoom without the player

    public void Drag(double dxPixels, double dyPixels) {
        YawDegrees += dxPixels * _layout.OrbitDegreesPerPixel;
        if (IsTrap) {
            YawDegrees = Math.Clamp(YawDegrees, _startYaw - _layout.TrapYawLimitDegrees, _startYaw + _layout.TrapYawLimitDegrees);
        }
        PitchDegrees = Math.Clamp(PitchDegrees + (dyPixels * _layout.OrbitDegreesPerPixel),
            Math.Min(PitchFloorDegrees, _layout.PitchMaxDegrees), _layout.PitchMaxDegrees);
    }

    /// <summary>Multiplies the distance by <paramref name="factor"/>, within the layout's zoom limits.</summary>
    public void Zoom(double factor) {
        double before = _zoom;
        _zoom = Math.Clamp(_zoom * factor, _layout.ZoomMin, _layout.ZoomMax);
        _zoomed |= _zoom != before;
        _farthest = _zoom >= _layout.ZoomMax;
    }

    public void Reset() {
        YawDegrees = _startYaw;
        PitchDegrees = _startPitch;
        _zoom = _startZoom;
        _zoomed = false;
        _farthest = _zoom >= _layout.ZoomMax;
    }

    public void TurnQuarter(int direction) {
        if (!IsTrap) {
            YawDegrees += 90 * Math.Sign(direction);
        }
    }

    public (double X, double Y, double Height) EyePosition() {
        double yaw = YawDegrees * Math.PI / 180, pitch = PitchDegrees * Math.PI / 180;
        double horizontal = Distance * Math.Cos(pitch);
        (double cx, double cy) = Centre;
        return (cx - (horizontal * Math.Sin(yaw)), cy - (horizontal * Math.Cos(yaw)),
            Distance * Math.Sin(pitch));
    }
}
