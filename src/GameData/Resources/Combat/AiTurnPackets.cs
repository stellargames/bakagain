namespace GameData.Resources.Combat;

using System.Collections.Generic;

/// <summary>
/// The six AI turn entry points and the target filter each one asks for —
/// <c>monster_castSpell_targetMode0</c> and its five <c>combat_ai_turn_packet_*</c> siblings
/// (monster_castSpell_targetMode0 @0x65cb9).
///
/// <para>Each is a one-line wrapper around <c>monster_castSpellAtSelectedTarget(actor, 6, N)</c>. That makes
/// two things concrete which were previously guesses.</para>
/// </summary>
public static class AiTurnPackets {
    /// <summary>
    /// <b>THIS WRAPPER FAMILY's target search radius — not the AI's.</b>
    /// </summary>
    /// <remarks>
    /// Every one of the six <c>monster_castSpellAtSelectedTarget</c> wrappers passes 6 as
    /// <c>combat_selectTargetByMode</c>'s <c>max_distance</c>, and this is that value.
    ///
    /// <para><b>It was documented here as "the AI's target search radius is a constant 6", which is
    /// true of these six wrappers and of nothing else.</b> Two other families were named later and
    /// pass different numbers — melee sweeps 100, a crossbow shot sweeps 10, and only the "anyone"
    /// variants fall back to 6. Use <see cref="CombatAi.SearchRadiusFor"/>, which knows all three;
    /// reading this constant as the AI's radius is what put a resolver-wide 12 into the game.</para>
    ///
    /// <para><b>It is not the grid's reach.</b> The arena is 8 x 13, so a monster simply cannot see a
    /// target on the far side — a port that passed the grid diagonal instead would have monsters
    /// engaging across the whole field.</para>
    /// <para><b>Deliberately callerless.</b> Superseded by CombatAi.SearchRadiusFor, which knows all three radii.</para>
    /// </remarks>
    public const int TargetSearchRadius = 6;

    /// <summary>
    /// Which <see cref="TargetRole"/> each wrapper selects, in wrapper order.
    /// </summary>
    /// <remarks>
    /// The wrappers pass filter values 0 through 5, which map straight onto our enum — it was
    /// numbered from the same source. <b><see cref="TargetRole.Disengaged"/> (6) is reached by no
    /// wrapper at all</b>, so nothing in the AI's ordinary turn asks for a target whose own quarry
    /// just died; that filter must be reached some other way, if at all.
    /// </remarks>
    public static readonly IReadOnlyList<TargetRole> RoleByPacket = new[] {
        TargetRole.Anyone,               // monster_castSpell_targetMode0          -> 0
        TargetRole.Spellcaster,          // monster_castSpell_targetMode1   -> 1
        TargetRole.Wounded,              // monster_castSpell_targetMode2   -> 2
        TargetRole.MissileCapable,       // monster_castSpell_targetMode3   -> 3
        TargetRole.Engaged,              // monster_castSpell_targetMode4   -> 4
        TargetRole.TargetingTheLeader,   // monster_castSpell_targetMode5   -> 5
    };

    /// <summary>How many distinct turn packets exist.</summary>
    /// <remarks><b>Deliberately callerless.</b> Restates RoleByPacket's length.</remarks>
    public const int PacketCount = 6;

    /// <summary>The role a packet index selects.</summary>
    public static TargetRole RoleFor(int packet) =>
        packet >= 0 && packet < RoleByPacket.Count ? RoleByPacket[packet] : TargetRole.Anyone;

    /// <summary>
    /// Whether a role is reachable through the ordinary turn packets.
    /// </summary>
    /// <remarks><b>Deliberately callerless.</b> A check on RoleByPacket, used by tests to show Disengaged is reached by no packet.</remarks>
    public static bool IsReachableFromAPacket(TargetRole role) {
        for (var i = 0; i < RoleByPacket.Count; i++) {
            if (RoleByPacket[i] == role) {
                return true;
            }
        }
        return false;
    }
}
