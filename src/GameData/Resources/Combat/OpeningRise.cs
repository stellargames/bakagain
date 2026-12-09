namespace GameData.Resources.Combat;

/// <summary>
/// Makala's fight opens with his Dreads rising out of the ground (TASK-1243).
/// </summary>
/// <remarks>
/// <c>combat_arena_round_trans_show(1)</c> (COMBAT.C:887-888), for encounter 0x221 only, calls the
/// misnamed <c>combat_arena_burn_type31_cutsc</c> (COMBAT.C:816-867): every class-0x31 combatant's tile
/// gets effect 9 with timer 500, then the arena redraws with 15 effect ticks a frame until no tile reads
/// 9, and the tiles are cleared. Effect 9 draws the actor at Z = -timer, clipped at the ground
/// (CACTOR.C:1359-1372), the same draw a trap prop rises by (<see cref="TrapPropEmergence"/>). One timer
/// for all of them, so they rise together. Encounter 0x221's roster in a chapter-9 save is the Great One
/// and two Dreads (class 49 = 0x31).
/// </remarks>
public sealed class OpeningRise {
    public const int Encounter = 0x221;
    public const int RisingClass = 0x31;
    public const int StartTimer = 500;

    private float _elapsed;

    /// <summary>The effect timer, which is the depth; below zero once up.</summary>
    public int Timer { get; private set; } = -1;

    public bool Running => Timer >= 0;

    public static bool Applies(long encounter) => encounter == Encounter;

    public static bool Rises(int classId) => classId == RisingClass;

    public void Begin() {
        Timer = StartTimer;
        _elapsed = 0;
    }

    /// <summary>One arena frame: 15 ticks, each taking one off the timer; the tick at 0 lapses it.</summary>
    public bool AdvanceFrame() {
        for (var i = 0; i < TrapPropEmergence.TicksPerFrame && Running; i++) {
            Timer--;
        }
        return Running;
    }

    /// <summary>Real time at the arena's frame cadence, as the trap props are paced.</summary>
    public bool Advance(float deltaSeconds) {
        _elapsed += deltaSeconds;
        while (_elapsed >= TrapPropEmergence.CutsceneFrameSeconds && Running) {
            _elapsed -= TrapPropEmergence.CutsceneFrameSeconds;
            AdvanceFrame();
        }
        return Running;
    }

    /// <summary>How far a rising combatant is still buried, in world Z units (0 once up).</summary>
    public int Burial => Timer > 0 ? World.WorldUp.FromOriginal(Timer) : 0;
}
