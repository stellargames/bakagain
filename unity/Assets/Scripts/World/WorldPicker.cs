using UnityEngine;
using System.Collections.Generic;

namespace BakAgain.World {
    /// <summary>
    /// Faithful analogue of the DOS pDetectedItems hit-test (renderAndDetectVisibleItems /
    /// HandleEnvironmentInteraction_impl @0x76573): turns a pointer position into a camera ray
    /// through the world viewport and returns the interactive WorldEntity under it, or null.
    /// </summary>
    public static class WorldPicker {
        public static WorldEntity Pick(Camera camera, IWorldViewport viewport, Vector2 pointerPx, Rect stageScreenRect) {
            if (camera == null || viewport == null) {
                return null;
            }
            Rect r = viewport.ToScreenRect(stageScreenRect);
            if (!r.Contains(pointerPx)) {
                return null; // clicked outside the 3D view (chrome / other REQ area)
            }
            Vector2 vp = (pointerPx - r.min) / r.size; // 0..1 within the viewport
            Ray ray = ViewportRay(camera, vp);
            Collider hit = FirstInteractable(ray, camera);
            return hit != null ? hit.GetComponentInParent<WorldEntity>() : null;
        }

        /// <summary>
        /// The nearest interaction-layer collider along the pointer ray, counting one the ray starts in.
        /// </summary>
        /// <remarks>
        /// <b>A ray never hits the collider it starts inside.</b> A shut door stops the party on the
        /// face of its own pick box (m_door is a whole corridor segment, the panel in its middle), so
        /// the camera stands in it and the click on the door went nowhere (TASK-1134); the original,
        /// which picks by the drawn rect, opens it from there. Distance 0 is the nearest there is.
        ///
        /// <para><b>A billboard's box is passed through where its picture is transparent</b>
        /// (<see cref="HitsDrawnPixel"/>), so a body lying beside another, or in front of an inn, answers only
        /// where it is drawn (forum p158), and so does a grave, a dirt mound or a way marker. The original picks by the bitmap's rect (renderAndDetectVisibleItems @0x21a9d);
        /// the port is finer here on purpose.</para>
        /// </remarks>
        private static Collider FirstInteractable(Ray ray, Camera camera) {
            int mask = 1 << LayerMask.NameToLayer(WorldInteractionLayers.WorldInteractableLayerName);
            Collider[] around = Physics.OverlapSphere(ray.origin, InsideTolerance, mask);
            if (around.Length > 0) {
                return around[0];
            }
            RaycastHit[] hits = Physics.RaycastAll(ray, camera.farClipPlane, mask);
            System.Array.Sort(hits, (a, b) => a.distance.CompareTo(b.distance));
            foreach (RaycastHit hit in hits) {
                if (HitsDrawnPixel(hit.collider, ray, camera)) {
                    return hit.collider;
                }
            }
            return null;
        }

        // Reused by HitsDrawnPixel, which runs per hit on every pointer query (main thread only).
        private static readonly List<Vector3> Corners = new(4);
        private static readonly List<Vector2> CornerUvs = new(4);

