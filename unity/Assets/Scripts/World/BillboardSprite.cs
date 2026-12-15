namespace BakAgain.World {
    using UnityEngine;

    /// <summary>
    /// Turns a sprite's transform the way the sprite shader turns its picture, so what reads the
    /// transform — the pick collider, a damage float's origin — agrees with what is drawn.
    /// </summary>
    /// <remarks>
    /// <b>The picture is turned in the shader, not by this.</b> SpritePass.hlsl lays the quad's x
    /// along the rendering camera's flattened right vector and its y up, every frame, whatever the
    /// transform says. This keeps the transform on that same plane: local x = the camera's flat
    /// right, local z = its flat forward.
    ///
    /// <para><b>It faces the WORLD camera, <see cref="Viewer"/>, not <c>Camera.main</c>.</b> The
    /// world camera is untagged; <c>Camera.main</c> is the idle UI camera at (0,1,-10). Facing that,
    /// every pick collider stood edge-on to the party from some headings — a quarter of a sign
    /// or a body could be clicked from the south-east — and, as a look-at that made local x the
    /// camera's LEFT, an off-centre anchor put the collider on the wrong side of its pivot
    /// (TASK-945).</para>
    /// </remarks>
    public class BillboardSprite : MonoBehaviour {
        /// <summary>The camera billboards face: the world camera, set by
        /// <see cref="WorldRuntime"/> when it makes one. <c>Camera.main</c> while there is none
        /// (the debug viewers own a tagged camera of their own).</summary>
        public static Camera Viewer { get; set; }

        // Every billboard takes the same rotation (it depends on the camera alone), so one pass a frame
        // turns them all, and only when the camera has turned: 874 LateUpdates cost ~3.4 ms a frame in
        // a town, most of it the per-component call itself (TASK-1033 follow-up).
        private static readonly System.Collections.Generic.HashSet<Transform> Live = new();
        // Enabled since the last pass: turned there even when the camera has not moved, because a
        // builder may set its rotation after it is enabled (WorldRuntime's arena props).
        private static readonly System.Collections.Generic.List<Transform> Fresh = new();
        private static Quaternion _applied;
        private static bool _hooked;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics() {
            Live.Clear();
            Fresh.Clear();
            _hooked = false;
        }

        // Turned on enable as well as every frame, so a sprite built and read in the same frame (a
        // fight's redraw, then its damage float) is already facing the right way.
        private void OnEnable() {
            Live.Add(transform);
            Fresh.Add(transform);
            Face(transform);
            if (!_hooked && Application.isPlaying) {
                _hooked = true;
                // After every LateUpdate, before rendering: where the old per-sprite LateUpdate ran.
                Cysharp.Threading.Tasks.PlayerLoopHelper.AddAction(
                    Cysharp.Threading.Tasks.PlayerLoopTiming.LastPreLateUpdate, new FaceAllPass());
            }
        }

        private void OnDisable() => Live.Remove(transform);

        private sealed class FaceAllPass : Cysharp.Threading.Tasks.IPlayerLoopItem {
            public bool MoveNext() {
                if (Facing() is not Quaternion q) {
                    return true;
                }
                if (q != _applied) {
                    _applied = q;
                    foreach (Transform sprite in Live) {
                        sprite.rotation = q;
                    }
                } else {
                    foreach (Transform sprite in Fresh) {
                        if (sprite != null) {
                            sprite.rotation = q;
                        }
                    }
                }
                Fresh.Clear();
                return true;
            }
        }

        private static Quaternion? Facing() {
            Camera cam = Viewer != null ? Viewer : Camera.main;
            if (cam == null) {
                return null;
            }
            // SpritePass.hlsl CameraRightFlat, including its fallback for a camera rolled on its side.
            Vector3 right = cam.transform.right;
            right.y = 0f;
            right = right.sqrMagnitude > 1e-8f ? right.normalized : Vector3.right;
            return Quaternion.LookRotation(Vector3.Cross(right, Vector3.up));
        }

        private static void Face(Transform sprite) {
            if (Facing() is Quaternion q) {
                sprite.rotation = q;
            }
        }

        /// <summary>The top centre of the drawn picture, in world space — where the original floats a
        /// damage number from (the original game drawFloatingCombatNumber: x = the billboard's left +
        /// width / 2, y = its top - 5).</summary>
        /// <remarks>Not the renderer's bounds: those are a column round the pivot that covers every
        /// turn (TblSpriteConverter.CoverTurns), so their centre is the anchor, not the picture.</remarks>
        /// <summary>
        /// <see cref="DrawnTopCentre"/>, read again at every call: a damage number follows the body it
        /// floats over, as the original re-reads the sprite's top every frame (drawFloatingCombatNumber @0x5d6dd;
        /// TASK-1100). Once the sprite is gone it answers its last place.
        /// </summary>
        public static System.Func<Vector3> LiveTopCentre(Transform sprite) {
            Vector3 last = DrawnTopCentre(sprite);
            return () => sprite != null ? last = DrawnTopCentre(sprite) : last;
        }

        public static Vector3 DrawnTopCentre(Transform sprite) {
            Mesh mesh = sprite.GetComponent<MeshFilter>()?.sharedMesh;
            if (mesh == null) {
                return sprite.position;
            }
            if (sprite.GetComponent<BillboardSprite>() != null) {
                Face(sprite);
            }
            Bounds quad = GeometryUtility.CalculateBounds(mesh.vertices, Matrix4x4.identity);
            return sprite.TransformPoint(new Vector3(quad.center.x, quad.max.y, quad.center.z));
        }
    }
}
