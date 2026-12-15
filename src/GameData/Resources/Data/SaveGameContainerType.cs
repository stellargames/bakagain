namespace GameData.Resources.Data;

/// <summary>
/// Container-type byte (the original's <c>containerType</c>), ground truth from
/// generated/STARTUP.savegame.json + handler usage. The list mixes actor/template
/// inventories and placed world objects; only 4/5/6/9 reach HandleEnvironmentInteraction.
///
/// <para>The byte IS the DOS actor's <c>containerType</c>: 0 = containerType_free,
/// 1 = containerType_inventory, 2 = containerType_groundBag, 4 = containerType_chest, 5 = containerType_corpse,
/// 6 = containerType_fixedWorldItem, 7 = containerType_npcInventory, 8 = containerType_sharedKeys, 9 = containerType_scriptedLoot.
/// Type 8 was previously guessed to be a "cheat chest"; it is in
/// fact the party's shared keys inventory — <c>LoadActorsFromTempGamStream</c>
/// (LoadActorsFromTempGamStream @0x417e2) binds <c>pInventory_dseg_40F3</c> to the zone-0 container at
/// (x=7, y=0), and the original game copies that same actor into its work buffer, which is where
/// the residence name comes from.</para>
/// </summary>
public enum SaveGameContainerType : byte {
    /// <summary>containerType_free — an unused record. Every travel zone ships 6-8 of these parked at
    /// zone 255 / (0,0) with capacity 20: they are the pool a discarded item claims, not
    /// "prototypes". <c>actor_allocEncounterSlotEvictingLru</c> (disposeContainer @0x5ae59) takes the first one it
    /// finds and stamps it into a <see cref="Bag"/> at the party's feet; emptying that bag
    /// returns the record here (<c>disposeContainer</c>).</summary>
    Free           = 0,
    Inventory      = 1,   // party character inventories
    /// <summary>containerType_groundBag — a bag on the ground, claimed from the <see cref="Free"/> pool
    /// when the party discards an item (TBL entity 166 "bag", worldItemId_ 0xA6).</summary>
    Bag            = 2,
    Chest          = 4,   // ambient chests (mostly locked)
    Corpse         = 5,   // ambient corpses
    FixedWorldItem = 6,   // fixed objects: shops, signs, wells
    NpcInventory   = 7,   // Zone 100 NPC/monster inventories
    SharedKeys     = 8,   // the party's ONE shared keys inventory (DOS containerType_sharedKeys)
    /// <summary>containerType_scriptedLoot — hand-placed special loot under any entity. The residence name
    /// comes from <c>actor_spawnLocationActorsForChapter</c>, which spawns a record into the visible
    /// pool when it carries this residence (or the <see cref="SaveGameContainerDataType.SelfSpawn"/>
    /// flag); the domain name is kept because that is what the placements are used for.</summary>
    ScriptedLoot   = 9,
}