        /// <summary>
        /// Whether <paramref name="ray"/> meets a drawn pixel of the billboard sprite <paramref name="collider"/> picks
        /// for; true for anything else (a 3D model), or when the picture cannot be read (an HD frame).
        /// </summary>
        /// <remarks>
        /// The quad is where SpritePass.hlsl (BillboardWorldPos) draws it: about the pivot, along the camera's
        /// flattened right and world up, scaled by the transform (a negative x mirrors), not where the pick box
        /// stands, so the ray is met with that plane and the point read back as a texel through the mesh's UVs.
        /// </remarks>
        internal static bool HitsDrawnPixel(Collider collider, Ray ray, Camera camera) {
            BillboardSprite billboard = collider.GetComponentInParent<BillboardSprite>();
            MeshRenderer shown = billboard != null ? billboard.GetComponent<MeshRenderer>() : null;
            Mesh mesh = shown != null && shown.TryGetComponent(out MeshFilter filter) ? filter.sharedMesh : null;
            if (mesh == null || !mesh.isReadable || mesh.vertexCount != 4
                || shown.sharedMaterial == null || shown.sharedMaterial.mainTexture is not Texture2D tex || !tex.isReadable) {
                return true;
            }
            Transform t = shown.transform;
            Vector3 right = camera.transform.right;
            right.y = 0f;
            right = right.sqrMagnitude > 1e-8f ? right.normalized : Vector3.right;
            Vector3 normal = Vector3.Cross(right, Vector3.up);
            float facing = Vector3.Dot(ray.direction, normal);
            if (Mathf.Abs(facing) < 1e-6f) {
                return true;
            }
            Vector3 at = ray.GetPoint(Vector3.Dot(t.position - ray.origin, normal) / facing) - t.position;
            Vector3 scale = t.lossyScale;
            if (Mathf.Abs(scale.x) < 1e-6f || Mathf.Abs(scale.y) < 1e-6f) {
                return false;   // shrunk to nothing: nothing is drawn to hit
            }
            float x = Vector3.Dot(at, right) / scale.x, y = at.y / scale.y;
            // CreateAnchoredQuad: vertex 0 is the bottom-left corner, vertex 2 the top-right.
            mesh.GetVertices(Corners);
            mesh.GetUVs(0, CornerUvs);
            List<Vector3> v = Corners;
            List<Vector2> uv = CornerUvs;
            if (x < Mathf.Min(v[0].x, v[2].x) || x > Mathf.Max(v[0].x, v[2].x) || y < v[0].y || y > v[2].y) {
                return false;
            }
            float u = Mathf.Lerp(uv[0].x, uv[2].x, Mathf.InverseLerp(v[0].x, v[2].x, x));
            float w = Mathf.Lerp(uv[0].y, uv[2].y, Mathf.InverseLerp(v[0].y, v[2].y, y));
            int px = Mathf.Clamp((int)(u * tex.width), 0, tex.width - 1), py = Mathf.Clamp((int)(w * tex.height), 0, tex.height - 1);
            return tex.GetPixel(px, py).a > 0.5f;
        }

        // One BaK unit: the camera stands exactly on the box face, where an exact test can go either way.
        private const float InsideTolerance = 0.01f;

        /// <summary>
        /// The pointer ray, built in camera space and turned into the world by the camera's own
        /// transform.
        /// </summary>
        /// <remarks>
        /// <b>Not <c>Camera.ViewportPointToRay</c>.</b> That unprojects through the inverse view-
        /// projection in single precision, and at the world's coordinates (thousands of units from
        /// the origin) the ray it returns misses its own point by about 0.7 units at 100 units —
        /// wider than a distant creature, so a click on one went through it (TASK-795).
        /// </remarks>
        internal static Ray ViewportRay(Camera camera, Vector2 vp) {
            if (camera.orthographic) {
                return camera.ViewportPointToRay(new Vector3(vp.x, vp.y, 0f));
            }
            float tanY = Mathf.Tan(camera.fieldOfView * 0.5f * Mathf.Deg2Rad);
            var local = new Vector3((vp.x * 2f - 1f) * tanY * camera.aspect, (vp.y * 2f - 1f) * tanY, 1f);
            return new Ray(camera.transform.position, camera.transform.TransformDirection(local).normalized);
        }

        /// <summary>
        /// The arena body under the pointer, or null.
        /// </summary>
        /// <remarks>
        /// <b>A body is deliberately not a <see cref="WorldEntity"/>.</b> That type is placed
        /// scenery addressed by world position; a corpse left by an encounter is addressed through
        /// the encounter's roster and exists only while the fight does —
        /// <c>EncounterCorpseLoot</c>'s summary draws the same line. They share the picking layer
        /// and nothing else, so this asks the same ray a second question rather than widening what
        /// <see cref="Pick"/> may return.
        /// </remarks>
        public static Encounters.ArenaCorpse PickCorpse(Camera camera, IWorldViewport viewport,
            Vector2 pointerPx, Rect stageScreenRect) =>
            PickOnInteractionLayer<Encounters.ArenaCorpse>(camera, viewport, pointerPx, stageScreenRect);

        /// <summary>The live encounter actor under the pointer in the world, or null (TASK-795).</summary>
        public static Encounters.EncounterGroupMember PickEncounterGroupMember(Camera camera,
            IWorldViewport viewport, Vector2 pointerPx, Rect stageScreenRect) =>
            PickOnInteractionLayer<Encounters.EncounterGroupMember>(camera, viewport, pointerPx, stageScreenRect);

