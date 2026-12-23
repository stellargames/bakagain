namespace GameData.Resources.Dialog;

/// <summary>
/// The rounded name plate under the speaker's portrait — <c>dialog_DrawNameBubble</c>
/// (dialog_DrawNameBubble @0x488a5).
/// </summary>
/// <remarks>
/// <b>Three separate conditions gate it, and dropping any one of them shows it too often.</b> The
/// entry must name a speaker at all, the speaker id must be below
/// <see cref="MaxSpeakerId"/>, and the entry must carry
/// <see cref="DialogEntryFlags.PreserveKeyword"/> — the original looks the name up
/// unconditionally and then <b>throws it away</b> when that flag is clear
/// (<c>if ((record->wFlags &amp; 1) == 0) pSpeakerName = 0;</c>), and the draw routine no-ops on a
/// null or empty string. So the flag is what decides whether the plate appears, even though it
/// reads like a text-formatting flag.
///
/// <para><b>It is centred on the SCREEN, not on the portrait or the panel.</b> Both the plate and
/// its label are positioned from fixed screen x's, so a wider name grows symmetrically about the
/// same point instead of tracking whatever it labels.</para>
///
/// <para><b>The plate and the label are not centred on the same x</b> (<see cref="CentreX"/> against
/// <see cref="LabelCentreX"/>). That is in the original: the label sits fractionally right.</para>
/// </remarks>
public static class DialogSpeakerNamePill {
    /// <summary>Horizontal scale from original screen px to canonical px.</summary>
    private const int ScaleX = 5;

    /// <summary>Vertical scale from original screen px to canonical px.</summary>
    private const int ScaleY = 6;

    /// <summary>
    /// First speaker id that gets no plate.
    /// </summary>
    /// <remarks>
    /// <c>if (record->actorNr &lt; 0x46)</c>. Ids at or above it are still speakers with names —
    /// they just narrate without being captioned.
    /// </remarks>
    public const int MaxSpeakerId = 0x46;

    /// <summary>The flag that has to be set for the name to survive its lookup.</summary>
    public const DialogEntryFlags RequiredFlag = DialogEntryFlags.PreserveKeyword;

    /// <summary>Highest speaker id resolved from the party rather than the keyword table.</summary>
    /// <remarks>
    /// <c>askabout_partyNameOrKeywordString</c> splits at <c>id &lt; 7</c>: below it the name is read
    /// out of the character record, at or above it from the keyword table. Both halves are real —
    /// a port that only implements the table silently captions every companion with a topic word.
    /// </remarks>
    public const int MaxPartySpeakerId = 6;

    /// <summary>
    /// Offset from a speaker id to its keyword-table index, for ids past the party.
    /// </summary>
    /// <remarks>
    /// <c>(id + 0x124) * 2 + 2</c> against the table base. The <c>* 2 + 2</c> is the table's own
    /// addressing — a count word followed by 2-byte entries — and is the SAME shape the topic
    /// labels use (<c>(key - 1) * 2 + 2</c>), so both resolve against a plain 0-based index. The
    /// difference between the two is only which index they compute, which is why this is an offset
    /// and not a second lookup.
    /// </remarks>
    public const int KeywordTableOffset = 0x124;

    /// <summary>Whether the speaker's name comes from the party rather than the keyword table.</summary>
    public static bool IsPartySpeaker(int speakerId) =>
        speakerId > 0 && speakerId <= MaxPartySpeakerId;

    /// <summary>Party slot (0-based) a party speaker id names.</summary>
    public static int PartyIndexOf(int speakerId) => speakerId - 1;

    /// <summary>Keyword-table index a non-party speaker id names.</summary>
    public static int KeywordIndexOf(int speakerId) => speakerId + KeywordTableOffset;

    /// <summary>Lowest speaker id resolved from the keyword table.</summary>
    public const int FirstKeywordSpeakerId = MaxPartySpeakerId + 1;

