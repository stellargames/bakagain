namespace GameData.Resources.Layout;

/// <summary>
/// Tuning for the overhead map's pointer controls (drag to pan, pinch and wheel zoom, twist and
/// right-drag to turn). Fractions and rates only; the defaults are the shipped values.
/// </summary>
public sealed class EnhancedMapLayout
{
    /// <summary>How far the view may be dragged off the party: the party stays this far inside the view's half-extent.</summary>
    public float PanLimitFraction { get; set; } = 0.85f;

    /// <summary>How quickly the shown height eases to the zoom step (per second; higher is snappier).</summary>
    public float ZoomEaseRate { get; set; } = 12f;

    /// <summary>The finger-distance ratio a pinch must change by to take one zoom step.</summary>
    public float PinchStepRatio { get; set; } = 1.25f;

    /// <summary>The share of a full turn one right-drag across the whole view turns the map.</summary>
    public float TurnPerViewWidth { get; set; } = 0.5f;

    /// <summary>How many movement cells around the party the above-ground fog of war clears (TASK-873): about
    /// what the haze lets you see.</summary>
    public int FogRevealRadiusCells { get; set; } = 6;

    /// <summary>A map note pin's size, as a share of the map view's height (TASK-873).</summary>
    public float NotePinSizeFraction { get; set; } = 0.05f;

    /// <summary>How long a touch must be held still on the map to place a note.</summary>
    public float NoteLongPressSeconds { get; set; } = 0.5f;

    /// <summary>How far, as a share of the view's height, a press may wander and still count as held still.</summary>
    public float NotePressSlopFraction { get; set; } = 0.015f;

    /// <summary>The note editor's size, as shares of the map view.</summary>
    public float NoteEditorWidthFraction { get; set; } = 0.62f;

    public float NoteEditorHeightFraction { get; set; } = 0.42f;

    /// <summary>The note text and button font size, as a share of the map view's height.</summary>
    public float NoteFontFraction { get; set; } = 0.035f;
}
