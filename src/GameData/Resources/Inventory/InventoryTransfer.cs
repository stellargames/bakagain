namespace GameData.Resources.Inventory;

using GameData.Resources.Character;
using GameData.Resources.Data;
using GameData.Resources.Object;
using System;
using System.Collections.Generic;

/// <summary>
/// Faithful port of the inventory item move (KRONDOR.EXE transferItem @0x5555e +
/// pickupItem @0x558c2; spec docs/specs/inventory-item-handling.md §2, §4, §7, §13-§15).
///
/// <para>The transfer is split into <see cref="Plan"/> + <see cref="Apply"/> because the
/// original can stop mid-move to ask an amount (quantityPickerDialog @0x59EA1) and this
/// library cannot show UI: <see cref="Plan"/> resolves — and executes — everything that
/// needs no answer (equip swap/refusals, currency, auto-equip, plain/merging moves) and
/// otherwise describes the picker to run; the screen shows it and hands the answer to
/// <see cref="Apply"/> (or <see cref="Distribute"/> for Share). <see cref="Move"/> is the
/// non-interactive wrapper: it answers every picker with "all".</para>
///
/// <para>The starving-ration auto-consume is still out of scope (no status system yet).</para>
/// </summary>
public static class InventoryTransfer {
    public enum Result {
        Moved,
        GoldConverted,
        DoesNotFit,
        Blocked,
        /// <summary>Equipped cat-1/3 swap: both items stay equipped, one on each member.</summary>
        SwappedEquipped,
        /// <summary>Refused: an equipped melee weapon/staff never unequips (DDX 1800014).
        /// Also the active-ring guard (pickupItem @0x558c2, id 6 + flag 1 — same dialog).</summary>
        MustKeepEquipped,
        /// <summary>Refused: a lit torch cannot be moved (DDX 1800029).</summary>
        LitTorchRefused,
        /// <summary>The quantity picker was cancelled (Esc, or accepting at 0) — nothing moved.</summary>
        Cancelled,
    }

    public const int GoldSovereignId = 53;
    public const int SilverRoyalId = 54;
    private const int TorchId = 0x54;
    private const int RingOfPrandurId = 6;
    private const ushort ActivatedFlag = 0x0001;      // ItemSlot flag 1: lit torch / active ring
    private const int StackableFlag = 0x800;          // record wFlags: merges up to bMax_stack
    private const int CountableFlag = 0x8000;         // record wFlags: shows (N), always asks quantity
    private const int CharSlotBudget = 20;
    private const int OtherSlotBudget = 28;

    /// <summary>
    /// The outcome of <see cref="Plan"/>: either <see cref="Immediate"/> is set (the transfer
    /// already happened — or was refused — with that result), or the quantity picker described
    /// by <see cref="MaxQuantity"/>/<see cref="AllowShare"/>/<see cref="IsTopUp"/> must run and
    /// its answer go to <see cref="Apply"/> (N), <see cref="Distribute"/> (Share) or nowhere
    /// (cancel).
    /// </summary>
    public sealed class TransferPlan {
        public Result? Immediate { get; internal set; }
        /// <summary>Picker maximum: the stack count, or the destination stack's headroom on the
        /// top-up path. The picker starts at this value (spec §14).</summary>
        public int MaxQuantity { get; internal set; }
        /// <summary>Offer "Share with party" (destination is a party member, not in combat).</summary>
        public bool AllowShare { get; internal set; }
        /// <summary>Partial top-up of an existing destination stack (spec §15) — the source
        /// slot survives with at least 1.</summary>
        public bool IsTopUp { get; internal set; }
        internal RuntimeContainer Source = null!; // always set by Plan's object initializer
        internal RuntimeContainer Target = null!;
        internal ObjectInfoSet? Objects;
        internal int ItemIndex;
        internal int TopUpIndex = -1;
    }

