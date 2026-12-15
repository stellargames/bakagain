namespace GameData.Resources.Combat;

/// <summary>
/// The arena's animation slots a run is played in (<c>startCreatureBitmapAnimation</c>'s sprite id). Each
/// creature's COMBAT.TBL entry carries one mesh per slot (its RuntimeFlagsIndex), whose faces are the
/// slot's pictures.
/// </summary>
public static class CombatAnimSlot {
    /// <summary>The melee swing — combat_actor_play_anim_sprite3, @0x5eeeb.</summary>
    public const int Swing = 3;

    /// <summary>The melee thrust — combat_actor_play_anim_sprite4, @0x5eeca.</summary>
    public const int Thrust = 4;

    /// <summary>A ranged kind's wind-up — combat_actor_play_ranged_windup, @0x5ef51.</summary>
    /// <summary>The crossbow pose before a shot (combat_actor_anim7_field2_var, @0x5edbd).</summary>
    public const int Crossbow = 7;

    public const int Windup = 8;

    /// <summary>A cast's swing — combat_actor_play_slot9_gesture?, @0x5ef93.</summary>
    public const int CastSwing = 9;

    /// <summary>
    /// Which of the creature's three bitmaps a slot draws from (COMBAT.TBL's SpriteKeys index):
    /// slots 0-1 the first, 3-6 the second, 7-9 the third (prepareCreatureAnimSet,
    /// @0x5ce0a).
    /// </summary>
    public static int BitmapOf(int slot) => slot >= 7 ? 2 : slot >= 3 ? 1 : 0;
}
