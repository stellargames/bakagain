namespace GameData.Resources.Animation;

/// <summary>A pixel rectangle on a sprite sheet. Engine-free (not UnityEngine.RectInt).</summary>
public readonly record struct SheetRect(int X, int Y, int W, int H);

/// <summary>A pixel size.</summary>
public readonly record struct SheetSize(int W, int H);