    /// <summary>Non-interactive move: every picker question is answered with "all".</summary>
    public static Result Move(RuntimeContainer source, int itemIndex, RuntimeContainer target,
        ObjectInfoSet? objects, ref int partyGold, bool targetIsCaster = false,
        RuntimeContainer? sharedKeys = null) {
        TransferPlan plan = Plan(source, itemIndex, target, objects, ref partyGold, targetIsCaster,
            allowShare: false, sharedKeys: sharedKeys);
        return plan.Immediate ?? Apply(plan, plan.MaxQuantity);
    }

    /// <param name="targetIsCaster">Caster-ness of the receiving party member (drives the
    /// auto-equip categories); ignored when the target is not a member inventory.</param>
    /// <param name="allowShare">Whether a picker, if one is needed, offers "Share with party"
    /// (pickupItem passes: destination is a party member and not in combat).</param>
    /// <param name="sharedKeys">The party's one shared keys inventory
    /// (<c>g_gameState.shared_inventory</c>). Keys bound for a party member land here instead —
    /// see the cat-7 branch below. Null disables the diversion (keys then take the normal path),
    /// which is what a save with no such container gets.</param>
    public static TransferPlan Plan(RuntimeContainer source, int itemIndex, RuntimeContainer target,
        ObjectInfoSet? objects, ref int partyGold, bool targetIsCaster = false,
        bool allowShare = false, RuntimeContainer? sharedKeys = null) {
        var plan = new TransferPlan {
            Source = source, Target = target, Objects = objects, ItemIndex = itemIndex,
        };
        if (source == null || target == null || itemIndex < 0 || itemIndex >= source.Items.Count) {
            plan.Immediate = Result.Blocked;
            return plan;
        }
        RuntimeItem item = source.Items[itemIndex];
        ObjectInfo? rec = objects?.GetById(item.ObjectId);
        ObjectType category = rec?.ObjectType ?? ObjectType.Misc;

        // transferItem @0x5555e first branch (CMBINV.C:758-771): an equipped melee weapon or
        // staff never unequips. Member->member where the target also has one of the same
        // category equipped swaps the two slots in place — both stay equipped, no space checks.
        // Every other destination refuses (caller plays DDX 1800014). Crossbow and armor are
        // deliberately NOT in this guard: they take the normal path below, which clears the
        // flag and re-runs auto-equip at the destination.
        if (NeverUnequips(item, category, source.ContainerType)) {
            if (target.ContainerType == SaveGameContainerType.Inventory) {
                int other = InventoryEquip.FindEquippedIndex(target, category, objects);
                if (other >= 0) {
                    source.Items[itemIndex] = target.Items[other];
                    target.Items[other] = item;
                    source.Dirty = target.Dirty = true;
                    plan.Immediate = Result.SwappedEquipped;
                    return plan;
                }
            }
            plan.Immediate = Result.MustKeepEquipped;
            return plan;
        }

        // pickupItem @0x558c2 entry guards: a lit torch refuses to move (DDX 1800029), an
        // active Ring of Prandur too (DDX 1800014).
        if ((item.ItemFlags & ActivatedFlag) != 0) {
            if (item.ObjectId == TorchId) {
                plan.Immediate = Result.LitTorchRefused;
                return plan;
            }
            if (item.ObjectId == RingOfPrandurId) {
                plan.Immediate = Result.MustKeepEquipped;
                return plan;
            }
        }

        // pickupItem @0x558c2 (CMBINV.C:881-901), immediately after those guards: a key bound for
        // a PARTY MEMBER never enters that member's pack — it diverts to the party's one shared
        // keys inventory. One slot per key kind: a kind already on the ring just bumps its count,
        // a new kind is appended with count 1. There is no fit test on this path at all (the ring
        // never refuses), and no equip/stack/picker handling — it returns straight away.
        if (sharedKeys != null && category == ObjectType.Key
            && target.ContainerType == SaveGameContainerType.Inventory) {
            plan.Immediate = AddToKeyring(source, itemIndex, item, sharedKeys, objects);
            return plan;
        }

        // Currency: convert straight into the gold scalar; no carried item.
        if (item.ObjectId == GoldSovereignId || item.ObjectId == SilverRoyalId) {
            partyGold += item.ObjectId == GoldSovereignId ? item.Variable * 10 : item.Variable;
            RemoveAt(source, itemIndex);
            plan.Immediate = Result.GoldConverted;
            return plan;
        }

        // classifyItemPickup @0x55482: auto-equip is decided before any fit test, so an
        // incoming weapon/armor lands on the empty paperdoll slot even when the grid budget is
        // full (equipped items are outside it). Only the raw count capacity is still respected.
        // Equippables are never stackable, so this can't shadow a picker.
        if (InventoryEquip.CanAutoEquip(target, item, targetIsCaster, objects)
            && target.Items.Count < target.Capacity) {
            RuntimeItem equipped = item.Clone();
            equipped.ItemFlags = (ushort)(equipped.ItemFlags | ItemEquippedFlag);
            target.Items.Add(equipped);
            target.Dirty = true;
            RemoveAt(source, itemIndex);
            plan.Immediate = Result.Moved;
            return plan;
        }

        int flags = rec != null ? (int)rec.Flags : 0;

        // Room classification (classify 1/2): fits as-is; else consolidate the destination and
        // retry; else acceptable anyway when the WHOLE amount merges into one existing stack
        // (canMergeIntoExistingStack @0x552F9 — never a silent partial merge, spec §13.2).
        bool hasRoom = HasRoomFor(target, item, objects);

        if (hasRoom) {
            // The quantity picker (spec §14): countables always ask; member->member moves of
            // any stackable ask too. Stacks below 2 skip the dialog and move whole
            // (quantityPickerDialog @0x59EA1 returns the count unasked).
            bool asks = (flags & CountableFlag) != 0
                || ((flags & StackableFlag) != 0
                    && source.ContainerType == SaveGameContainerType.Inventory
                    && target.ContainerType == SaveGameContainerType.Inventory);
            if (asks && item.Variable >= 2) {
                plan.MaxQuantity = item.Variable;
                plan.AllowShare = allowShare;
                return plan; // the screen runs the picker and calls Apply/Distribute
            }
            plan.Immediate = InsertAndConsolidate(source, itemIndex, target, objects,
                item.Variable, wholeStack: true);
            return plan;
        }

        // classify 0: no room at all. Last resort is the partial top-up of an existing stack
        // (findStackHeadroom @0x55386 — record mask 0x8800, either bit; spec §15).
        if (rec != null && (flags & (StackableFlag | CountableFlag)) != 0) {
            for (int i = 0; i < target.Items.Count; i++) {
                RuntimeItem t = target.Items[i];
                if (t.ObjectId == item.ObjectId && t.Variable < rec.MaxAmount) {
                    // Capped at what is carried as well as the headroom: a count-full container
                    // reaches here with less than the headroom, and the original's headroom-only
                    // picker then created items (TASK-1192, a deliberate fix).
                    int cap = System.Math.Min(rec.MaxAmount - t.Variable, item.Variable);
                    if (cap <= 0) {
                        plan.Immediate = Result.DoesNotFit; // an empty stack (a broken save) is not deleted by a 0 top-up
                        return plan;
                    }
                    plan.TopUpIndex = i;
                    plan.IsTopUp = true;
                    if (cap >= 2) {
                        plan.MaxQuantity = cap;
                        return plan; // picker capped, no Share
                    }
                    plan.Immediate = TopUp(plan, cap); // a 1-cap tops up unasked
                    return plan;
                }
            }
        }
        plan.Immediate = Result.DoesNotFit;
        return plan;
    }

