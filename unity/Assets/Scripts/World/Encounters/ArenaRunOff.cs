namespace BakAgain.World.Encounters {
    using Converters;
    using Cysharp.Threading.Tasks;
    using GameData.Resources.Animation;
    using UnityEngine;

    /// <summary>
    /// A routed monster leaving the field: its sprite flies out of view, then it is gone (TASK-1159).
    /// </summary>
    /// <remarks>
    /// <c>combatenc_flee_walk_and_exit_field</c> (@0x64175) calls
    /// <c>Combat_AnimateProjectileToTarget</c> with the creature's own shape as the "projectile" and a
    /// copy of the creature as the target (Combat_AnimateProjectileToTarget @0x2236d). The heading toward its own cell is
    /// <c>atan2(0, 0)</c> = yaw 0, which is +row, away from the party; a miss adds a random
    /// 0x400..0x6FF either way (Combat_AnimateProjectileToTarget @0x2236d). It moves 0x96 world units a frame with no step
    /// limit (hit = 0, stepCount 10000) until its ground point leaves the view, and only then is the
    /// creature removed (<c>handleActorDeath(actor, 0)</c>, no death run). The original's
    /// anim template for it (0x0C) is not decoded; the walk cycle stands in for it.
    /// </remarks>
    public sealed class ArenaRunOff : MonoBehaviour {
        /// <summary>World units per frame: the speed the original's combatenc_flee_walk_and_exit_field @0x64175 passes.</summary>
        public const int Speed = 0x96;

        /// <summary>A guard only: at 0x96 a frame the arena is crossed in well under a hundred.</summary>
        public const int MaxFrames = 400;

        /// <summary>Run-offs still playing; the arena counts them as busy (the original blocks).</summary>
        public static int Playing { get; private set; }

        /// <summary>The miss deflection in BaK angle units: RNDR(0x400, 0x6FF), sign from RND2(2).</summary>
        public static int Deflection(System.Func<int, int> rnd) {
            int magnitude = 0x400 + rnd(0x300);   // RNDR is inclusive
            return rnd(2) == 0 ? -magnitude : magnitude;
        }

        /// <summary>
        /// Flies the sprite along <paramref name="away"/> (Unity, on the floor) turned by
        /// <paramref name="deflection"/> until it leaves <paramref name="camera"/>'s view, then destroys it.
        /// <paramref name="facing"/> is the sprite yaw of a combatant facing +row (octant 4): the
        /// deflection is under an eighth of a turn, so the pose stays the back view.
        /// </summary>
        public async UniTask Play(Camera camera, Vector3 away, int deflection, short facing) {
            Playing++;
            try {
                Vector3 dir = Quaternion.AngleAxis(deflection * 360f / 65536f, Vector3.up)
                    * new Vector3(away.x, 0f, away.z).normalized;
                var sprite = GetComponent<DirectionalSprite>();
                long x = sprite != null ? sprite.RecordedPose.X : 0L;
                long y = sprite != null ? sprite.RecordedPose.Y : 0L;
                Vector3 step = dir * (Speed / BakCoordinateConverter.WorldScale);
                float frame = (float)(1.0 / Core.GameOptions.ArenaFramesPerSecond);
                // One gait step every other frame for the originals (3 a cell); a package's idle run scales it
                // (DirectionalSprite.GaitStepsPerCell, TASK-1166): steps due after frame i = i x perCell / (2 x 3) + 1.
                int stepped = 0;
                for (var i = 0; i < MaxFrames && this != null; i++) {
                    transform.position += step;
                    x += (long)(dir.x * Speed);
                    y += (long)(dir.z * Speed);
                    if (sprite != null) {
                        sprite.SetPose(x, y, facing);
                        int perCell = sprite.GaitStepsPerCell;
                        while (stepped < i * perCell / (2 * CreatureAnimationResolver.GaitStepsPerCell) + 1) {
                            sprite.AdvanceGait();
                            stepped++;
                        }
                    }
                    if (camera == null || !InView(camera, transform.position)) {
                        break;
                    }
                    await UniTask.Delay(System.TimeSpan.FromSeconds(frame));
                }
            } finally {
                Playing--;
                if (this != null) {
                    Destroy(gameObject);
                }
            }
        }

        private static bool InView(Camera camera, Vector3 point) {
            Vector3 v = camera.WorldToViewportPoint(point);
            return v.z > 0f && v.x >= 0f && v.x <= 1f && v.y >= 0f && v.y <= 1f;
        }
    }
}
