namespace BakAgain.UI {
    using BakAgain.CutScenes;
    using BakAgain.ResourceManagement.Models;
    using BakAgain.Utility;
    using UnityEngine;
    using UnityEngine.UIElements;

    /// <summary>
    /// One moving part of a mod picture that is shown as a UI element's background, such as the wall behind a
    /// speaker: a child of that element which shows the frame that is due. A location's own picture moves in
    /// <see cref="CutsceneState.AdvanceLoops"/>; both go by the same clock.
    /// </summary>
    internal sealed class PictureLoopView : VisualElement {
        private readonly IndexedTexture _picture;
        private readonly PictureLoop _loop;
        private readonly int _index;
        private Texture2D _frame;
        private int _shown = -1;

        /// <summary>Puts every loop of <paramref name="picture"/> on <paramref name="host"/>, which shows that picture over its whole size.</summary>
        internal static void AddAll(VisualElement host, IndexedTexture picture) {
            for (int i = 0; i < picture.Loops.Count; i++) {
                host.Add(new PictureLoopView(picture, i));
            }
        }

        private PictureLoopView(IndexedTexture picture, int index) {
            _picture = picture;
            _loop = picture.Loops[index];
            _index = index;
            pickingMode = PickingMode.Ignore;
            style.position = Position.Absolute;
            style.width = Length.Percent(100f * _loop.Width / picture.Width);
            style.height = Length.Percent(100f * _loop.Height / picture.Height);
            style.backgroundSize = new BackgroundSize(Length.Percent(100), Length.Percent(100));
            style.visibility = Visibility.Hidden;
            RegisterCallback<DetachFromPanelEvent>(_ => {
                UnityObjectUtil.Destroy(_frame);
                _frame = null;
                _shown = -1;
            });
            schedule.Execute(() => Show(Time.realtimeSinceStartupAsDouble)).Every(0);
        }

        /// <summary>Shows the frame that is due at a moment, or nothing while the loop rests.</summary>
        internal void Show(double seconds) {
            int due = CutsceneState.FrameDue(_loop, _index, seconds);
            if (due == _shown || !_picture.LoopSheet) {   // the sheet goes with its picture
                return;
            }
            _shown = due;
            style.visibility = due < 0 ? Visibility.Hidden : Visibility.Visible;
            if (due < 0) {
                return;
            }
            Texture2D sheet = _picture.LoopSheet;
            if (!_frame) {
                // The sheet is read raw, for the cutscene buffers. The same bytes in an sRGB texture are what the UI expects.
                _frame = new Texture2D(_loop.Width, _loop.Height, sheet.format, mipChain: false, linear: false) { wrapMode = TextureWrapMode.Clamp, name = sheet.name };
                style.backgroundImage = _frame;
            }
            Vector2Int from = _loop.SheetPlaceOf(due, sheet.width), place = _loop.PlaceOf(due);
            Graphics.CopyTexture(sheet, 0, 0, from.x, sheet.height - from.y - _loop.Height, _loop.Width, _loop.Height, _frame, 0, 0, 0, 0);
            style.left = Length.Percent(100f * place.x / _picture.Width);
            style.top = Length.Percent(100f * place.y / _picture.Height);
            MarkDirtyRepaint();
        }
    }
}
