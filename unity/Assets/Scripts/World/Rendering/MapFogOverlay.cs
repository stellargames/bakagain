namespace BakAgain.World.Rendering {
    using BakAgain.World.Converters;
    using GameData.Resources.GameState;
    using UnityEngine;

    /// <summary>
    /// The above-ground fog of war on the overhead map (TASK-873): a ground-level quad centred on the party's
    /// cell whose texture holds one texel per movement cell, opaque where the party has not been near.
    /// Owned by the map screen while it is up; nothing exists outside it.
    /// </summary>
    public sealed class MapFogOverlay {
        // Cells across the window: wider than the map's view at its highest zoom (203,000 units up) and any pan.
        private const int Size = 384;

        private readonly GameObject _quad;
        private readonly Material _material;
        private readonly Texture2D _mask;
        private (int Zone, int X, int Y) _drawnCell = (-1, -1, -1);

        public MapFogOverlay(Color fill) {
            _mask = new Texture2D(Size, Size, TextureFormat.Alpha8, mipChain: false) {
                name = "MapFogMask", filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp,
            };
            _material = new Material(Shader.Find("BakAgain/MapFog")) { name = "MapFog", mainTexture = _mask, color = fill };
            _quad = new GameObject("MapFog");
            Mesh mesh = new() { name = "MapFogQuad" };
            // Unit quad in X/Z; scaled to the window. UV (0,0) is the window's low-X, low-Y cell.
            mesh.vertices = new[] { new Vector3(0, 0, 0), new Vector3(1, 0, 0), new Vector3(0, 0, 1), new Vector3(1, 0, 1) };
            mesh.uv = new[] { new Vector2(0, 0), new Vector2(1, 0), new Vector2(0, 1), new Vector2(1, 1) };
            mesh.triangles = new[] { 0, 2, 1, 1, 2, 3 };
            mesh.bounds = new Bounds(new Vector3(0.5f, 0, 0.5f), new Vector3(1, 1000, 1));
            _quad.AddComponent<MeshFilter>().sharedMesh = mesh;
            _quad.AddComponent<MeshRenderer>().sharedMaterial = _material;
        }

        /// <summary>Re-centres on the party's cell and redraws the mask when the party has moved to another cell.</summary>
        public void Refresh(FogOfWar fog, int zone, int worldX, int worldY) {
            var cell = (zone, worldX / FogOfWar.CellSize, worldY / FogOfWar.CellSize);
            if (cell == _drawnCell) {
                return;
            }
            _drawnCell = cell;
            int x0 = cell.Item2 - Size / 2, y0 = cell.Item3 - Size / 2;
            _mask.SetPixelData(fog.FogMask(zone, x0, y0, Size), 0);
            _mask.Apply(updateMipmaps: false);
            // Texel centres sit on cell centres, so the soft edge straddles the cell boundary.
            Vector3 low = BakCoordinateConverter.ConvertPosition(x0 * FogOfWar.CellSize, y0 * FogOfWar.CellSize, 0);
            Vector3 high = BakCoordinateConverter.ConvertPosition((x0 + Size) * FogOfWar.CellSize, (y0 + Size) * FogOfWar.CellSize, 0);
            _quad.transform.position = low;
            _quad.transform.localScale = new Vector3(high.x - low.x, 1, high.z - low.z);
        }

        public void Dispose() {
            Object.Destroy(_quad.GetComponent<MeshFilter>().sharedMesh);
            Object.Destroy(_quad);
            Object.Destroy(_material);
            Object.Destroy(_mask);
        }
    }
}
