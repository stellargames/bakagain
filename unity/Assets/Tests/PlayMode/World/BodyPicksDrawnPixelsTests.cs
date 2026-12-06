using BakAgain.World;
using BakAgain.World.Encounters;
using NUnit.Framework;
using UnityEngine;

namespace BakAgain.Tests.PlayMode.World {
    /// <summary>
    /// A body (or roaming creature) answers a click only where its picture is drawn: the ray is met with the quad
    /// where SpritePass.hlsl draws it and the texel there read (forum p158, where a body caught clicks over its whole
    /// creature canvas).
    /// </summary>
    public class BodyPicksDrawnPixelsTests {
        private static readonly Vector3 Pivot = new Vector3(6700f, 0f, 10600f);

        private GameObject _sprite;
        private Camera _camera;
        private Texture2D _texture;
        private Material _material;

        [SetUp]
        public void SetUp() {
            _camera = new GameObject("WorldCamera (test)").AddComponent<Camera>();
            // Two texels: the left one transparent, the right one drawn.
            _texture = new Texture2D(2, 1, TextureFormat.RGBA32, false) { filterMode = FilterMode.Point };
            _texture.SetPixels(new[] { new Color(0f, 0f, 0f, 0f), Color.red });
            _texture.Apply();
            _material = new Material(Shader.Find("Sprites/Default")) { mainTexture = _texture };
            var mesh = new Mesh {
                vertices = new[] {
                    new Vector3(-0.5f, 0f, 0f), new Vector3(0.5f, 0f, 0f),
                    new Vector3(0.5f, 1f, 0f), new Vector3(-0.5f, 1f, 0f),
                },
                uv = new[] { new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(0f, 1f) },
                triangles = new[] { 0, 2, 1, 0, 3, 2 },
            };
            _sprite = new GameObject("body");
            _sprite.transform.position = Pivot;
            _sprite.AddComponent<MeshFilter>().sharedMesh = mesh;
            _sprite.AddComponent<MeshRenderer>().sharedMaterial = _material;
            _sprite.AddComponent<ArenaCorpse>();
        }

        [TearDown]
        public void TearDown() {
            Object.DestroyImmediate(_sprite);
            Object.DestroyImmediate(_camera.gameObject);
            Object.DestroyImmediate(_material);
            Object.DestroyImmediate(_texture);
        }

        private bool Hits(float heading, float x, float scaleX) {
            _sprite.transform.localScale = new Vector3(scaleX, 2f, 2f);
            Vector3 f = Quaternion.Euler(0f, heading, 0f) * Vector3.forward;
            _camera.transform.position = Pivot - f * 8f + Vector3.up * 2.3f;
            _camera.transform.rotation = Quaternion.LookRotation(Pivot + Vector3.up - _camera.transform.position);
            Vector3 right = _camera.transform.right;
            right.y = 0f;
            right.Normalize();
            // Where the shader draws quad x (scaled, signed: a negative scale mirrors), at half height.
            Vector3 drawn = Pivot + right * (x * scaleX) + Vector3.up * 1f;
            var ray = new Ray(_camera.transform.position, (drawn - _camera.transform.position).normalized);
            var collider = _sprite.AddComponent<BoxCollider>();
            try {
                return WorldPicker.HitsDrawnPixel(collider, ray, _camera);
            } finally {
                Object.DestroyImmediate(collider);
            }
        }

        [Test]
        public void TheDrawnHalfIsHit_TheTransparentHalfIsNot_FromEveryHeading() {
            for (int h = 0; h < 360; h += 45) {
                Assert.IsTrue(Hits(h, 0.25f, 2f), $"heading {h}: the drawn texel");
                Assert.IsFalse(Hits(h, -0.25f, 2f), $"heading {h}: the transparent texel");
                Assert.IsFalse(Hits(h, 0.75f, 2f), $"heading {h}: beside the quad");
            }
        }

        [Test]
        public void AMirroredBodyIsHitWhereItsMirroredPictureIsDrawn() {
            Assert.IsTrue(Hits(0f, 0.25f, -2f), "the drawn texel, drawn on the other side");
            Assert.IsFalse(Hits(0f, -0.25f, -2f), "the transparent texel");
        }

        [Test]
        public void ScenerySpritesKeepTheirWholeBox() {
            Object.DestroyImmediate(_sprite.GetComponent<ArenaCorpse>());
            Assert.IsTrue(Hits(0f, -0.25f, 2f), "not a body or creature: the box answers");
        }
    }
}