    /// <summary>
    /// Highest speaker id the keyword table can answer for — <b>53, and the bound is real.</b>
    /// </summary>
    /// <remarks>
    /// <b>Established from the shipped KEYWORD.DAT 2026-08-30, and it is not a guess.</b> The file
    /// carries 346 entries, and <c>askabout_partyNameOrKeywordString</c> reads word
    /// <c>id + 0x124</c> of them — so the last id it can reach is <c>345 - 292 = 53</c>. That is
    /// not an accident of sizing: entries 295-298 are EMPTY and the name block starts exactly at
    /// 299, which is <c>FirstKeywordSpeakerId + KeywordTableOffset</c> — "Navon du Sandau" at 299
    /// through "Moredhel" at 345. The table's name block and the id range are the same 47 slots.
    ///
    /// <para><b>So a speaker id above this reads PAST the relocated offset array</b>, into the
    /// string bytes, and hands back a word that was never turned into a pointer. Our resolver looks
    /// the index up in a dictionary and answers null, which is why nothing has gone wrong here — but
    /// it is worth knowing that the original has no valid answer either, rather than assuming we are
    /// missing one.</para>
    /// </remarks>
    public const int LastKeywordSpeakerId = 53;

    /// <summary>
    /// Whether this speaker id names anybody at all.
    /// </summary>
    /// <remarks>
    /// The three arms of <c>askabout_partyNameOrKeywordString</c>: 0 answers null, 1..6 a party
    /// member, 7..53 a keyword-table name. <b>Everything above 53 answers nothing.</b>
    ///
    /// <para><b>That does NOT make 255 nameless.</b> 255 is a sentinel and never reaches this
    /// lookup: <see cref="DialogSpeakerSentinel"/> substitutes the running party speaker first,
    /// exactly as the original's record loop does. Callers must pass the RESOLVED id — passing the
    /// raw ActorNumber is what cost the ask-about page its "&lt;name&gt; asked about:" heading on
    /// 19 of the 21 shipped grids.</para>
    ///
    /// <para>The name is thrown away again unless the entry sets <see cref="RequiredFlag"/>
    /// (ExecuteDialog @0x494bb), which is what keeps most records uncaptioned.</para>
    ///
    /// <para><b>Deliberately callerless.</b> ShowsFor admits speakers up to 69, but no shipped DDX entry uses one from 54 to 69 (counted 2026-09-14), so the name lookup never meets an id this would refuse.</para>
    /// </remarks>
    public static bool ResolvesToAName(int speakerId) =>
        IsPartySpeaker(speakerId)
        || (speakerId >= FirstKeywordSpeakerId && speakerId <= LastKeywordSpeakerId);

    /// <summary>Whether this entry captions its speaker.</summary>
    public static bool ShowsFor(int speakerId, DialogEntryFlags flags) =>
        speakerId > 0 && speakerId < MaxSpeakerId && (flags & RequiredFlag) != 0;

    /// <summary>Whether this entry captions its speaker.</summary>
    public static bool ShowsFor(DialogEntry entry) =>
        entry != null && ShowsFor(entry.ActorNumber & 0xFF, entry.Flags);

    // Where and how wide the pill is. Its padding, height and rim are DialogLayout.SpeakerPill, the one
    // set of numbers for all three places it is drawn: a town's sign, a conversation's speaker, a
    // cutscene's speaker.

    /// <summary>Narrowest the pill gets, rim included: the bar's floor of 0x37 px plus its rounded ends.</summary>
    public const int MinWidth = (0x37 + 15) * ScaleX;

    /// <summary>Screen x the pill is centred on, in canonical px: its columns run evenly about 158.5.</summary>
    public const float CentreX = 158.5f * ScaleX;

    /// <summary>Screen x the LABEL is centred on, in canonical px — a px and a half right of the pill.</summary>
    public const float LabelCentreX = 0xA0 * ScaleX;

    /// <summary>Top edge over a scene or the world view, in canonical px.</summary>
    public const int Top = 0x69 * ScaleY;
}