    /// <summary>
    /// Execute a <see cref="Plan"/> that asked for a quantity. <paramref name="quantity"/> 0
    /// cancels (nothing moves); the full amount moves the slot; a partial amount clones it —
    /// destination and (for partials) source consolidate, exactly like pickupItem @0x558c2.
    /// Share (-1 from the picker) goes to <see cref="Distribute"/> instead, never here.
    /// </summary>
    public static Result Apply(TransferPlan plan, int quantity) {
        if (plan == null || plan.Immediate != null) {
            return plan?.Immediate ?? Result.Blocked;
        }
        if (quantity <= 0) {
            return Result.Cancelled;
        }
        if (plan.ItemIndex >= plan.Source.Items.Count) {
            return Result.Blocked; // container changed under the picker — refuse, don't guess
        }
        if (quantity > plan.MaxQuantity) {
            quantity = plan.MaxQuantity;
        }
        if (plan.IsTopUp) {
            return TopUp(plan, quantity);
        }
        RuntimeItem item = plan.Source.Items[plan.ItemIndex];
        return InsertAndConsolidate(plan.Source, plan.ItemIndex, plan.Target, plan.Objects,
            quantity, wholeStack: quantity >= item.Variable);
    }

    /// <summary>
    /// "Share with party" (distributeStackToParty @0x5579E, CMBINV.C:825): the stack splits
    /// across every recipient with room, in order, as progressive integer portions
    /// (remaining × assigned ÷ recipientCount — small stacks can leave early recipients
    /// empty-handed, faithfully). Zero recipients with room refuses; otherwise the source slot
    /// is removed first.
    /// <para><b>A starving recipient eats on the spot</b> (CMBINV.C:858-861): each member who got
    /// a portion of food and has a Starving rank eats one meal from his pack, inside the loop.
    /// <paramref name="conditionsOf"/> names each recipient's conditions; null skips the meal.</para>
    /// </summary>
    public static Result Distribute(TransferPlan plan, IReadOnlyList<RuntimeContainer> recipients,
        Func<RuntimeContainer, ActorConditions?>? conditionsOf = null) {
        if (plan == null || plan.Immediate != null || plan.IsTopUp) {
            return plan?.Immediate ?? Result.Blocked; // top-up pickers have no Share button
        }
        return Distribute(plan.Source, plan.ItemIndex, recipients, plan.Objects, conditionsOf);
    }

