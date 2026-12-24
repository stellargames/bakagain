namespace BakAgain.CutScenes.AnimationCommands {
    using BakAgain.Core;
    using BakAgain.Graphics;
    using BakAgain.Utility;
    using GameData.Resources.Animation.FrameCommands;
    using System;
    using UnityEngine;
    using ILogger = Microsoft.Extensions.Logging.ILogger; 

    public static class FillAreaExtensions {
        private static readonly ILogger Logger = LogManager.LoggerFactory.CreateLogger(nameof(FillAreaExtensions));

        public static Func<CutsceneState, Awaitable> ToAction(this FillArea args) {
            return cutsceneState => {
                Logger.LogDebug("Running frame command: {Args}", args);

                // *** THE INTERIOR TAKES THE SECOND PEN, NOT THE FIRST. *** TTM 0x2002 assigns
                // p0 to pen_color (and textColor) and p1 to pen_background_color; this
                // opcode is 0xa104, which sets fillEnabled = 1 before draw_box_or_border, so
                // the interior is painted in pen_background_color — p1, which our model calls the
                // BACKGROUND colour. Reading ForegroundColorIndex here painted 131 of the shipped
                // fills in pen 6 where the original uses pen 0.
                Drawing.FillArea(args, cutsceneState.BackgroundColorIndex, cutsceneState, true);

                // ...and the same routine then draws the box's edge in the first pen, when that differs
                // (draw_box_or_border @0x19207): the dark red line round a tavern's picture.
                if (cutsceneState.ForegroundColorIndex != cutsceneState.BackgroundColorIndex) {
                    Drawing.DrawBorder(args, cutsceneState.ForegroundColorIndex, cutsceneState);
                }

                // The whole screen painted over: no page left to light the book around it.
                if (args.X <= 0 && args.Y <= 0 && args.X + args.Width >= Canonical.Width
                    && args.Y + args.Height >= Canonical.Height) {
                    cutsceneState.ScreenBlanked = true;
                }

                return AwaitableUtility.Completed;
            };
        }
    }
}