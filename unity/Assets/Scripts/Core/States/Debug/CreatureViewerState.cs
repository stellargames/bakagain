namespace BakAgain.Core.States.Debug {
    using System.Collections.Generic;
    using System.Linq;
    using BakAgain.ResourceManagement;
    using BakAgain.UI.InputCore;
    using BakAgain.ResourceManagement.Converters;
    using BakAgain.World;
    using BakAgain.World.Encounters;
    using BakAgain.World.Rendering;
    using Cysharp.Threading.Tasks;
    using GameData.Resources.Animation;
    using GameData.Resources.Combat;
    using GameData.Resources.Palette;
    using GameData.Resources.World;
    using Microsoft.Extensions.Logging;
    using TMPro;
    using UnityEngine;
    using UnityEngine.UI;
    using Color = UnityEngine.Color;

    /// <summary>
    /// Every creature, every animation, through the arena's own drawing path, with whatever mods are active
    /// (TASK-1210): for checking the Smooth Animation mod's in-between frames and the sprite shaders.
    /// </summary>
    public class CreatureViewerState {
        private const int Zones = 12;
        private int _zone = 1;
        private const float GaitSeconds = 0.12f;

        private readonly ILogger<CreatureViewerState> _logger;
        private readonly IResourceProviderService _resources;

        private Camera _camera;
        private GameObject _root;
        private WorldEntityRenderContext _ctx;
        private EncounterActorSpriteBuilder _builder;
        private SpellVfx _vfx;
        private List<(int Id, string Name)> _creatures = new();
        private int _index;
        private short _facing;
        private GameObject _actor;
        private GameObject _source;
        private readonly Combatant _target = new();
        private readonly Combatant _caster = new();
        private string _mode = "Idle";
        private bool _paused;
        private float _nextGait;
        private TextMeshProUGUI _title;
        private TextMeshProUGUI _readout;

        public CreatureViewerState(ILogger<CreatureViewerState> logger, IResourceProviderService resources) {
            _logger = logger;
            _resources = resources;
        }

        public async UniTask RunAsync() {
            foreach (Camera cam in Camera.allCameras) {
                cam.enabled = false;
            }
            _camera = new GameObject("CreatureViewerCamera").AddComponent<Camera>();
            _camera.tag = "MainCamera";
            _camera.clearFlags = CameraClearFlags.SolidColor;
            _camera.backgroundColor = new Color(0.25f, 0.3f, 0.25f);
            _camera.nearClipPlane = 0.1f;
            _root = new GameObject("CreatureViewerRoot");
            _source = new GameObject("SpellSource");
            _source.transform.SetParent(_root.transform);

            await UsePaletteAsync();
            _builder = new EncounterActorSpriteBuilder(_resources, _logger);
            _vfx = new SpellVfx(c => c == _target ? _actor?.transform : _source.transform, () => _root.transform,
                () => _ctx.Palette, () => _camera,
                (id, parent) => _builder.BuildEffectSpriteAsync(id, _zone, parent, _ctx, _root),
                () => Quaternion.identity, (who, cells) => new List<Vector3>());

            var bitmaps = await _resources.LoadAssetAsync<GameData.Resources.Creature.CreatureBitmaps>("BNAMES.DAT", _root);
            _creatures = bitmaps.Creatures.Select(c => (c.CreatureId, c.Name)).OrderBy(c => c.CreatureId).ToList();
            BuildUi();
            _root.AddComponent<Ticker>().Tick = Tick;
            await ShowAsync();
        }

        /// <summary>A creature takes its colours from the zone it is fought in, so the zone is a choice here.</summary>
        private async UniTask UsePaletteAsync() {
            PaletteResource palette = await _resources.LoadAssetAsync<PaletteResource>($"Z{_zone:D2}.PAL", _root);
            _ctx = WorldEntityRenderContext.Create(palette.Colors.ToUnity(), new WorldRenderProfile());
            _ctx.ResourceProvider = _resources;
        }

        private async UniTaskVoid NextZoneAsync() {
            _zone = _zone % Zones + 1;
            WorldEntityRenderContext old = _ctx;
            await UsePaletteAsync();
            Redraw();
            await UniTask.Yield();
            old.Dispose();
        }

        // ---- the creature -----------------------------------------------------------------------------------------

        private async UniTask ShowAsync(bool downed = false) {
            if (_actor != null) {
                Object.Destroy(_actor);
            }
            ClearGrid();
            if (_grid) {
                await ShowGridAsync();
                return;
            }
            if (_creatures.Count == 0) {
                return;
            }
            (int id, string name) = _creatures[_index];
            var placed = new[] { new EncounterActorPlacement.Placed(0, id, 0, 0, _facing, roams: false, downed: downed) };
            int before = _root.transform.childCount;
            if (await _builder.BuildAsync(placed, _root.transform, _ctx, _camera, _root, arena: true) == 0) {
                _title.text = $"{id} {name}: not drawn (see the log)";
                _actor = null;
                return;
            }
            _actor = _root.transform.GetChild(before).gameObject;
            Frame();
            _title.text = $"{id} {name}  ({_index + 1}/{_creatures.Count})"
                + (_actor.GetComponent<DirectionalSprite>()?.Package is { } package ? $"  [package {package.Id}]" : "  [original]")
                + $"  Z{_zone:D2}";
        }

        private void Frame() {
            _camera.rect = new Rect(0f, 0f, 1f, 1f);
            Bounds b = _actor.GetComponent<Renderer>().bounds;
            // Beyond the near-sprite fade (it dithers a sprite away inside _BakSpriteNearShow); the lens frames it.
            float d = Shader.GetGlobalFloat("_BakSpriteNearShow") + 5f;
            _camera.fieldOfView = 2f * Mathf.Atan(Mathf.Max(b.size.y, b.size.x * 0.6f) * 0.75f / d) * Mathf.Rad2Deg;
            Vector3 centre = b.center;
            _camera.transform.position = centre + new Vector3(0f, 0f, -d);
            _camera.transform.LookAt(centre);
            _source.transform.position = centre + new Vector3(-Mathf.Max(b.size.y, b.size.x), 0f, 0f);
        }

        private DirectionalSprite Sprite => _actor != null ? _actor.GetComponent<DirectionalSprite>() : null;

        private void Turn(int eighths) {
            _facing = unchecked((short)(_facing + eighths * 0x2000));
            if (Sprite is { } s) {
                (long x, long y, short _) = s.RecordedPose;
                s.SetPose(x, y, _facing);
            }
            if (_slot is { } slot) {
                PlayAsync(slot, _mode).Forget();
            }
        }

        private void Tick() {
            if (InputDriver.ModelDebug is { } keys) {
                if (keys.StepBack) {
                    Step(-1);
                } else if (keys.StepOn) {
                    Step(1);
                }
            }
            if (_grid) {
                if (!_paused && Time.unscaledTime >= _nextGait) {
                    _nextGait = Time.unscaledTime + GaitSeconds;
                    foreach ((GameObject cell, int row) in _cells) {
                        if (GridRows[row].Slot is IdleRow or WalkRow) {   // the loops keep their own frame times
                            StepCell(cell, row);
                        }
                    }
                }
                foreach ((GameObject cell, TextMeshProUGUI tag) in _frameTags) {
                    if (cell != null && tag != null && cell.GetComponentInChildren<DirectionalSprite>() is { } g) {
                        tag.text = FrameId(g);
                    }
                }
                return;
            }
            if (_paused || Sprite is not { } s || Time.unscaledTime < _nextGait) {
                Readout();
                return;
            }
            _nextGait = Time.unscaledTime + GaitSeconds;
            if (_mode == "Idle") {
                s.AdvanceGait();
            } else if (_mode == "Walk") {
                s.WalkStep();
            }
            Readout();
        }

        private void StepCell(GameObject cell, int row, int by = 1) {
            if (cell == null || cell.GetComponentInChildren<DirectionalSprite>() is not { } g) {
                return;
            }
            if (g.GetComponent<PingPong>() is { } loop) {
                loop.Next(by);
            } else if (by < 0) {
                g.BackGait();
            } else if (GridRows[row].Slot == IdleRow) {
                g.AdvanceGait();
            } else if (GridRows[row].Slot == WalkRow) {
                g.WalkStep();
            }
        }

        /// <summary>The picture a sprite shows, by the one name we talk about it by: a package's sheet frame name
        /// shortened (<see cref="Short"/>), else the original's bitmap or gait frame.</summary>
        private static string FrameId(DirectionalSprite s) {
            int shown = s.GetComponent<PingPong>() is { CurrentId: >= 0 } loop ? loop.CurrentId : s.PackageFrameShown;
            if (s.Package != null) {
                return shown >= 0 && shown < s.Package.Frames.Count && s.Package.Frames[shown].Name is { } name
                    ? Short(name) : $"{s.Package.Id} #{shown}";
            }
            return s.GetComponent<PingPong>() is { CurrentId: >= 0 } ? $"bmp {shown}" : $"gait {s.GaitFrame}";
        }

        /// <summary>A sheet frame name, short: <c>GOR 50</c> is gor50, <c>GOR 50 tween</c> gor50t; a numeric id keeps a
        /// separator (<c>21 27</c> is 21_27), or its digits would run into the frame's.</summary>
        internal static string Short(string name) {
            string[] p = name.Split(new[] { ' ' }, System.StringSplitOptions.RemoveEmptyEntries);
            if (p.Length < 2) {
                return name.ToLowerInvariant();
            }
            string id = p[0].ToLowerInvariant();
            string sep = char.IsDigit(id[^1]) ? "_" : "";
            return $"{id}{sep}{p[1]}{(p.Length > 2 && p[2] == "tween" ? "t" : "")}";
        }

        /// <summary>One picture on (<paramref name="by"/> 1) or back (-1); it pauses, so a step needs no Play/Pause first.</summary>
        private void Step(int by) {
            _paused = true;
            Time.timeScale = 0f;
            if (_grid) {
                foreach ((GameObject cell, int row) in _cells) {
                    StepCell(cell, row, by);
                }
                return;
            }
            if (Sprite is not { } s) {
                return;
            }
            if (_actor.GetComponent<PingPong>() is { } loop) {
                loop.Next(by);
            } else if (by < 0) {
                s.BackGait();
            } else if (_mode == "Walk") {
                s.WalkStep();
            } else if (_mode == "Idle") {
                s.AdvanceGait();
            } else {
                StepScaledAsync().Forget();
            }
        }

        private static async UniTaskVoid StepScaledAsync() {
            Time.timeScale = 1f;
            await UniTask.Yield(PlayerLoopTiming.PostLateUpdate);
            Time.timeScale = 0f;
        }

        private void Pause() {
            _paused = !_paused;
            Time.timeScale = _paused ? 0f : 1f;
        }

        // The animation the single view loops (a grid row's slot), or null for idle/walk.
        private int? _slot;

        /// <summary>Loops <paramref name="slot"/>'s run (an attack, or <see cref="DeathRow"/>) forward and back on the
        /// single view, so Play/Pause and Step act on it: a swing played once would end holding its last picture,
        /// which stops the idle gait too (DirectionalSprite's LateUpdate).</summary>
        private async UniTaskVoid PlayAsync(int slot, string label) {
            await ShowAsync(downed: slot == DeathRow);
            if (_actor == null) {
                return;
            }
            (int id, _) = _creatures[_index];
            if (!PingPongCell(_actor, id, slot)) {
                _readout.text = $"{label}: this creature has none";
                _slot = null;
                _mode = "Idle";
                return;
            }
            _slot = slot;
            _mode = label;
        }

        /// <summary>Rebuilds the view (another creature, palette or mode), keeping a looping animation going.</summary>
        private void Redraw() {
            if (_slot is { } slot && !_grid) {
                PlayAsync(slot, _mode).Forget();
            } else {
                ShowAsync().Forget();
            }
        }

        private void Still(string mode) {
            _slot = null;
            _mode = mode;
            ShowAsync().Forget();
        }

        private void Readout() {
            if (_readout == null) {
                return;
            }
            DirectionalSprite s = Sprite;
            AttackSwing swing = _actor != null ? _actor.GetComponent<AttackSwing>() : null;
            DeathCollapse fall = _actor != null ? _actor.GetComponent<DeathCollapse>() : null;
            _readout.text = $"{_mode}{(_paused ? " (paused)" : "")}  facing {(ushort)_facing / 0x2000}\n"
                + (s == null ? "" : $"frame {FrameId(s)}\noctant {s.CurrentOctant}  gait frame {s.GaitFrame}\n")
                + (swing != null && swing.Running ? $"swing frame {swing.CurrentFrame}\n" : "")
                + (fall != null ? $"fall rung {fall.CurrentRung}\n" : "")
                + $"{(GameOptions.Enhanced ? "Enhanced" : "Classic")}";
        }

        // ---- the grid: one creature, every animation (rows) in every facing (columns), looping (TASK-1212) ---------

        private const int IdleRow = -1;
        private const int WalkRow = -2;
        private const int DeathRow = -3;
        private const int Facings = 8;

        private static readonly (string Label, int Slot)[] GridRows = {
            ("Idle", IdleRow), ("Walk", WalkRow), ("Swing", CombatAnimSlot.Swing), ("Thrust", CombatAnimSlot.Thrust),
            ("Crossbow", CombatAnimSlot.Crossbow), ("Windup", CombatAnimSlot.Windup), ("Cast", CombatAnimSlot.CastSwing),
            ("Death", DeathRow),
        };

        private bool _grid;
        private int _gridRun;
        private int[] _shownRow = new int[0];   // a grid row's place on screen, -1 when the creature lacks it
        private GameObject _gridRoot;
        private readonly List<(GameObject Cell, int Row)> _cells = new();
        private readonly List<GameObject> _labels = new();
        private readonly List<(GameObject Cell, TextMeshProUGUI Tag)> _frameTags = new();

        private void ClearGrid() {
            _gridRun++;
            if (_gridRoot != null) {
                Object.Destroy(_gridRoot);
            }
            foreach (GameObject label in _labels) {
                Object.Destroy(label);
            }
            _cells.Clear();
            _labels.Clear();
            _frameTags.Clear();
        }

        private async UniTask ShowGridAsync() {
            int run = _gridRun;
            (int id, string name) = _creatures[_index];
            _gridRoot = new GameObject("CreatureViewerGrid");
            _gridRoot.transform.SetParent(_root.transform, false);
            var parents = new GameObject[GridRows.Length, Facings];
            float size = 0f, width = 0f;
            for (int r = 0; r < GridRows.Length; r++) {
                bool has = GridRows[r].Slot < 0 || _builder.AttackSetFor(id, GridRows[r].Slot) != null;
                for (int f = 0; f < Facings && has; f++) {
                    var parent = new GameObject($"{GridRows[r].Label} {f}");
                    parent.transform.SetParent(_gridRoot.transform, false);
                    GameObject actor = await BuildCellAsync(parent.transform, id, f, GridRows[r].Slot == DeathRow);
                    if (run != _gridRun) {
                        return;
                    }
                    if (actor == null) {
                        Object.Destroy(parent);
                        continue;
                    }
                    Bounds b = actor.GetComponent<Renderer>().bounds;
                    size = Mathf.Max(size, b.size.y);
                    width = Mathf.Max(width, b.size.x);
                    parents[r, f] = parent;
                    _cells.Add((parent, r));
                }
            }
            // Every cell is built at the origin, so each sees the camera from the same side; then laid out, the
            // creature's missing rows (no crossbow, no cast) closed up so the rest are drawn larger.
            // Rows as tall as the tallest picture; columns as wide as the widest, less a thrust's blade tip
            // reaching into the next cell, so a long weapon no longer shrinks every row.
            // Rows overlap a little: a picture's frame has empty space above the figure.
            float step = size * 0.82f, stepX = Mathf.Max(width * 0.85f, size * 0.6f);
            _shownRow = new int[GridRows.Length];
            int rows = 0;
            for (int r = 0; r < GridRows.Length; r++) {
                bool any = false;
                for (int f = 0; f < Facings; f++) {
                    any |= parents[r, f] != null;
                }
                _shownRow[r] = any ? rows++ : -1;
                for (int f = 0; f < Facings && any; f++) {
                    if (parents[r, f] != null) {
                        parents[r, f].transform.localPosition =
                            new Vector3((f - (Facings - 1) / 2f) * stepX, -_shownRow[r] * step, 0f);
                    }
                }
            }
            rows = Mathf.Max(rows, 1);
            // Right of the panel, beyond the near-sprite fade.
            _camera.rect = new Rect(0.26f, 0f, 0.74f, 1f);
            float d = Shader.GetGlobalFloat("_BakSpriteNearShow") + 5f + rows * step;
            Vector3 centre = new(0f, -(rows - 1) / 2f * step + size / 2f, 0f);
            float aspect = _camera.rect.width * Screen.width / Mathf.Max(1f, _camera.rect.height * Screen.height);
            float half = Mathf.Max(rows * step * 0.56f, (Facings + 1.2f) * stepX * 0.5f / aspect);   // + room for the row labels
            _camera.fieldOfView = 2f * Mathf.Atan(half / d) * Mathf.Rad2Deg;
            _camera.transform.position = centre + new Vector3(0f, 0f, -d);
            _camera.transform.LookAt(centre);
            _title.text = $"{id} {name}  ({_index + 1}/{_creatures.Count})  grid  Z{_zone:D2}";
            for (int r = 0; r < GridRows.Length; r++) {
                for (int f = 0; f < Facings; f++) {
                    if (parents[r, f] != null && GridRows[r].Slot is var slot && slot != IdleRow && slot != WalkRow) {
                        PingPongCell(parents[r, f].transform.GetChild(0).gameObject, id, slot);
                    }
                }
            }
            DropMirrors(parents);
            Labels(stepX, step, size);
            Pickers(parents, stepX, step, size);
        }

        /// <summary>Removes a cell that draws the same pictures as an earlier cell of its row, mirrored: the original has
        /// five sheets for eight facings, and which facings pair differs by animation (Gorath's idle pairs 1/3, his
        /// thrust 0/1), so the test is per row on what is drawn, not a fixed set of columns.</summary>
        private void DropMirrors(GameObject[,] parents) {
            for (int r = 0; r < GridRows.Length; r++) {
                var seen = new HashSet<string>();
                for (int f = 0; f < Facings; f++) {
                    if (parents[r, f] == null || parents[r, f].GetComponentInChildren<DirectionalSprite>() is not { } g) {
                        continue;
                    }
                    string key = g.GetComponent<PingPong>() is { Key: { } run } ? run
                        : g.Package != null ? $"p{g.PackageFrameShown}" : g.Column >= 0 ? $"c{g.Column}" : $"f{f}";
                    if (!seen.Add(key)) {
                        GameObject cell = parents[r, f];
                        _cells.RemoveAll(c => c.Cell == cell);
                        Object.Destroy(cell);
                        parents[r, f] = null;
                    }
                }
            }
        }

        /// <summary>Plays a cell's attack or death run forward and back, over and over, at its own frame times: every
        /// frame comes round again without waiting for the fight's turn rules (TASK-1212).</summary>
        private bool PingPongCell(GameObject actor, int id, int slot) {
            var sprite = actor.GetComponent<DirectionalSprite>();
            List<AttackSwing.Picture> pictures;
            bool? flip;
            if (slot == DeathRow) {
                var corpse = actor.GetComponent<ArenaCorpse>();
                if (sprite?.Package is { } package) {
                    CreatureAnimationResolver.PackageRun run =
                        CreatureAnimationResolver.RunFor(package, CreatureAnimationKind.Death, sprite.CurrentOctant);
                    (pictures, flip) = (AttackSwing.PackagePictures(sprite, run), run.Mirrored);
                } else if (corpse != null) {
                    (pictures, flip) = (DeathCollapse.OriginalPictures(_ctx, corpse.Face, corpse.SetName,
                        corpse.CollapseLastFrame, corpse.Extent, actor), null);
                } else {
                    return false;
                }
            } else {
                var marker = actor.GetComponent<ArenaCombatant>();
                if (sprite == null || marker == null) {
                    return false;
                }
                (List<AttackSwing.Picture> attack, bool mirrored) = AttackSwing.PicturesFor(actor, _ctx,
                    _builder.AttackMeshesFor(id), _builder.AttackSetFor(id, slot), sprite.CurrentOctant, marker.Extent, slot);
                (pictures, flip) = (attack, mirrored);
            }
            if (pictures.Count == 0) {
                return false;
            }
            actor.AddComponent<PingPong>().Run(pictures, flip, _ctx);
            return true;
        }

        /// <summary>Shows a run's pictures 0..n-1..0.. on its sprite, each for its own time (scaled time, so Pause
        /// freezes it), holding the first and last a little longer so each pass reads on its own; <see cref="Next"/>
        /// moves on one picture.</summary>
        private sealed class PingPong : MonoBehaviour {
            private const float TurnHoldSeconds = 0.4f;
            private List<AttackSwing.Picture> _pictures;
            private bool? _flip;
            private WorldEntityRenderContext _ctx;
            private int _index = -1, _step = 1;
            private float _left;
            private bool _building;

            /// <summary>The run's pictures by id: two cells with the same key draw the same run (one mirrored).</summary>
            public string Key { get; private set; }

            /// <summary>The picture on screen: a package's sheet frame, else the original's bitmap index; -1 before the first.</summary>
            public int CurrentId { get; private set; } = -1;

            public void Run(List<AttackSwing.Picture> pictures, bool? flip, WorldEntityRenderContext ctx) {
                (_pictures, _flip, _ctx) = (pictures, flip, ctx);
                Key = string.Join(",", pictures.Select(p => p.Id));
                Next();
            }

            /// <summary>The next picture, or with <paramref name="by"/> -1 the one before it (the way back, turns included).</summary>
            public void Next(int by = 1) {
                if (_building || _pictures == null) {
                    return;
                }
                _step *= by;
                if (_index >= 0 && (_index + _step < 0 || _index + _step >= _pictures.Count)) {
                    _step = _pictures.Count > 1 ? -_step : 0;
                }
                _index = Mathf.Max(0, _index + _step);
                _step *= by;
                ShowAsync(_pictures[_index]).Forget();
            }

            private void Update() {
                if (!_building && _pictures != null && (_left -= Time.deltaTime) <= 0f) {
                    Next();
                }
            }

            private async UniTaskVoid ShowAsync(AttackSwing.Picture picture) {
                _building = true;
                (Texture2D tex, Mesh mesh, Vector3 scale) = await picture.Build(0);
                if (this == null) {
                    return;
                }
                _building = false;
                _left = picture.Seconds(false)
                    + (_pictures.Count > 1 && (_index == 0 || _index == _pictures.Count - 1) ? TurnHoldSeconds : 0f);
                if (tex == null || mesh == null) {
                    return;
                }
                var filter = GetComponent<MeshFilter>();
                var shown = GetComponent<MeshRenderer>();
                filter.sharedMesh = mesh;
                shown.sharedMaterial = _ctx.GetSpriteMaterial(tex);
                shown.enabled = true;
                CurrentId = picture.Id;
                bool mirrored = _flip ?? transform.localScale.x < 0f;
                transform.localScale = new Vector3(mirrored ? -Mathf.Abs(scale.x) : Mathf.Abs(scale.x), scale.y, scale.z);
            }
        }

        private async UniTask<GameObject> BuildCellAsync(Transform parent, int id, int facing, bool downed) {
            var placed = new[] {
                new EncounterActorPlacement.Placed(0, id, 0, 0, unchecked((short)(facing * 0x2000)), roams: false, downed: downed),
            };
            return await _builder.BuildAsync(placed, parent, _ctx, _camera, _root, arena: true) == 0 || parent == null
                ? null : parent.GetChild(parent.childCount - 1).gameObject;
        }

        private void Labels(float stepX, float step, float size) {
            Transform canvas = _title.canvas.transform;
            for (int r = 0; r < GridRows.Length; r++) {
                if (_shownRow[r] < 0) {
                    continue;
                }
                Vector3 at = _camera.WorldToScreenPoint(new Vector3(-Facings / 2f * stepX, -_shownRow[r] * step + size / 2f, 0f));
                Label(canvas, GridRows[r].Label, at.x / Screen.width - 0.06f, at.y / Screen.height);
            }
            for (int f = 0; f < Facings; f++) {
                Vector3 at = _camera.WorldToScreenPoint(new Vector3((f - (Facings - 1) / 2f) * stepX, size * 1.05f, 0f));
                Label(canvas, $"facing {f}", at.x / Screen.width - 0.025f, at.y / Screen.height);
            }
        }

        /// <summary>An invisible button over every cell: a click opens that animation, in that facing, in the single view.</summary>
        private void Pickers(GameObject[,] parents, float stepX, float step, float size) {
            Transform canvas = _title.canvas.transform;
            for (int r = 0; r < GridRows.Length; r++) {
                for (int f = 0; f < Facings; f++) {
                    if (parents[r, f] == null) {
                        continue;
                    }
                    Vector3 centre = parents[r, f].transform.position + new Vector3(0f, step / 2f - size * 0.1f, 0f);   // tag under the feet
                    Vector3 lo = _camera.WorldToScreenPoint(centre - new Vector3(stepX, step, 0f) / 2f);
                    Vector3 hi = _camera.WorldToScreenPoint(centre + new Vector3(stepX, step, 0f) / 2f);
                    int row = r, facing = f;
                    Button(canvas, $"{GridRows[r].Label} {f}", lo.x / Screen.width, lo.y / Screen.height,
                        hi.x / Screen.width, hi.y / Screen.height, () => OpenCellAsync(row, facing).Forget());
                    GameObject picker = canvas.GetChild(canvas.childCount - 1).gameObject;
                    picker.GetComponent<Image>().color = Color.clear;
                    TextMeshProUGUI tag = picker.GetComponentInChildren<TextMeshProUGUI>();
                    tag.text = "";
                    tag.fontSize = 12;
                    tag.alignment = TextAlignmentOptions.Bottom;
                    tag.raycastTarget = false;
                    _frameTags.Add((parents[r, f], tag));
                    _labels.Add(picker);
                }
            }
        }

        private async UniTaskVoid OpenCellAsync(int row, int facing) {
            _grid = false;
            _facing = unchecked((short)(facing * 0x2000));
            int slot = GridRows[row].Slot;
            if (slot == IdleRow || slot == WalkRow) {
                Still(GridRows[row].Label);
            } else {
                PlayAsync(slot, GridRows[row].Label).Forget();
            }
            await UniTask.CompletedTask;
        }

        private void Label(Transform canvas, string text, float x, float y) {
            TextMeshProUGUI label = Text(canvas, text, 14, x, y - 0.015f, x + 0.06f, y + 0.015f);
            _labels.Add(label.gameObject);
        }

        // ---- effects ----------------------------------------------------------------------------------------------

        private void Hit(int rung) {
            Sprite?.SetTintRung(rung);
            foreach ((GameObject cell, int _) in _cells) {
                if (cell != null && cell.GetComponentInChildren<DirectionalSprite>() is { } g) {
                    g.SetTintRung(rung);
                }
            }
        }

        private void Spell(SpellVisual visual) {
            if (_actor != null) {
                _vfx.Enqueue(visual, _caster, _target);
            }
        }

        private LingeringSpellVfx _lingering;

        private void Linger(LingeringVisualKind kind) {
            if (_lingering != null) {
                Object.Destroy(_lingering);
            }
            if (_actor != null && kind != LingeringVisualKind.None) {
                _lingering = _vfx.Attach(_actor.transform, new LingeringVisual(kind, SpellVisuals.HaloSparkleColour));
            }
        }

        // ---- UI ---------------------------------------------------------------------------------------------------

        private void BuildUi() {
            var canvasGo = new GameObject("CreatureViewerUI");
            var canvas = canvasGo.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 1000;
            var scaler = canvasGo.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920, 1080);
            canvasGo.AddComponent<GraphicRaycaster>();
            BakAgain.UI.InputCore.InputCoreInstaller.EnsureUguiEventSystem(canvasGo.transform, "CreatureViewerEventSystem");
            Transform c = canvasGo.transform;
            Panel(c, 0f, 0f, 0.26f, 1f);
            _title = Text(c, "", 20, 0.01f, 0.93f, 0.25f, 0.99f);
            _readout = Text(c, "", 14, 0.01f, 0.80f, 0.25f, 0.92f);

            float y = 0.74f;
            Row(c, ref y, ("< Prev", () => { _index = (_index + _creatures.Count - 1) % _creatures.Count; Redraw(); }),
                ("Next >", () => { _index = (_index + 1) % _creatures.Count; Redraw(); }));
            Row(c, ref y, ("<< -10", () => { _index = (_index + _creatures.Count - 10 % _creatures.Count) % _creatures.Count; Redraw(); }),
                ("+10 >>", () => { _index = (_index + 10) % _creatures.Count; Redraw(); }));
            Row(c, ref y, ("Zone palette", () => NextZoneAsync().Forget()),
                ("Grid on/off", () => { _grid = !_grid; Still("Idle"); }));
            Row(c, ref y, ("Turn left", () => Turn(1)), ("Turn right", () => Turn(-1)));
            Row(c, ref y, ("Idle", () => Still("Idle")), ("Walk", () => Still("Walk")));
            Row(c, ref y, ("Swing", () => PlayAsync(CombatAnimSlot.Swing, "Swing").Forget()),
                ("Thrust", () => PlayAsync(CombatAnimSlot.Thrust, "Thrust").Forget()));
            Row(c, ref y, ("Crossbow", () => PlayAsync(CombatAnimSlot.Crossbow, "Crossbow").Forget()),
                ("Windup", () => PlayAsync(CombatAnimSlot.Windup, "Windup").Forget()));
            Row(c, ref y, ("Cast", () => PlayAsync(CombatAnimSlot.CastSwing, "Cast").Forget()), ("Death", () => PlayAsync(DeathRow, "Death").Forget()));
            Row(c, ref y, ("Play/Pause", Pause), ("< Step", () => Step(-1)), ("Step >", () => Step(1)));
            Row(c, ref y, ("Classic/Enhanced", () => { GameOptions.Enhanced = !GameOptions.Enhanced; Redraw(); }),
                ("Reset", () => { Time.timeScale = 1f; _paused = false; Linger(LingeringVisualKind.None); Still("Idle"); }));
            y -= 0.01f;
            Row(c, ref y, ("Hit 1", () => Hit(1)), ("Hit 2", () => Hit(2)), ("Hit 3", () => Hit(3)), ("Hit 4", () => Hit(4)));
            Row(c, ref y, ("Hit off", () => Hit(0)), ("Flash", () => SpellVfx.SetWorldFlash(Color.white, 0.6f)),
                ("Flash off", () => SpellVfx.SetWorldFlash(Color.clear, 0f)));
            Row(c, ref y, ("Sparks", () => Spell(new SpellVisual(SpellVisualKind.SparkBurst, Spread: 8, Tint: 1))),
                ("Pal flash", () => Spell(new SpellVisual(SpellVisualKind.PaletteFlash, Colour: 0xd0))),
                ("Storm", () => Spell(new SpellVisual(SpellVisualKind.StormFlash, Colour: SpellVisuals.StormFlashColour))));
            Row(c, ref y, ("Knockback", () => Spell(new SpellVisual(SpellVisualKind.KnockbackSweep, Spread: 3))),
                ("Vortex", () => Spell(new SpellVisual(SpellVisualKind.FluxVortex))),
                ("Blast", () => Spell(new SpellVisual(SpellVisualKind.ParticleBlast, Colour: SpellVisuals.FirestormColour))));
            Row(c, ref y, ("Whirlwind", () => Spell(new SpellVisual(SpellVisualKind.Whirlwind))),
                ("Hop burst", () => Spell(new SpellVisual(SpellVisualKind.HopBurst))),
                ("Rebound", () => Spell(new SpellVisual(SpellVisualKind.Rebound))));
            Row(c, ref y, ("Bolts", () => Linger(LingeringVisualKind.Lightning)), ("Wire box", () => Linger(LingeringVisualKind.WireBox)),
                ("Sparkle", () => Linger(LingeringVisualKind.Sparkle)), ("Halo", () => Linger(LingeringVisualKind.Halo)));
            Row(c, ref y, ("Linger off", () => Linger(LingeringVisualKind.None)));
        }

        private const float RowHeight = 0.045f;

        private static void Row(Transform parent, ref float top, params (string Label, UnityEngine.Events.UnityAction OnClick)[] buttons) {
            float width = 0.24f / buttons.Length;
            for (int i = 0; i < buttons.Length; i++) {
                float x = 0.01f + i * width;
                Button(parent, buttons[i].Label, x, top - RowHeight + 0.005f, x + width - 0.004f, top, buttons[i].OnClick);
            }
            top -= RowHeight;
        }

        private static void Panel(Transform parent, float x0, float y0, float x1, float y1) {
            var go = new GameObject("Panel", typeof(Image));
            go.transform.SetParent(parent, false);
            go.GetComponent<Image>().color = new Color(0f, 0f, 0f, 0.8f);
            Place(go, x0, y0, x1, y1);
        }

        private static TextMeshProUGUI Text(Transform parent, string text, int size, float x0, float y0, float x1, float y1) {
            var go = new GameObject("Text");
            go.transform.SetParent(parent, false);
            var tmp = go.AddComponent<TextMeshProUGUI>();
            tmp.text = text;
            tmp.fontSize = size;
            tmp.color = Color.white;
            tmp.alignment = TextAlignmentOptions.TopLeft;
            Place(go, x0, y0, x1, y1);
            return tmp;
        }

        private static void Button(Transform parent, string label, float x0, float y0, float x1, float y1,
            UnityEngine.Events.UnityAction onClick) {
            var go = new GameObject(label + "Button", typeof(Image), typeof(Button));
            go.transform.SetParent(parent, false);
            go.GetComponent<Image>().color = new Color(0.22f, 0.22f, 0.28f, 0.95f);
            go.GetComponent<Button>().onClick.AddListener(onClick);
            Place(go, x0, y0, x1, y1);
            TextMeshProUGUI text = Text(go.transform, label, 13, 0f, 0f, 1f, 1f);
            text.alignment = TextAlignmentOptions.Center;
        }

        private static void Place(GameObject go, float x0, float y0, float x1, float y1) {
            var rect = go.GetComponent<RectTransform>() ?? go.AddComponent<RectTransform>();
            rect.anchorMin = new Vector2(x0, y0);
            rect.anchorMax = new Vector2(x1, y1);
            rect.offsetMin = Vector2.zero;
            rect.offsetMax = Vector2.zero;
        }

        /// <summary>Calls back every frame, for the gait clock.</summary>
        private sealed class Ticker : MonoBehaviour {
            public System.Action Tick;

            private void Update() => Tick?.Invoke();
        }
    }
}