    /// <summary>Whether "Share with party" has anyone to give to: a recipient needs room in its
    /// slot budget, a merge into a stack it carries does not count (CMBINV.C:836-842). A shop asks
    /// this before it charges (TASK-1193).</summary>
    public static bool CanDistribute(RuntimeItem item, IReadOnlyList<RuntimeContainer> recipients,
        ObjectInfoSet? objects) {
        foreach (RuntimeContainer r in recipients) {
            if (r != null && CanFit(r, item, objects)) {
                return true;
            }
        }
        return false;
    }

    public static Result Distribute(RuntimeContainer source, int itemIndex,
        IReadOnlyList<RuntimeContainer> recipients, ObjectInfoSet? objects,
        Func<RuntimeContainer, ActorConditions?>? conditionsOf = null) {
        if (source == null || recipients == null
            || itemIndex < 0 || itemIndex >= source.Items.Count) {
            return Result.Blocked;
        }
        RuntimeItem item = source.Items[itemIndex];
        if (!CanDistribute(item, recipients, objects)) {
            return Result.DoesNotFit;
        }
        int recipientCount = 0;
        foreach (RuntimeContainer r in recipients) {
            if (r != null && CanFit(r, item, objects)) {
                recipientCount++;
            }
        }
        RuntimeItem copy = item.Clone();
        int remaining = copy.Variable;
        RemoveAt(source, itemIndex);
        int assigned = 0;
        foreach (RuntimeContainer r in recipients) {
            if (r == null || !CanFit(r, copy, objects)) {
                continue;
            }
            assigned++;
            int portion = remaining * assigned / recipientCount;
            if (portion == 0) {
                continue;
            }
            remaining -= portion;
            RuntimeItem part = copy.Clone();
            part.Variable = (byte)portion;
            r.Items.Add(part);
            r.Dirty = true;
            InventoryOrder.Consolidate(r, objects,
                r.ContainerType == SaveGameContainerType.Inventory);
            InventoryAcquire.FeedIfStarving(r, part, objects, conditionsOf?.Invoke(r));
        }
        return Result.Moved;
    }

