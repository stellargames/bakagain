namespace GameData.Resources.World;

/// <summary>
/// Whether the party may make camp where it stands — the gate at the top of <c>UI_Encamp</c>
/// (<c>UI_Encamp</c> @0x703d0).
/// </summary>
/// <remarks>
/// <b>The camp screen does not open at all when something is watching.</b> The original's first act
/// is <c>if (anyHostileActorInView_impl()) ExecuteDialog(0x65, 1);</c> — it plays "Something
/// moved. <i>On second thought, let's not sleep here</i>" and returns, so there is no dial, no rest
/// and no time passed. A port that opens the panel regardless lets the party bed down beside a
/// monster.
///
/// <para><b>Measured 2026-09-12, and the consequence is not cosmetic.</b> Same save
/// (<c>dir.G01/SAVE13</c>, the party already short of rations) camped in both games: the original
/// refused with dialog 101, ours rested and came out at 7/55, 3/40 and 27/60 health with zero
/// stamina across the party and no food left. The refusal is what stops that.</para>
///
/// <para><b>What counts as watching:</b> <c>anyHostileActorInView_impl</c> rebuilds the visible-entry
/// list and returns 1 for the first entry that is an encounter actor
/// (<c>shapeId == gidEntityCount</c>) whose state kind is 3 —
/// <c>worldItemIsHostileActor</c>, which is <see cref="EncounterObjectStates.KindRoaming"/>.
/// A standing guard or a corpse does not stop you sleeping; something on the move does.</para>
///
/// <para><b>Underground the sight range is capped ON TOP of the list's own reach.</b>
/// The original's anyHostileActorInView_impl @0x44515 is <c>if (zoneLocation != 2 || *plDist &lt;= 0x2134)</c>, so in a dungeon only an
/// actor within <see cref="UndergroundSightRange"/> counts. Above ground "anything the scan listed"
/// still applies — but the scan's list is itself distance-filtered as it is built, which is
/// <see cref="VisibleListRange"/>. Reading that sentence as "no limit above ground" is what made the
/// port refuse a camp on open road (TASK-499).</para>
/// </remarks>
public static class CampRefusal {
    /// <summary>The DDX record played instead of opening the camp screen — <c>0x65</c>.</summary>
    public const uint WatchedDialogId = 0x65;

    /// <summary>How far a dungeon's scan sees an encounter actor — <c>0x2134</c>.</summary>
    public const int UndergroundSightRange = 0x2134;

    /// <summary>
    /// How far the VISIBLE LIST itself reaches for an encounter actor above ground — <b>18750</b>.
    /// </summary>
    /// <remarks>
    /// <b>The check scans a list that was already distance-filtered as it was built.</b>
    /// <c>cullTileItemsByDrawDistance</c> / <c>cullSpecialItemsByDrawDistance</c> append an entry only when
    /// <c>metric &lt; filterDrawDistances_43[shape.kind]</c>, so "anything the scan listed" is not "anything
    /// in the chunk" — and walking the chunk instead made the port refuse a camp on open road where
    /// the original camps. TASK-499.
    ///
    /// <para><b>Measured, not assumed</b>, on the running original 2026-09-13: parked the party at a
    /// series of distances from a placed shade in zone 3 and asked the game itself (click Encamp,
    /// then read the list the check just rebuilt). It is in view at an octagonal distance of
    /// <b>18749</b> and out of view at <b>18750</b> — a strict <c>&lt;</c> against exactly one of
    /// FILTER.DAT's level-0 draw distances, with the shape's own <c>radius &lt;&lt; shift</c> term
    /// measuring zero.
    ///
    /// <para><b>What this number does NOT cover.</b> `FILTER.DAT` has a row per detail level and a
    /// column per entity kind (<c>generated/FILTER.json</c>); this is the level-0 band for whatever
    /// kind an encounter actor's shape resolves to, measured in one zone. If the port ever honours
    /// the detail-level preference, or a zone turns out to give encounter actors a different shape,
    /// read the table instead of this constant.</para>
    /// </remarks>
    public const int VisibleListRange = 18750;

    /// <summary>
    /// Whether one placed encounter actor is close enough, and active enough, to forbid camping.
    /// </summary>
    /// <param name="roams">Whether its state kind is Roaming — the original's <c>state == 3</c>.</param>
    /// <param name="octagonalDistance">Its distance from the party, in the scan's own metric.</param>
    /// <param name="underground">Whether the zone is a dungeon (<c>zoneLocation == 2</c>).</param>
    public static bool Watches(bool roams, long octagonalDistance, bool underground) =>
        roams
        && octagonalDistance < VisibleListRange
        && (!underground || octagonalDistance <= UndergroundSightRange);
}
