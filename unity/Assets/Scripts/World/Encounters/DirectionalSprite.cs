namespace BakAgain.World.Encounters {
    using BakAgain.Core;
    using BakAgain.World.Converters;
    using Cysharp.Threading.Tasks;
    using GameData.Resources.Animation;
    using GameData.Resources.World;
    using System.Collections.Generic;
    using UnityEngine;

    /// <summary>
    /// Re-picks a creature sprite's directional frame as the camera moves around it.
    /// </summary>
    /// <remarks>
    /// <b><see cref="BillboardSprite"/> turns the QUAD; this turns the PICTURE ON it.</b> The two
    /// are easy to conflate, and having only the first is what made a mordel show its face while
    /// the party walked behind it: the billboard kept the quad square to the camera, but the
    /// texture stayed whichever of the eight facings was resolved once at build time.
    ///
    /// <para><b>Only the column changes.</b> The creature's mesh set is fixed — walk or downed, and
    /// which one is a property of the actor, not the view (see
    /// <c>EncounterActorSpriteBuilder.FaceFor</c>). This re-reads
    /// <see cref="EncounterActorPose.SpriteColumn"/> for the current octant and swaps to that
    /// column's face, which is a different bitmap, a differently-sized quad and possibly a mirror.
    /// </para>
    ///
    /// <para><b>Frames are built lazily and kept.</b> A creature has at most five walk columns and
    /// the party rarely sees them all, so building every one at spawn would cost five texture loads
    /// per actor for frames most of them never show. Each column is built the first time it is
    /// needed and cached on the component; the underlying texture load is cached by key in the
    /// render context, so two mordels facing the same way share one.</para>
    ///
    /// <para><b>An in-flight build does not block the current frame.</b> Until a column's art is
    /// ready the actor keeps the one it has, which reads as a slightly late turn rather than a
    /// flicker to nothing.</para>
    /// </remarks>
    public sealed class DirectionalSprite : MonoBehaviour {
        private readonly Dictionary<int, Built> _built = new Dictionary<int, Built>();

        private WorldEntityRenderContext _ctx;
        private Camera _camera;
        private MeshRecord _mesh;
        private string _setName;
        private int _extent;
        private int _kind;
        private long _worldX;
        private long _worldY;
        private short _facing;
        private int _currentColumn = -1;

        /// <summary>Whether the column now applied is the mirrored one.</summary>
        /// <remarks>
        /// <b>The column alone does not identify a facing.</b> The walking columns are
        /// { 0, 3, 6, 9, 12, 9, 6, 3 } and <c>SpriteColumn</c> mirrors at octant >= 5, so octants
        /// 7/1, 6/2 and 5/3 are the SAME column drawn with opposite handedness — five sheets
        /// covering eight facings. Tracking only the number meant turning from right-facing to
        /// left-facing left the number unchanged, the "already showing it" test passed, and the
        /// sprite never turned (TASK-595).
        /// </remarks>
        private bool _currentMirrored;

        private bool _building;

        // The gait, for WalkingKind only. Stepped by RoamingActor.Step so an actor animates exactly
        // when it moves — a stationary pattern never steps, so it never walks on the spot, and no
        // clock has to be invented for it.
        private int _frame;
        private bool _advancing = true;

        // A creature package (TASK-1166) draws this actor instead of its COMBAT.TBL faces when set; chosen once, by
        // EncounterActorSpriteBuilder. The "column" is then a SHEET FRAME index, and the gait a position in the idle run.
        private CreaturePackage _package;
        private int _colorSet = -1;
        private double _worldPerSheetPixel;
        private int _walkCarry;

        /// <summary>The package this actor is drawn from, or null for the original's art.</summary>
        public CreaturePackage Package => _package;

        /// <summary>Sheet frame on screen for a package actor's standing picture (the idle run's frame at the gait).</summary>
        public int PackageFrameShown => _package == null ? -1 : ColumnFor(CurrentOctant, out _);

        /// <summary>
        /// Draw this actor from <paramref name="package"/>. Called by the builder before <see cref="Bind"/>, whose
        /// column is then the sheet frame it drew.
        /// </summary>
        public void UsePackage(CreaturePackage package, int colorSet, double worldPerSheetPixel) {
            _package = package;
            _colorSet = colorSet;
            _worldPerSheetPixel = worldPerSheetPixel;
        }

        /// <summary>
        /// A package frame's texture and billboard, through hit colour <paramref name="rung"/> (Classic, and an
        /// indexed sheet only: Enhanced tints in the shader). Null texture when the sheet cannot be drawn.
        /// </summary>
        public async UniTask<(Texture2D Tex, Mesh Mesh, Vector3 Scale)> BuildPackageFrameAsync(int sheetFrame, int rung) {
            if (sheetFrame < 0 || sheetFrame >= _package.Frames.Count) {
                return (null, null, default);
            }
            if (_frames.TryGetValue((sheetFrame, rung), out var cached)) {
                return cached;
            }
            (Texture2D sheet, SheetRect rect) = await _ctx.PackageFrameTextureAsync(_package, sheetFrame, _colorSet, gameObject, rung);
            if (sheet == null) {
                return (null, null, default);
            }
            (Mesh mesh, Vector3 scale) = TblSpriteConverter.BuildBillboard(
                _package.Frames[sheetFrame] with { SheetRect = rect },
                CreatureAnimationResolver.FrameWorldPerSheetPixel(_package, sheetFrame, _worldPerSheetPixel),
                sheet.width, sheet.height);
            _ctx.TrackMesh(mesh);
            if (_frames.TryGetValue((sheetFrame, rung), out var raced)) {
                Destroy(mesh);   // another call built it meanwhile
                return raced;
            }
            _frames[(sheetFrame, rung)] = (sheet, mesh, scale);
            return (sheet, mesh, scale);
        }

        // Package pictures built for this actor (swings replay them), by frame and tint rung.
        private readonly Dictionary<(int, int), (Texture2D Tex, Mesh Mesh, Vector3 Scale)> _frames = new();

        // The meshes are this actor's own; the zone only frees what it tracks when it unloads, so an actor
        // that comes and goes (a wanderer, every swing) piled them up until then (TASK-1306).
        private void OnDestroy() {
            var owned = new HashSet<Mesh>();
            foreach (Built b in _built.Values) owned.Add(b.Mesh);
            foreach (var f in _frames.Values) owned.Add(f.Mesh);
            foreach (Mesh m in owned) {
                if (m != null) Destroy(m);
            }
        }

        /// <summary>
        /// Gait steps per cell walked: 3 for the originals (WorldRuntime), scaled with a package's idle run
        /// (<see cref="CreatureAnimationResolver.WalkStepsPerCell"/>) so the legs cover the same stride.
        /// </summary>
        public int GaitStepsPerCell => _package == null
            ? CreatureAnimationResolver.GaitStepsPerCell
            : CreatureAnimationResolver.WalkStepsPerCell(_package, CurrentOctant);

        /// <summary>
        /// The gait for one roaming step: one frame for the originals, a package's share of
        /// <see cref="GaitStepsPerCell"/> (carried, so 6 steps a cell advance twice a step).
        /// </summary>
        public void WalkStep() {
            _walkCarry += GaitStepsPerCell;
            while (_walkCarry >= CreatureAnimationResolver.GaitStepsPerCell) {
                _walkCarry -= CreatureAnimationResolver.GaitStepsPerCell;
                AdvanceGait();
            }
        }

        /// <summary>How many positions the standing idle loops over: the package's idle run, else the gait's.</summary>
        public int IdleLoopLength => _package == null
            ? EncounterActorPose.WalkFrames
            : CreatureAnimationResolver.RunFor(_package, CreatureAnimationKind.Idle, CurrentOctant).FrameIndices.Count;

        /// <summary>
        /// Arena frames a package actor's standing picture holds (<see cref="CreatureAnimationResolver.PackageFrameTicks"/>
        /// for the idle frame now shown); the idle animator's delay for a package actor.
        /// </summary>
        public int PackageIdleTicks(int roll, bool first) {
            CreatureAnimationResolver.PackageRun run =
                CreatureAnimationResolver.RunFor(_package, CreatureAnimationKind.Idle, CurrentOctant);
            int shown = CreatureAnimationResolver.LoopShown(_frame, run.FrameIndices.Count, run.Direction);
            return CreatureAnimationResolver.PackageFrameTicks(_package, run, shown, roll, first);
        }

        private struct Built {
            public Mesh Mesh;
            public Material Material;
            public Vector3 Scale;
        }

        /// <param name="mesh">The creature's chosen mesh set — walk or downed, already resolved.</param>
        /// <param name="column">The column the builder already drew, so it is not rebuilt.</param>
        public void Bind(WorldEntityRenderContext ctx, Camera camera, MeshRecord mesh,
            string setName, int extent, int kind, long worldX, long worldY, short facing,
            int column, Mesh builtMesh, Material builtMaterial, Vector3 builtScale) {
            _ctx = ctx;
            _camera = camera;
            _mesh = mesh;
            _setName = setName;
            _extent = extent;
            _kind = kind;
            _worldX = worldX;
            _worldY = worldY;
            _facing = facing;
            _currentColumn = column;
            // The builder already applied the mirror, so the scale's sign IS the flag — reading it
            // back keeps the two from disagreeing without widening this signature.
            _currentMirrored = builtScale.x < 0f;
            _built[Key(column, _currentMirrored)] =
                new Built { Mesh = builtMesh, Material = builtMaterial, Scale = builtScale };
        }

        private void LateUpdate() {
            if (_ctx == null || _mesh == null) {
                return;
            }

            Camera cam = _camera != null ? _camera : Camera.main;
            if (cam == null) {
                return;
            }

            // An attack run owns the picture while it plays and while it holds its last frame
            // (startCreatureBitmapAnimation @0x5ec23 and advanceCreatureAnimationFrame @0x5d37a); a facing change must not draw the standing column over it.
            if (GetComponent<AttackSwing>() is { Running: true } or { Holding: true }) {
                return;
            }
            int column = ColumnFacing(cam, out bool mirrored);
            if (column < 0 || (column == _currentColumn && mirrored == _currentMirrored)) {
                return;
            }

            if (_built.TryGetValue(Key(column, mirrored), out Built ready)) {
                Apply(ready);
                _currentColumn = column;
                _currentMirrored = mirrored;
                return;
            }
            if (!_building) {
                BuildColumnAsync(column, mirrored).Forget();
            }
        }

        /// <summary>
        /// Tells the sprite where the actor is and which way it is looking now.
        /// </summary>
        /// <remarks>
        /// <b>Without this a walking actor picks its frame from where it SPAWNED.</b> These three
        /// were set once by <see cref="Bind"/> and never again, so a roaming actor's octant was
        /// computed against its spawn point for the rest of the session — an error that grows with
        /// every step it takes, and that hides a road-follower's turn at a bend completely.
        ///
        /// <para>A note on <c>TASK-103</c>'s claim that computing from the recorded position
        /// rather than the transform "is what keeps it right for a roaming actor": the coordinate
        /// space is the real reason (the transform is a LOCAL offset under the zone root, so
        /// scaling it back up is only correct while that root sits at the origin). Keeping the
        /// fields is right; leaving them frozen was not.</para>
        /// </remarks>
        /// <summary>Whether the picture on screen is the column the recorded pose asks for now.</summary>
        public bool ShowsCurrentFacing {
            get {
                Camera cam = _camera != null ? _camera : Camera.main;
                if (cam == null) {
                    return true;
                }
                int column = ColumnFacing(cam, out bool mirrored);
                return column < 0 || (column == _currentColumn && mirrored == _currentMirrored);
            }
        }

        /// <summary>The pose the frame choice is computed against — what <see cref="SetPose"/> sets.</summary>
        public (long X, long Y, short Facing) RecordedPose => (_worldX, _worldY, _facing);

        public void SetPose(long worldX, long worldY, short facing) {
            _worldX = worldX;
            _worldY = worldY;
            _facing = facing;
        }

        /// <summary>Which column the actor presents to the camera right now.</summary>
        /// <remarks>
        /// The inverse of <c>BakCoordinateConverter.ConvertPosition</c>, which maps
        /// <c>(x, y)</c> to <c>(x, _, y)</c> over the shared world scale — so the camera's x and z
        /// scale back up to BaK's x and y. The transform is a local offset under the zone root, so
        /// reading it back would only be correct while that root sits at the origin; the recorded
        /// world position is unambiguous. <see cref="SetPose"/> keeps it current.
        /// </remarks>
        private int ColumnFacing(Camera cam, out bool mirrored) {
            mirrored = false;
            Vector3 p = cam.transform.position;
            long dx = (long)(p.x * BakCoordinateConverter.WorldScale) - _worldX;
            long dy = (long)(p.z * BakCoordinateConverter.WorldScale) - _worldY;
            ushort angle = GameData.Resources.Combat.ArenaFacing.HeadingTo(dx, dy);
            int octant = EncounterActorPose.Octant(angle, _facing);
            if (_package != null) {
                return ColumnFor(octant, out mirrored);
            }
            int column = EncounterActorPose.SpriteColumn(
                BakAgain.Combat.CreatureAnimations.Rules, _kind, octant, out mirrored);

            // *** THE COLUMN IS THE BASE OF THE FACING'S THREE-FRAME GROUP, NOT A SINGLE SPRITE. ***
            // The walking columns (the idle rule's runs) are { 0, 3, 6, 9, 12, 9, 6, 3 } — stride 3, which is
            // exactly WalkFrames.
            // So the gait selects within the group and the facing selects the group. Until this was
            // added the frame was always the group's first, and every roaming actor slid along with
            // its legs frozen mid-stride.
            //
            // DownedKind is deliberately excluded: its table has stride 4 and one pose per quadrant,
            // so adding a frame there would index a neighbouring facing's art.
            return _kind == EncounterActorPose.WalkingKind ? column + _frame : column;
        }

        /// <summary>
        /// Take one step of the walk cycle.
        /// </summary>
        /// <remarks>
        /// <b>Called from the actor's own step, not from a timer.</b> Roaming actors advance only
        /// when the party moves (<c>WorldRuntime</c> accumulates party distance and issues whole
        /// ticks), so tying the gait to the step reproduces the original's coupling for free: an
        /// actor that is not moving is not animating, and the walk speed follows the world's own
        /// pace rather than a frame rate.
        ///
        /// <para>The cycle is <see cref="EncounterActorPose.Advance"/>'s — 0, 1, 2, 1, 0 …, a
        /// ping-pong rather than a loop, so the leg swings back instead of snapping. Its rule is
        /// NOT the combat creature's; see that method's remarks.</para>
        ///
        /// <para><b>It advances for every kind and is CONSUMED only by the walking one.</b> Keeping
        /// the kind test in one place — <see cref="ColumnFacing"/>, where the frame is actually
        /// used — means the two cannot disagree about which kinds have a gait. The cost is a
        /// counter ticking unread on a downed actor, which is nothing.</para>
        /// </remarks>
        public void AdvanceGait() {
            if (_package == null) {
                EncounterActorPose.Advance(ref _frame, ref _advancing);
                return;
            }
            CreatureAnimationResolver.PackageRun run =
                CreatureAnimationResolver.RunFor(_package, CreatureAnimationKind.Idle, CurrentOctant);
            CreatureAnimationResolver.AdvanceLoop(ref _frame, ref _advancing, run.FrameIndices.Count, run.Direction);
        }

        /// <summary>The gait one position back: <see cref="AdvanceGait"/> undone (the creature viewer's step back).</summary>
        public void BackGait() {
            if (_package != null) {
                CreatureAnimationResolver.PackageRun run =
                    CreatureAnimationResolver.RunFor(_package, CreatureAnimationKind.Idle, CurrentOctant);
                if (run.Direction != PlayDirection.PingPong) {
                    int n = run.FrameIndices.Count;
                    _frame = n > 1 ? (_frame % n + n - 1) % n : 0;
                    return;
                }
            }
            _advancing = !_advancing;   // a ping-pong backs up by going the other way for one step
            AdvanceGait();
            _advancing = !_advancing;
        }

        /// <summary>
        /// A package actor's sheet frame for <paramref name="octant"/>: standing, the idle run's frame at the gait;
        /// a body, the last frame its death run shows (spec: the corpse is the death tag's last frame, nearest facing).
        /// </summary>
        private int ColumnFor(int octant, out bool mirrored) {
            bool downed = _kind == EncounterActorPose.DownedKind;
            CreatureAnimationResolver.PackageRun run = CreatureAnimationResolver.RunFor(_package,
                downed ? CreatureAnimationKind.Death : CreatureAnimationKind.Idle, octant);
            mirrored = run.Mirrored;
            if (downed) {
                IReadOnlyList<int> order = CreatureAnimationResolver.PlayOrder(run);
                return run.FrameIndices[order[order.Count - 1]];
            }
            return run.FrameIndices[CreatureAnimationResolver.LoopShown(_frame, run.FrameIndices.Count, run.Direction)];
        }

        /// <summary>
        /// Starts this sprite mid-stride instead of at frame 0.
        /// </summary>
        /// <remarks>
        /// <b>For a sprite that replaces one that was already walking.</b> A combat redraw destroys
        /// and rebuilds the arena, so without this every step ends by snapping the legs back to the
        /// start of the cycle. The frame it resumes from is kept on the combatant, which outlives
        /// the GameObject — see <c>Combatant.GaitFrame</c>.
        ///
        /// <para>No invalidation is needed: the frame is part of what <see cref="ColumnFacing"/>
        /// computes, so the next <c>LateUpdate</c> sees a different column and rebuilds it.</para>
        /// </remarks>
        public void SeedGait(int frame, bool advancing) {
            _frame = frame;
            _advancing = advancing;
        }

        /// <summary>The gait frame the walking columns are offset by — 0..2.</summary>
        /// <remarks>
        /// Exposed for the same reason <see cref="RecordedPose"/> is: the frame the sprite will
        /// draw is otherwise unobservable, and "the actor moved" is not evidence that its legs did.
        /// </remarks>
        public int GaitFrame => _frame;

        /// <summary>The sheet column drawn now (mirrored or not), -1 before the first build.</summary>
        public int Column => _currentColumn;

        /// <summary>Which way the ping-pong is currently running — the other half of the frame.</summary>
        /// <remarks>
        /// Frame 1 appears twice per cycle, once going up and once coming back, so the frame alone
        /// does not say where the gait is. Both are needed to resume it — see <see cref="SeedGait"/>.
        /// </remarks>
        public bool GaitAdvancing => _advancing;

        /// <summary>
        /// The octant this sprite is currently drawn from, 0..7, or -1 with no camera.
        /// </summary>
        /// <remarks>
        /// Exposed so an animation that indexes its frames BY FACING can reuse the one computation
        /// that already gets this right, rather than deriving a second answer that could disagree.
        /// The creature-bitmap animations do exactly that: mode 3 forces the octant even and then
        /// mirrors it, and their frame base is a function of the result.
        /// </remarks>
        public int CurrentOctant {
            get {
                Camera cam = _camera != null ? _camera : Camera.main;
                if (cam == null) {
                    return -1;
                }
                Vector3 p = cam.transform.position;
                long dx = (long)(p.x * BakCoordinateConverter.WorldScale) - _worldX;
                long dy = (long)(p.z * BakCoordinateConverter.WorldScale) - _worldY;
                return EncounterActorPose.Octant(
                    GameData.Resources.Combat.ArenaFacing.HeadingTo(dx, dy), _facing);
            }
        }

        private int _hitRung;
        /// <summary>The hit colour this sprite is drawn in; 0 for none.</summary>
        internal int HitRung => _hitRung;
        /// <summary>When (<c>Time.time</c>) the current hit colour was put on; the idle recoil counts from here.</summary>
        internal float HitShownAt { get; private set; }
        // The rung the texture is built through: Classic's hit; always 0 in Enhanced.
        private int _tintRung;

        /// <summary>The shader's flash for the hit this sprite shows: none in Classic, whose flash is the texture.</summary>
        internal Color HitFlash => GameOptions.Enhanced ? SpellVfx.HitFlash(_hitRung) : Color.clear;

        /// <summary>
        /// Draw this sprite in hit colour <paramref name="rung"/>: Classic rebuilds it through RED/GREEN/WHITE/BLUE.RMP,
        /// Enhanced tints it in the shader, whatever its art (TASK-1167).
        /// </summary>
        /// <remarks>
        /// <b>This is what a hit reaction looks like.</b> The original re-tints a struck actor for
        /// two redraws through a colour remap picked by <c>hitReactionDir</c> (red for a blow), rather
        /// than being moved — see <c>HitReaction</c>
        /// for why a displacement would be inventing the effect.
        ///
        /// <para>The built-column cache is keyed by rung as well as column, so switching back costs
        /// nothing after the first flash and the two variants cannot be confused for each other.</para>
        /// </remarks>
        public void SetTintRung(int rung) {
            if (rung == _hitRung) {
                return;
            }
            _hitRung = rung;
            HitShownAt = Time.time;
            if (GameOptions.Enhanced) {
                SpellVfx.SetSpriteFlash(GetComponent<Renderer>(), HitFlash);
                return;
            }
            _tintRung = rung;
            // Force LateUpdate to resolve again: the column number has not changed, only which
            // texture it should be drawn from.
            _currentColumn = -1;
        }

        /// <summary>Cache key for a built column — the rung is part of the identity, not a mode.</summary>
        /// <remarks>
        /// <b>And so is the mirror.</b> The handedness lives in the entry's <c>Scale</c>, so two
        /// facings that share a column — octants 7/1, 6/2, 5/3 — differ only in the sign of x. With
        /// the flag out of the key they collided, and whichever was built first was handed to both:
        /// walk past an actor and it faced the same way from either side (TASK-595).
        /// </remarks>
        private int Key(int column, bool mirrored) =>
            (mirrored ? 1 << 30 : 0) | (_tintRung << 24) | (column & 0xFFFFFF);

        private async UniTaskVoid BuildColumnAsync(int column, bool mirrored) {
            _building = true;
            try {
                Texture2D tex;
                Mesh mesh;
                Vector3 scale;
                if (_package != null) {
                    (tex, mesh, scale) = await BuildPackageFrameAsync(column, _tintRung);
                    if (tex == null || this == null || _ctx == null) {
                        return;
                    }
                } else {
                    IReadOnlyList<MeshFaceRecord> faces = _mesh.MeshFaces;
                    if (faces == null || column < 0 || column >= faces.Count
                        || !(faces[column] is SpriteBMeshFace face)) {
                        return;
                    }

                    tex = await _ctx.LoadSpriteTextureAsync(
                        $"{_setName}#{face.BitmapIndex}", gameObject, _tintRung);
                    // The component can be torn down mid-load — leaving a zone during a turn is the
                    // ordinary way this happens, not an edge case.
                    if (tex == null || this == null || _ctx == null) {
                        return;
                    }

                    (mesh, scale) = TblSpriteConverter.BuildBillboard(
                        face, Mathf.Abs(_extent), tex.width, tex.height);
                    _ctx.TrackMesh(mesh);
                }

                var built = new Built {
                    Mesh = mesh,
                    Material = _ctx.GetSpriteMaterial(tex),
                    Scale = mirrored ? new Vector3(-scale.x, scale.y, scale.z) : scale,
                };
                _built[Key(column, mirrored)] = built;

                // Re-check before applying: the camera may have moved on while this loaded, and
                // painting a stale column would be a visible step backwards.
                Camera cam = _camera != null ? _camera : Camera.main;
                if (cam != null && ColumnFacing(cam, out bool stillMirrored) == column
                    && stillMirrored == mirrored) {
                    Apply(built);
                    _currentColumn = column;
                    _currentMirrored = mirrored;
                }
            } finally {
                _building = false;
            }
        }

        private void Apply(Built built) {
            var filter = GetComponent<MeshFilter>();
            if (filter != null) {
                filter.sharedMesh = built.Mesh;
            }
            var renderer = GetComponent<MeshRenderer>();
            if (renderer != null) {
                renderer.sharedMaterial = built.Material;
            }
            transform.localScale = built.Scale;
        }
    }
}