    /// <summary>
    /// The Enhanced loot screen's "Get all" (TASK-1019; the original has no such button): every item
    /// leaves <paramref name="source"/> for the party, each by a take the screen already has.
    /// </summary>
    /// <remarks>
    /// A stack of two or more is Shared (<see cref="Distribute"/>, the picker's Share). Anything else
    /// — and a stack Share finds no room for — is the non-picker <see cref="Move"/> into the member
    /// who gains most from it (TASK-1048: a weapon or armour to whoever can wear it, an empty slot first,
    /// then the worst-worn; a spell scroll to a caster), then the most free slots, ties in roster order; with nobody, the first
    /// member, so gold still becomes purse money and a key still goes on the ring. Food reaching a
    /// starving member is eaten, as on any take. The walk runs from the last item down because
    /// <see cref="RemoveAt"/> swaps the last item into the hole: what swaps in has already been tried.
    /// </remarks>
    /// <returns>How many items stayed behind (nobody could carry them).</returns>
    public static int TakeAll(RuntimeContainer source, IReadOnlyList<RuntimeContainer> members,
        ObjectInfoSet? objects, ref int partyGold, Func<RuntimeContainer, bool>? isCaster = null,
        RuntimeContainer? sharedKeys = null, Func<RuntimeContainer, ActorConditions?>? conditionsOf = null) {
        if (source == null || members == null || members.Count == 0) {
            return source?.Items.Count ?? 0;
        }
        int left = 0;
        for (int i = source.Items.Count - 1; i >= 0; i--) {
            RuntimeItem item = source.Items[i];
            int flags = (int)(objects?.GetById(item.ObjectId)?.Flags ?? 0);
            bool coin = item.ObjectId == GoldSovereignId || item.ObjectId == SilverRoyalId;   // Move pays them in
            if (!coin && (flags & (StackableFlag | CountableFlag)) != 0 && item.Variable >= 2
                && Distribute(source, i, members, objects, conditionsOf) == Result.Moved) {
                continue;
            }
            RuntimeContainer? to = null;
            (int Gain, int Free) best = (int.MinValue, int.MinValue);
            foreach (RuntimeContainer m in members) {
                if (m == null || !HasRoomFor(m, item, objects)) continue;
                (int Gain, int Free) score = (GainFor(m, item, objects, isCaster?.Invoke(m) ?? false), FreeSlots(m, objects));
                if (score.CompareTo(best) > 0) { best = score; to = m; }
            }
            to ??= members[0];
            Result r = Move(source, i, to, objects, ref partyGold, isCaster?.Invoke(to) ?? false, sharedKeys);
            if (r == Result.Moved) {
                InventoryAcquire.FeedIfStarving(to, item, objects, conditionsOf?.Invoke(to));
            } else if (r != Result.GoldConverted) {
                left++;
            }
        }
        return left;
    }

    // Who gains from an item, for Get all (TASK-1048): a weapon or armour the member can equip, most where
    // that slot is empty, otherwise by how much better it is than what they wear (the condition percent);
    // a spell scroll to a caster; anything else, and a member who cannot use it, gains nothing.
    private static int GainFor(RuntimeContainer member, RuntimeItem item, ObjectInfoSet? objects, bool caster) {
        ObjectType type = objects?.GetById(item.ObjectId)?.ObjectType ?? ObjectType.Misc;
        if (type == ObjectType.MagicalScroll) {
            return caster ? 1 : 0;
        }
        if (type is not (ObjectType.Sword or ObjectType.Crossbow or ObjectType.Staff or ObjectType.Armor)
            || !InventoryEquip.CanEquipCategory(type, caster)) {
            return 0;
        }
        int worn = InventoryEquip.FindEquippedIndex(member, type, objects);
        return worn < 0 ? 1000 : 1 + 100 + item.Variable - member.Items[worn].Variable;
    }

    // The slot budget less every footprint CanFit counts.
    private static int FreeSlots(RuntimeContainer c, ObjectInfoSet? objects) {
        bool isChar = c.ContainerType == SaveGameContainerType.Inventory;
        int free = isChar ? CharSlotBudget : OtherSlotBudget;
        foreach (RuntimeItem t in c.Items) {
            if (isChar && (t.ItemFlags & ItemEquippedFlag) != 0) continue;
            free -= Slots(t, objects);
        }
        return free;
    }

