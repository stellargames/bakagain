namespace BakAgain.CutScenes {
    using BakAgain.CutScenes.Extensions;
    using BakAgain.Graphics;
    using GameData.Resources.Animation;
    using UnityEngine;

    public static class CutsceneStateExtensions {
        private static readonly int NextTex = Shader.PropertyToID("_NextTex");
        private static readonly int NextShare = Shader.PropertyToID("_NextShare");
        private static readonly int Flat = Shader.PropertyToID("_Flat");

        public static void RenderIndexed(this CutsceneState cutsceneState) {
            if (!cutsceneState.IndexedMaterial) {
                return;
            }
            cutsceneState.DrawIndexed(cutsceneState.CurrentIndexedBuffer);
        }

        // On black: where only a mod's picture was drawn the original's are see-through, and through that picture's own
        // holes (a page's torn edge) the step before would show.
        private static void DrawIndexed(this CutsceneState cutsceneState, Texture indexed) {
            RenderTexture.active = cutsceneState.OutputBuffer;
            GL.Clear(false, true, Color.black);
            RenderTexture.active = null;
            Graphics.Blit(indexed, cutsceneState.OutputBuffer, cutsceneState.IndexedMaterial);
        }

        public static void RenderDirect(this CutsceneState cutsceneState) {
            if (!cutsceneState.DirectMaterial) {
                return;
            }
            Graphics.Blit(cutsceneState.CurrentDirectBuffer, cutsceneState.OutputBuffer, cutsceneState.DirectMaterial);
        }

        /// <summary>
        /// One step of a fade: the original's pictures <paramref name="indexed"/> under the palette as it is now, and a
        /// mod's pictures over them. Those have no pens to fade by, so a fade of the whole palette takes them to or from
        /// <paramref name="flat"/>, and a fade of some pens goes from what the frame began with to what it has drawn.
        /// </summary>
        /// <param name="progress">How far the fade is, 0 to 1.</param>
        internal static void RenderFade(
            this CutsceneState cutsceneState, Texture indexed, bool wholePalette, bool fadesIn, Color flat, float progress) {
            cutsceneState.DrawIndexed(indexed);

            Material direct = cutsceneState.DirectMaterial;
            direct.SetTexture(NextTex, cutsceneState.CurrentDirectBuffer);
            direct.SetFloat(NextShare, !wholePalette ? progress : fadesIn ? 1f : 0f);
            direct.SetVector(Flat, new Vector4(flat.r, flat.g, flat.b, !wholePalette ? 0f : fadesIn ? 1f - progress : progress));
            Graphics.Blit(cutsceneState.GetDirectBuffer(0), cutsceneState.OutputBuffer, direct);
            direct.SetFloat(NextShare, 0f);
            direct.SetVector(Flat, Vector4.zero);

            cutsceneState.RenderOutput();
        }

        public static void PrepareBuffers(this CutsceneState cutsceneState) {
            // *** BUFFER 0 IS THE FRAME'S STARTING SNAPSHOT, AND THE FADES DEPEND ON IT. ***
            // This was commented out under "I'm not sure why this was there", which broke fade-out.
            //
            // A fade must ramp the image as it stood when the frame BEGAN, not as it stands when the
            // fade command is reached. INTRO frame 21 is SetColors(0,0), FillArea(230,240,1140,708),
            // StoreScreen, FadeOut(208,48) — the FillArea has already blacked the "presents" text out
            // by the time the fade runs, so fading the CURRENT buffer fades something that is
            // already gone and the text simply vanishes. Fading this snapshot ramps the text away as
            // intended. Frame 19 does the same to the logo.
            //
            // With the copy gone, buffer 0 was left stale, which is why the fade first appeared to
            // blank the screen and then, once it read the current buffer instead, to be instant.
            cutsceneState.ForgetPictureLoops();
            Graphics.CopyTexture(cutsceneState.CurrentIndexedBuffer, cutsceneState.GetIndexedBuffer(0));
            Graphics.CopyTexture(cutsceneState.CurrentDirectBuffer, cutsceneState.GetDirectBuffer(0));
            Graphics.CopyTexture(cutsceneState.BackgroundIndexedBuffer, cutsceneState.CurrentIndexedBuffer);
            Graphics.CopyTexture(cutsceneState.BackgroundDirectBuffer, cutsceneState.CurrentDirectBuffer);
        }

        public static void RenderOutput(this CutsceneState cutsceneState) {
            Graphics.CopyTexture(cutsceneState.OutputBuffer, cutsceneState.Canvas);
            BakAgain.Book.BookPageCurl.CutsceneFrameShown();
        }

        public static void CopyBuffer(this CutsceneState cutsceneState, int src, int dst) {
            if (src == dst) {
                return;
            }
            Graphics.CopyTexture(cutsceneState.GetIndexedBuffer(src), cutsceneState.GetIndexedBuffer(dst));
            Graphics.CopyTexture(cutsceneState.GetDirectBuffer(src), cutsceneState.GetDirectBuffer(dst));
        }

        public static void CopyArea(this CutsceneState cutsceneState, int src, int dst, IArea area) {
            // A buffer copied onto itself is unchanged; Unity refuses the call and logs an error
            // (C31: SetTargetBuffer(1) while drawing into buffer 1, then CopyToTargetBuffer).
            if (src == dst) {
                return;
            }
            Area scaledArea = area.Scale<Area>(cutsceneState.ScaleFromOriginal);
            Drawing.CopyArea(cutsceneState.GetIndexedBuffer(src), cutsceneState.GetIndexedBuffer(dst), scaledArea);
            Drawing.CopyArea(cutsceneState.GetDirectBuffer(src), cutsceneState.GetDirectBuffer(dst), scaledArea);

        }
    }
}