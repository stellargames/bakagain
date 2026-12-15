namespace BakAgain.World.Encounters {
    using Cysharp.Threading.Tasks;
    using BakAgain.World.Converters;
    using GameData.Resources.Animation;
    using GameData.Resources.World;
    using UnityEngine;

    /// <summary>
    /// Plays a creature's four-frame collapse on the body that has just appeared.
    /// </summary>
    /// <remarks>
    /// <b>It runs on the CORPSE, not on the living sprite, and that is what makes it cheap.</b> The
    /// picture the arena already draws for a body is the death run's LAST frame — the downed mesh's
    /// columns for a mordel are bitmaps 18, 22 and 26, exactly the fourth frame of each four-frame
    /// run (15..18, 19..22, 23..26). So the animation counts back three from the frame this
    /// GameObject was built with and ends on it, which means the hand-off is a no-op: the last frame
    /// drawn is the frame that would have been there anyway.
    ///
    /// <para><b>The mesh is rebuilt per frame rather than swapped.</b> The images differ in size —
    /// a creature standing and a creature collapsed are not the same rectangle — and
    /// <c>TblSpriteConverter.BuildBillboard</c> takes the texture's own dimensions, so a shared quad
    /// would stretch them.</para>
    ///
    /// <para><b>Timing is the original's.</b> <c>combat_actor_play_anim_sprite1</c> @0x5ef0c passes
    /// <c>frameDelay 4</c> on the animation clock, which is the ARENA FRAME (<see cref="GameData.Resources.Combat.ArenaFrame"/>):
    /// each picture holds four drawn frames, ~0.25 s, ~1 s for the run.</para>
    ///
    /// <para><b>Whether it has played lives on the COMBATANT</b>, because a corpse is rebuilt on
    /// every combat redraw and a flag here would make the body fall over again each time.</para>
    /// </remarks>
    public sealed class DeathCollapse : MonoBehaviour {
        /// <summary>
        /// Whether a blow is still on its way, so a body must not start falling yet: a melee swing,
        /// a projectile in flight, or a spell's effect still playing (TASK-1073, TASK-1107).
        /// </summary>
        public static bool HeldBack =>
            AttackSwing.Playing > 0 || ProjectileFlight.Flying > 0 || ProjectileFlight.Armed > 0
            || SpellVfx.Draining > 0;

        /// <summary>Frames in the run — <c>framesPerDir</c>, the Death rule's (TASK-1166).</summary>
        public static int Frames => DeathRule.FramesPerFacing;

        private static AnimationRule DeathRule => BakAgain.Combat.CreatureAnimations.Rules.Animations[CreatureAnimationKind.Death];

        /// <summary>The bitmap index currently on screen, or -1 before the run starts.</summary>
        /// <remarks>
        /// Exposed for the reason <c>DirectionalSprite.GaitFrame</c> is: which picture a sprite is
        /// showing is otherwise unobservable, and "the component was attached" is not evidence that
        /// the body actually fell.
        /// </remarks>
        public int CurrentFrame { get; private set; } = -1;

        private WorldEntityRenderContext _ctx;
        private SpriteBMeshFace _face;
        private string _setName;
        private int _lastFrame;
        private bool _vanish;
        private int _extent;
        private int _hitRung;

        /// <summary>The hit colour the picture on screen is drawn through: the killing blow's recoil on
        /// the run's first picture, 0 after (TASK-1100 D5).</summary>
        public int CurrentRung { get; private set; }

        /// <summary>Start the collapse. Does nothing without a creature set to read frames from.</summary>
        /// <param name="standIn">The victim's living sprite, kept from the previous redraw: shown instead of the
        /// body until the swing that killed it has ended, then destroyed. Null when there is none.</param>
        public UniTask Play(WorldEntityRenderContext ctx,
            SpriteBMeshFace face,
            string setName, int lastFrame, int extent, GameObject standIn = null, bool vanish = false,
            int hitRung = 0) {
            _standIn = standIn;
            _hitRung = hitRung;
            _vanish = vanish;
            // A package creature falls through its own death tag, from the facing it is seen from (TASK-1166).
            if (ctx != null && GetComponent<DirectionalSprite>() is { Package: { } package } sprite) {
                _ctx = ctx;
                CreatureAnimationResolver.PackageRun run =
                    CreatureAnimationResolver.RunFor(package, CreatureAnimationKind.Death, sprite.CurrentOctant);
                _pictures = AttackSwing.PackagePictures(sprite, run);
                _runMirrored = run.Mirrored;
                return RunAsync();
            }
            if (ctx == null || face == null || string.IsNullOrEmpty(setName)
                || lastFrame < Frames - 1) {
                DropStandIn();
                if (vanish) {
                    Destroy(gameObject);   // no run to play: it is simply gone
                }
                return UniTask.CompletedTask;
            }
            _ctx = ctx;
            _face = face;
            _setName = setName;
            _lastFrame = lastFrame;
            _extent = extent;
            _pictures = OriginalPictures();
            return RunAsync();
        }

        private System.Collections.Generic.List<AttackSwing.Picture> _pictures;

        // A package run's own mirror (as AttackSwing's); null for the originals, which keep the builder's.
        private bool? _runMirrored;

        private System.Collections.Generic.List<AttackSwing.Picture> OriginalPictures() =>
            OriginalPictures(_ctx, _face, _setName, _lastFrame, _extent, gameObject);

        /// <summary>The original death run's pictures: <see cref="FramesFor"/> of the creature's set through the body's face.</summary>
        internal static System.Collections.Generic.List<AttackSwing.Picture> OriginalPictures(WorldEntityRenderContext ctx,
            SpriteBMeshFace face, string setName, int lastFrame, int extent, GameObject owner) {
            AnimationDuration duration = DeathRule.Duration;
            var pictures = new System.Collections.Generic.List<AttackSwing.Picture>();
            foreach (int index in FramesFor(lastFrame)) {
                pictures.Add(new AttackSwing.Picture(index, async rung => {
                    Texture2D tex = await ctx.LoadSpriteTextureAsync($"{setName}#{index}", owner, rung);
                    if (tex == null || owner == null) {
                        return (tex, null, default);
                    }
                    (Mesh mesh, Vector3 scale) = TblSpriteConverter.BuildBillboard(
                        face, Mathf.Abs(extent), tex.width, tex.height);
                    ctx.TrackMesh(mesh);
                    return (tex, mesh, scale);
                }, first => AttackSwing.StepSeconds(duration, first)));
            }
            return pictures;
        }

        /// <summary>
        /// The pictures a run shows, in order: the four death frames, ending on the last, which stays
        /// (sprite1 is four frames, the original's combat_actor_play_anim_sprite1 @0x5ef0c; a non-0 slot holds end_frame).
        /// </summary>
        public static int[] FramesFor(int lastFrame) {
            int count = Frames;
            var frames = new int[count];
            for (int i = 0; i < count; i++) {
                frames[i] = lastFrame - (count - 1) + i;
            }
            return frames;
        }

        /// <summary>Falls still playing; the arena counts them as busy (the original waits for
        /// <c>combat_actor_play_anim_sprite1</c>, the original's handleActorDeath @0x5f5f6 / the original's startCreatureBitmapAnimation @0x5ec23).</summary>
        public static int Playing { get; private set; }

        // *** ONE FALL AT A TIME. *** Each death blocks until its run has played (handleActorDeath @0x5f5f6,
        // the original's startCreatureBitmapAnimation @0x5ec23), so one spell that kills several plays them in the order they died;
        // the arena starts them on one redraw, so they queue here (TASK-1125 #2).
        private static readonly System.Collections.Generic.List<DeathCollapse> Line = new();

        internal static void EnterLine(DeathCollapse fall) => Line.Add(fall);

        /// <summary>The living sprites still standing in for a body whose blow has not landed. They go on
        /// breathing: the original redraws, and so steps, every actor through the flight (Combat_AnimateProjectileToTarget @0x2236d,
        /// The original's renderCombatGridScene @0x5dea8 -> the original's worldRender_actorAtTile @0x21f05), and the victim dies only in apply_damage after it (TASK-1227).</summary>
        internal static System.Collections.Generic.IEnumerable<ArenaCombatant> StandIns() {
            foreach (DeathCollapse fall in Line) {
                if (fall != null && fall._standIn != null && fall._standIn.GetComponent<ArenaCombatant>() is { } marker) {
                    yield return marker;
                }
            }
        }

        internal static void LeaveLine(DeathCollapse fall) {
            if (Line.Remove(fall)) {
                LineMoved?.Invoke();
            }
        }

        /// <summary>Called when a fall ends and the next in line starts: its number floats then (TASK-1232).</summary>
        internal static System.Action LineMoved;

        /// <summary>Whether this body still waits for another to fall. Its apply_damage has not run yet in the
        /// original, which kills one at a time (handleActorDeath @0x5f5f6), so its number is not up either (TASK-1232).</summary>
        internal static bool WaitsBehindAnother(DeathCollapse fall) =>
            fall != null && Line.Contains(fall) && !IsFirstInLine(fall);

        internal static bool IsFirstInLine(DeathCollapse fall) {
            Line.RemoveAll(f => f == null);   // a redraw that cleared the arena
            return Line.Count > 0 && Line[0] == fall;
        }

        private async UniTask RunAsync() {
            Playing++;
            EnterLine(this);
            try {
                await RunCoreAsync();
            } finally {
                LeaveLine(this);
                Playing--;
                // A creature that vanishes leaves the field once its run has played (handleActorDeath @0x5f5f6).
                if (_vanish && this != null) {
                    Destroy(gameObject);
                }
            }
        }

        private GameObject _standIn;

        private void DropStandIn() {
            if (_standIn != null) {
                Destroy(_standIn);
            }
            _standIn = null;
        }

        private void OnDestroy() => DropStandIn();

        private async UniTask RunCoreAsync() {
            var filter = GetComponent<MeshFilter>();
            var renderer = GetComponent<MeshRenderer>();
            if (filter == null || renderer == null) {
                DropStandIn();
                return;
            }

            // *** THE BODY FALLS AFTER THE BLOW. *** The original's swing blocks, then apply_damage plays this
            // run (resolveSwingAttack @0x5fc69 then 226). Until the swing has ended the victim is drawn alive, by its own sprite
            // from the last redraw; the body stays hidden (TASK-1073, forum p=54). The swing starts on this same
            // redraw, so give it a frame to register before asking.
            renderer.enabled = false;
            await UniTask.Yield();
            await UniTask.WaitWhile(() => HeldBack || (this != null && !IsFirstInLine(this)));
            if (this == null) {
                return;
            }

            // All four, ending on the last picture: the body is hidden until the run starts (above), so
            // the corpse the rebuild left is not on screen to finish it (TASK-1100).
            // *** THE KILLING BLOW FLASHES TOO. *** The recoil lasts two render steps from the hit
            // (HitReaction.Ticks) and the victim is drawn through it while it is still the tile's
            // occupant (renderCombatGridScene @0x5dea8), so the run's first picture carries it (TASK-1100 D5).
            bool first = true;
            // Enhanced tints in the shader (TASK-1167); read once, so switching mid-fall leaves no tint behind.
            bool inShader = BakAgain.Core.GameOptions.Enhanced;
            foreach (AttackSwing.Picture picture in _pictures) {
                bool firstPicture = first;
                int rung = first ? _hitRung : 0;
                first = false;
                (Texture2D tex, Mesh mesh, Vector3 scale) = await picture.Build(inShader ? 0 : rung);
                if (this == null) {
                    return;
                }
                if (tex == null || _ctx == null) {
                    renderer.enabled = true;   // no run to play: show the body as built
                    DropStandIn();
                    return;
                }

                filter.sharedMesh = mesh;
                CurrentFrame = picture.Id;
                if (inShader && rung != CurrentRung) {
                    SpellVfx.SetSpriteFlash(renderer, SpellVfx.HitFlash(rung));
                }
                CurrentRung = rung;
                renderer.sharedMaterial = _ctx.GetSpriteMaterial(tex);
                if (!renderer.enabled) {
                    renderer.enabled = true;   // the run's first picture replaces the stand-in, no gap between
                    DropStandIn();
                }
                // The originals keep the mirroring the builder chose, a package its run's; only the magnitude comes from the frame.
                bool flip = _runMirrored ?? transform.localScale.x < 0;
                transform.localScale = new Vector3(
                    flip ? -scale.x : scale.x, scale.y, scale.z);

                await UniTask.Delay(System.TimeSpan.FromSeconds(picture.Seconds(firstPicture)),
                    ignoreTimeScale: false);
                if (this == null) {
                    return;
                }
            }
        }
    }
}