    // The keyring insert (pickupItem @0x558c2 / CMBINV.C:886-900). The original asks
    // itemtbl_inv_count_by_kind first and then bumps EVERY slot of that kind — a loop that can
    // only ever see one, since the else-branch is the only thing that appends. Reproduced as
    // written rather than "find the one slot", so a save that somehow carries two slots of one
    // key behaves as the original would. The key's own count is discarded: a picked-up key is
    // worth exactly one on the ring.
    private static Result AddToKeyring(RuntimeContainer source, int itemIndex, RuntimeItem item,
        RuntimeContainer keys, ObjectInfoSet? objects) {
        AddKeyToRing(item, keys, objects);
        RemoveAt(source, itemIndex);
        return Result.Moved;
    }

    /// <summary>
    /// Puts one key on the party's ring, with no source slot to take it from.
    /// </summary>
    /// <remarks>
    /// The half of the cat-7 branch that is not about moving: a kind already on the ring bumps its
    /// count, a new kind is appended with count 1, and there is no fit test — the ring never
    /// refuses. Shared with <see cref="InventoryAcquire"/>, because a key a DIALOG hands over goes
    /// to the same place as one picked up: <c>cmbinv_actor_acquire_item</c> (CMBINV.C:1008) opens
    /// with <c>if (rec-&gt;wCategory == 7) cmbinv_actor_pickup_item(...)</c> before it looks at the
    /// member's pack at all.
    /// </remarks>
    public static void AddKeyToRing(RuntimeItem item, RuntimeContainer keys, ObjectInfoSet? objects) {
        if (item == null || keys == null) {
            return;
        }
        bool alreadyHeld = false;
        foreach (RuntimeItem held in keys.Items) {
            if (held.ObjectId == item.ObjectId) {
                held.Variable = (byte)(held.Variable + 1);
                alreadyHeld = true;
            }
        }
        if (!alreadyHeld) {
            RuntimeItem added = item.Clone();
            added.Variable = 1;
            keys.Items.Add(added);
        }
        keys.Dirty = true;
        InventoryOrder.Sort(keys, objects, equippedOrder: false); // cmbinv_combat_sort_initiative
    }

    // The shared insert: destination receives a clone carrying `amount`, arriving unequipped
    // (pickupItem: flags &= ~0x40), and consolidates (which performs any stack merging — the
    // original inserts then consolidates too, so a full-fit merge and a plain landing are the
    // same code). Whole moves remove the source slot; partials leave the remainder and
    // consolidate the source as well.
    private static Result InsertAndConsolidate(RuntimeContainer source, int itemIndex,
        RuntimeContainer target, ObjectInfoSet? objects, int amount, bool wholeStack) {
        RuntimeItem item = source.Items[itemIndex];
        RuntimeItem moved = item.Clone();
        moved.ItemFlags = (ushort)(moved.ItemFlags & ~ItemEquippedFlag);
        if (!wholeStack) {
            moved.Variable = (byte)amount;
        }
        target.Items.Add(moved);
        target.Dirty = true;
        if (wholeStack) {
            RemoveAt(source, itemIndex);
        } else {
            item.Variable = (byte)(item.Variable - amount);
            source.Dirty = true;
            InventoryOrder.Consolidate(source, objects,
                source.ContainerType == SaveGameContainerType.Inventory);
        }
        InventoryOrder.Consolidate(target, objects,
            target.ContainerType == SaveGameContainerType.Inventory);
        return Result.Moved;
    }