        // *** THERE IS NO COMBATANT PICK HERE, AND THAT IS DELIBERATE. *** Target selection does
        // NOT hit-test a figure: combat_actor_terr_under_cur (@0x5d155) reads the grid's
        // occupant at the cursor's CELL, so the arena picks with PickGroundPoint plus
        // HotspotService.CombatantAtPoint. A ray against the billboard answered a different
        // question and got a different answer -- a tall creature could be grabbed from cells in
        // front of it (TASK-589). Do not reintroduce one.

        /// <summary>
        /// Where the pointer ray meets the arena floor, or null.
        /// </summary>
        /// <remarks>
        /// <b>The floor is a PLANE, not a collider.</b> Every other pick here asks the physics
        /// scene what the ray hit; the arena ground has no geometry of its own, so this intersects
        /// the ray with <c>y = 0</c> analytically. That is where the floor is:
        /// <c>EncounterActorSpriteBuilder</c> places every combatant at
        /// <c>BakCoordinateConverter.ConvertPosition(worldX, worldY, 0)</c>, and that converter maps
        /// BaK <c>(x, y, z)</c> to Unity <c>(x, z, y)</c> — so BaK z is Unity UP and the arena is
        /// flat at zero.
        ///
        /// <para>A ray parallel to the floor, or pointing away from it, returns null rather than a
        /// point behind the camera — which is what <c>Plane.Raycast</c>'s false already means.</para>
        /// </remarks>
        public static Vector3? PickGroundPoint(Camera camera, IWorldViewport viewport,
            Vector2 pointerPx, Rect stageScreenRect) {
            if (camera == null || viewport == null) {
                return null;
            }
            Rect r = viewport.ToScreenRect(stageScreenRect);
            if (!r.Contains(pointerPx)) {
                return null;
            }
            Vector2 vp = (pointerPx - r.min) / r.size;
            Ray ray = ViewportRay(camera, vp);
            var floor = new Plane(Vector3.up, Vector3.zero);
            return floor.Raycast(ray, out float distance) ? ray.GetPoint(distance) : (Vector3?)null;
        }

        /// <summary>
        /// Where a floor point appears on SCREEN: the exact inverse of <see cref="PickGroundPoint"/>.
        /// </summary>
        /// <remarks>
        /// The arena camera renders into a texture shown in the viewport, so
        /// <c>Camera.WorldToScreenPoint</c> answers in the texture's space, not the screen's — found
        /// live when the touch aids' combat cursor landed off the battlefield (2026-10-01).
        /// </remarks>
        public static Vector2? ScreenPointOfGround(Camera camera, IWorldViewport viewport,
            Vector3 floorPoint, Rect stageScreenRect) {
            if (camera == null || viewport == null) {
                return null;
            }
            Vector3 vp = camera.WorldToViewportPoint(floorPoint);
            if (vp.z <= 0f) {
                return null;
            }
            Rect r = viewport.ToScreenRect(stageScreenRect);
            return r.min + (new Vector2(vp.x, vp.y) * r.size);
        }

        /// <summary>
        /// The nearest thing of type <typeparamref name="T"/> the pointer ray hits on the
        /// interaction layer.
        /// </summary>
        /// <remarks>
        /// <b>Nearest wins, and a miss is a miss.</b> The ray reports only its first hit, so a
        /// corpse standing behind a live combatant is not reachable while that combatant is in the
        /// way — which is what a player would expect from clicking, and matches how the single-hit
        /// pick behaved before there was more than one kind of arena marker.
        /// </remarks>
        private static T PickOnInteractionLayer<T>(Camera camera, IWorldViewport viewport,
            Vector2 pointerPx, Rect stageScreenRect) where T : Component {
            if (camera == null || viewport == null) {
                return null;
            }
            Rect r = viewport.ToScreenRect(stageScreenRect);
            if (!r.Contains(pointerPx)) {
                return null;
            }
            Vector2 vp = (pointerPx - r.min) / r.size;
            Ray ray = ViewportRay(camera, vp);
            Collider hit = FirstInteractable(ray, camera);
            return hit != null ? hit.GetComponentInParent<T>() : null;
        }
    }
}
