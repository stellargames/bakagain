namespace BakAgain.World.Converters {
    using BakAgain.Graphics;
    using GameData.Resources.World;
    using UnityEngine;

    /// <summary>
    /// Creates billboard quad meshes for TBL sprite entities.
    /// Sprite textures come from the concatenated SLOT BMX array.
    /// </summary>
    public static class TblSpriteConverter {

        /// <summary>
        /// Create a unit billboard quad mesh (1×1, bottom-center pivot at origin).
        /// Legacy fallback for sprites with no decoded anchor metadata.
        /// </summary>
        public static Mesh CreateBillboardQuad() {
            return CreateAnchoredQuad(0.5f, 1f);
        }

        /// <summary>
        /// Build a billboard for a decoded <see cref="SpriteBMeshFace"/>, sized to match the
        /// original engine exactly (renderSprite2 0x23031 + RenderWorldItem 0x2a95a).
        ///
        /// <para>The sprite's larger side IN THE ORIGINAL'S PIXELS is <c>SizeScale / 128</c> of the entity's own
        /// world extent (the texture's pixel dimensions only set the aspect ratio); the quad is
        /// pivoted at the decoded anchor hotspot (<see cref="SpriteBMeshFace.AnchorX"/>,
        /// <see cref="SpriteBMeshFace.AnchorY"/>) so the projected anchor sits at the placement
        /// position.</para>
        /// </summary>
        /// <param name="face">Decoded sprite-B face.</param>
        /// <param name="entityExtentBak">The entity's world extent in BaK units —
        /// <c>TableDatInfo.Extent</c>, which ships pre-shifted by VertexScale (== the engine's
        /// <c>dword_seg024_3803</c>). Converted to Unity units here via the shared world scale.</param>
        /// <param name="texW">Sprite texture width in pixels.</param>
        /// <param name="texH">Sprite texture height in pixels.</param>
        /// <param name="anchorRiseBak">How far above the object's origin the anchor VERTEX sits, in BaK
        /// z units (<see cref="TableDatInfo.SpriteAnchorRise"/>): renderSprite2 hangs the bitmap from a
        /// projected vertex, so a raised one lifts the whole quad. Baked into the mesh rather than the
        /// transform, because a flight sets the transform's position every frame.</param>
        /// <returns>Mesh (anchored unit quad) and the localScale to apply to the GameObject. Its z equals
        /// its x so the turn-covering bounds (<see cref="CoverTurns"/>) are round in the world.</returns>
        public static (Mesh mesh, Vector3 localScale) BuildBillboard(
            SpriteBMeshFace face, int entityExtentBak, int texW, int texH, int anchorRiseBak = 0) {
            // Anchor and size are RE knowledge (the anchor is in the source bitmap's pixels, and the
            // extent fits the larger ORIGINAL-pixel side); the model answers both for the canonical
            // texture, already in the square world (TASK-764). Converting to Unity units is ours.
            (double pivotU, double pivotV) = face.AnchorFraction(texW, texH);
            (double width, double height) = SpriteBMeshFace.BillboardWorldSize(
                SpriteBMeshFace.WorldExtentFor(face.SizeScale, entityExtentBak), texW, texH);

            var mesh = CreateAnchoredQuad((float)pivotU, (float)pivotV,
                height > 0 ? (float)(anchorRiseBak / height) : 0f);
            float worldWidth = (float)(width / BakCoordinateConverter.WorldScale);
            var localScale = new Vector3(worldWidth, (float)(height / BakCoordinateConverter.WorldScale), worldWidth);
            return (mesh, localScale);
        }

        /// <summary>
        /// A billboard for one frame of a creature package's sheet (TASK-1166): a quad whose UVs are
        /// <paramref name="sheetRect"/> (pixels from the sheet's top-left) of a
        /// <paramref name="sheetW"/> x <paramref name="sheetH"/> sheet, pivoted at <paramref name="anchor"/> (pixels
        /// from the rect's top-left).
        /// </summary>
        /// <remarks>
        /// <b>A sheet pixel is an original pixel over the package's scale, in both axes</b>, so it keeps the originals'
        /// non-square 5:6 shape: <see cref="BuildBillboard(SpriteBMeshFace,int,int,int,int)"/> draws an original pixel
        /// <c>perPixel</c> wide and <c>perPixel x WorldUp.Aspect</c> tall, and a sheet pixel is drawn the same with
        /// <paramref name="worldPerSheetPixel"/>.
        /// </remarks>
        public static (Mesh mesh, Vector3 localScale) BuildBillboard(
            RectInt sheetRect, (int X, int Y) anchor, double worldPerSheetPixel, int sheetW, int sheetH) {
            float w = Mathf.Max(1, sheetRect.width), h = Mathf.Max(1, sheetRect.height);
            Mesh mesh = CreateAnchoredQuad(anchor.X / w, anchor.Y / h);
            float u0 = sheetRect.x / (float)sheetW, u1 = (sheetRect.x + sheetRect.width) / (float)sheetW;
            // Unity's v runs up from the bottom; the sheet's y runs down from the top.
            float vTop = 1f - sheetRect.y / (float)sheetH, vBottom = 1f - (sheetRect.y + sheetRect.height) / (float)sheetH;
            mesh.uv = new[] {
                new Vector2(u0, vBottom), new Vector2(u1, vBottom), new Vector2(u1, vTop), new Vector2(u0, vTop),
            };
            float width = (float)(sheetRect.width * worldPerSheetPixel / BakCoordinateConverter.WorldScale);
            float height = (float)(sheetRect.height * worldPerSheetPixel * GameData.Resources.World.WorldUp.Aspect
                / BakCoordinateConverter.WorldScale);
            return (mesh, new Vector3(width, height, width));
        }

        /// <summary>
        /// The billboard of a package frame, its trimmed picture pivoted at the feet: the anchor is in the untrimmed
        /// canvas, so in the trimmed rect it is <c>AnchorInFrame - SpriteSourceSize.XY</c>.
        /// </summary>
        /// <remarks>
        /// <b>Built unmirrored; a mirrored run flips it with a negative x scale, as the originals are.</b> The flip is
        /// about the pivot, so the feet stay put and the picture's feet end up <c>SourceSize.W - AnchorInFrame.X</c>
        /// from its new left edge: the mirrored-anchor rule, applied once. Building the mesh with that anchor as well
        /// would mirror the anchor twice.
        /// </remarks>
        public static (Mesh mesh, Vector3 localScale) BuildBillboard(
            GameData.Resources.Animation.PackageFrame frame, double worldPerSheetPixel, int sheetW, int sheetH) =>
            BuildBillboard(new RectInt(frame.SheetRect.X, frame.SheetRect.Y, frame.SheetRect.W, frame.SheetRect.H),
                (frame.AnchorInFrame.X - frame.SpriteSourceSize.X, frame.AnchorInFrame.Y - frame.SpriteSourceSize.Y),
                worldPerSheetPixel, sheetW, sheetH);

        /// <summary>
        /// Unit (1×1) billboard quad whose pivot is at the origin. <paramref name="pivotU"/> is the
        /// horizontal pivot as a fraction from the left edge; <paramref name="pivotV"/> is the
        /// vertical pivot as a fraction from the <b>top</b> edge. (0.5, 1) reproduces the old
        /// bottom-center quad.
        /// </summary>
        private static Mesh CreateAnchoredQuad(float pivotU, float pivotV, float rise = 0f) {
            float left = -pivotU;
            float right = 1f - pivotU;
            float top = pivotV + rise;   // world-up extent above the pivot
            float bottom = -(1f - pivotV) + rise;

            var mesh = new Mesh { name = "BillboardQuad" };
            mesh.vertices = new[] {
                new Vector3(left, bottom, 0f),
                new Vector3(right, bottom, 0f),
                new Vector3(right, top, 0f),
                new Vector3(left, top, 0f)
            };
            mesh.uv = new[] {
                new Vector2(0, 0), new Vector2(1, 0),
                new Vector2(1, 1), new Vector2(0, 1)
            };
            mesh.triangles = new[] { 0, 2, 1, 0, 3, 2 };
            mesh.RecalculateNormals();
            CoverTurns(mesh);
            return mesh;
        }

        /// <summary>
        /// Gives a billboard the bounds of every way the sprite shader can turn it. SpritePass.hlsl
        /// (BillboardWorldPos) swings the quad about its pivot to face the camera, and to the sun in the
        /// Enhanced shadow pass, so Unity must cull by a column as wide as the quad's longer arm, not by
        /// the quad as built: side-on, that is a sliver round the pivot, and a tree whose pivot had just
        /// left the screen vanished while part of it was still drawn (TASK-943). The column is in mesh
        /// space, so it is round in the world only while the transform's z scale equals its x scale.
        /// The mesh's bounds are therefore NOT the drawn quad: read the vertices for that.
        /// </summary>
        /// <param name="vary">The material's <c>_VarySize</c>: the shader scales the quad about its pivot
        /// by up to 1 +- this.</param>
        public static void CoverTurns(Mesh quad, float vary = 0f) {
            float arm = 0f, bottom = float.MaxValue, top = float.MinValue;
            foreach (Vector3 v in quad.vertices) {
                arm = Mathf.Max(arm, Mathf.Abs(v.x));
                bottom = Mathf.Min(bottom, v.y);
                top = Mathf.Max(top, v.y);
            }
            float lo = 1f - vary, hi = 1f + vary;
            arm *= hi;
            float min = Mathf.Min(bottom * lo, bottom * hi), max = Mathf.Max(top * lo, top * hi);
            quad.bounds = new Bounds(new Vector3(0f, (min + max) / 2f, 0f), new Vector3(2f * arm, max - min, 2f * arm));
        }
    }
}