    // The top-up path (pickupItem @0x558c2, CMBINV.C:980-995): bump the destination stack
    // (clamped to bMax_stack) and reduce the source. The original never removes the source here
    // (giving everything leaves 1 behind); the port removes it, since its quantity is capped at
    // what is carried (TASK-1192).
    private static Result TopUp(TransferPlan plan, int quantity) {
        RuntimeItem item = plan.Source.Items[plan.ItemIndex];
        if (plan.TopUpIndex < 0 || plan.TopUpIndex >= plan.Target.Items.Count) {
            return Result.Blocked;
        }
        RuntimeItem stack = plan.Target.Items[plan.TopUpIndex];
        int max = plan.Objects?.GetById(item.ObjectId)?.MaxAmount ?? 1;
        quantity = System.Math.Min(quantity, item.Variable);
        int sum = stack.Variable + quantity;
        stack.Variable = (byte)(sum > max ? max : sum);
        item.Variable = (byte)(item.Variable - quantity);
        if (item.Variable == 0) {
            RemoveAt(plan.Source, plan.ItemIndex);
        }
        plan.Source.Dirty = plan.Target.Dirty = true;
        InventoryOrder.Consolidate(plan.Source, plan.Objects,
            plan.Source.ContainerType == SaveGameContainerType.Inventory);
        return Result.Moved;
    }

    // item_equipped (DOS ItemFlags bit 0x40, see GameData.ItemFlags.Equipped): equipped gear is
    // excluded from a character's slot-footprint sums by canItemFitInContainer.
    /// <summary>
    /// Whether this item refuses to leave its owner because it is worn — the first branch of
    /// <c>cmbinv_actor_transfer_item</c> (CMBINV.C:758-771).
    /// </summary>
    /// <remarks>
    /// <b>Only a member-to-member move of the SAME category escapes it, by swapping.</b> Every
    /// other destination is refused outright with DDX 1800014 — including a shop, whose container
    /// is not a member's <see cref="SaveGameContainerType.Inventory"/>. So an equipped sword cannot
    /// be sold, which is what the original tells you: *"he realized it would be utter madness to
    /// strip himself of his defenses at a time when he most needed them."*
    ///
    /// <para>Crossbow and armour are deliberately NOT in this guard — the original names categories
    /// 1 and 3 only, so those take the ordinary path, clear the flag and re-run auto-equip at the
    /// destination.</para>
    ///
    /// <para><b>Public because the shop path does not go through <see cref="Plan"/>.</b> Selling
    /// short-circuits to the shop before any transfer is planned, so it has to ask this itself —
    /// and until 2026-09-07 it did not ask at all, and would sell the sword off a member's back.
    /// Verified against the original at Fletcher's Post the same day.</para>
    /// </remarks>
    /// <summary>
    /// The refusal a discard to the ground meets before any bag is looked for, or null: a worn sword
    /// or staff, a lit torch, an active Ring of Prandur (dropItemToGround@0x55eb8, CMBINV.C:1052-1063;
    /// the same tests <see cref="Plan"/> makes). Asked first so a refused drop claims no bag (TASK-1129).
    /// </summary>
    public static Result? GroundRefusal(RuntimeItem item, ObjectType category, SaveGameContainerType sourceType) {
        if (NeverUnequips(item, category, sourceType)) {
            return Result.MustKeepEquipped;
        }
        if ((item.ItemFlags & ActivatedFlag) != 0) {
            if (item.ObjectId == TorchId) {
                return Result.LitTorchRefused;
            }
            if (item.ObjectId == RingOfPrandurId) {
                return Result.MustKeepEquipped;
            }
        }
        return null;
    }

    public static bool NeverUnequips(RuntimeItem item, ObjectType category,
        SaveGameContainerType sourceType) =>
        (item.ItemFlags & ItemEquippedFlag) != 0
        && sourceType == SaveGameContainerType.Inventory
        && (category == ObjectType.Sword || category == ObjectType.Staff);

    private const ushort ItemEquippedFlag = (ushort)GameData.ItemFlags.Equipped;

    // canItemFitInContainer @0x551ec: per-container count cap + a two-pass slot-footprint budget.
    // Pass 1 sums only multi-slot (footprint > 1) items, incl. the incoming item, and requires
    // multiSlotSum + 4 <= budget. Pass 2 sums ALL items' footprints, incl. the incoming item, and
    // requires total <= budget (no slack). Both passes must pass. For a character inventory
    // (ContainerType == SaveGameContainerType.Inventory) currently-equipped items are excluded
    // from both sums.
    /// <summary>
    /// Whether <paramref name="item"/> can land in <paramref name="target"/> — the whole room
    /// question, not just the slot budget.
    /// </summary>
    /// <remarks>
    /// <b>Three steps, and <see cref="CanFit"/> is only the first.</b> The original's room
    /// classification tries the budget, then consolidates the destination and tries again, and then
    /// accepts anyway when the WHOLE amount merges into one existing stack
    /// (<c>canMergeIntoExistingStack</c> @0x552F9 — never a silent partial merge, spec §13.2).
    ///
    /// <para><b>Ask this, not <see cref="CanFit"/>.</b> A caller that tests the budget alone refuses
    /// a stackable the member already carries, which costs no new slot. The shop's buy path did
    /// exactly that: at Romney a member at 20/20 slots holding a 2-qty Rations stack ran the whole
    /// offer and then silently kept its gold, because <c>CompletePurchaseAsync</c> asked
    /// <see cref="CanFit"/> and never asked the stack question (TASK-625). <c>CanFit</c> stays
    /// public because the budget alone is still the right question for the picker's headroom maths.</para>
    /// </remarks>
    public static bool HasRoomFor(RuntimeContainer target, RuntimeItem item, ObjectInfoSet? objects) {
        if (CanFit(target, item, objects)) { return true; }
        InventoryOrder.Consolidate(target, objects,
            target.ContainerType == SaveGameContainerType.Inventory);
        if (CanFit(target, item, objects)) { return true; }

        ObjectInfo? rec = objects?.GetById(item.ObjectId);
        if (rec == null || ((int)rec.Flags & StackableFlag) == 0) { return false; }
        // *** THE COUNT CAPACITY BINDS THE MERGE PATH TOO. *** Read off 0x552F9, which tests
        // `numberOfItems == capacity` and returns 0 BEFORE it looks for a stack — so a container
        // full by item count refuses even a merge that would consume no new slot. Only CanFit
        // enforced this, and reaching the loop past a false CanFit dropped it (TASK-625).
        if (target.Items.Count >= target.Capacity) { return false; }
        foreach (RuntimeItem t in target.Items) {
            // classify 2 — the insert merges via consolidation.
            if (t.ObjectId == item.ObjectId && t.Variable + item.Variable <= rec.MaxAmount) {
                return true;
            }
        }

        return false;
    }

    public static bool CanFit(RuntimeContainer target, RuntimeItem item, ObjectInfoSet? objects) {
        if (target.Items.Count >= target.Capacity) { return false; }
        bool isChar = target.ContainerType == SaveGameContainerType.Inventory;
        int budget = isChar ? CharSlotBudget : OtherSlotBudget;
        int multiSlot = 0, total = 0;
        foreach (RuntimeItem t in target.Items) {
            if (isChar && (t.ItemFlags & ItemEquippedFlag) != 0) { continue; } // equipped excluded from footprint
            int s = Slots(t, objects);
            total += s;
            if (s > 1) { multiSlot += s; }
        }
        int inc = Slots(item, objects);
        total += inc;
        if (inc > 1) { multiSlot += inc; }
        if (multiSlot + 4 > budget) { return false; } // pass 1: multi-slot footprints
        return total <= budget;                        // pass 2: all footprints, no slack
    }

    private static int Slots(RuntimeItem it, ObjectInfoSet? objects) {
        int s = objects?.GetById(it.ObjectId)?.InventorySlots ?? 1;
        return s <= 0 ? 1 : s; // howManyInventorySlots: default 1 when the record says 0
    }

    // RemoveItemFromContainer @0x554ef: swap the last item into the removed slot. Internal rather
    // than private because using an item consumes it the same way (InventoryUse's common tail).
    internal static void RemoveAt(RuntimeContainer c, int index) {
        int last = c.Items.Count - 1;
        c.Items[index] = c.Items[last];
        c.Items.RemoveAt(last);
        c.Dirty = true;
    }
}
