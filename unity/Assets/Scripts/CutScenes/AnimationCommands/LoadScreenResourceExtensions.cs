namespace BakAgain.CutScenes.AnimationCommands {
    using BakAgain.Core;
    using BakAgain.Graphics;
    using BakAgain.ResourceManagement.Models;
    using GameData.Resources.Animation.FrameCommands;
    using BakAgain.Utility;
    using System;
    using UnityEngine;
    using ILogger = Microsoft.Extensions.Logging.ILogger; 

    public static class LoadScreenResourceExtensions {
        private static readonly ILogger Logger = LogManager.LoggerFactory.CreateLogger(nameof(LoadScreenResourceExtensions)); 

        public static Func<CutsceneState, Awaitable> ToAction(this LoadScreenResource args) {
            return cutsceneState => {
                Logger.LogDebug("Running frame command: {Args}", args);

                IndexedTexture backgroundImage = cutsceneState.Resources.Get<IndexedTexture>(args.Filename);

                if (backgroundImage == null) {
                    Logger.LogError("Failed to load {ResourceType} with filename {Filename}", nameof(IndexedTexture), args.Filename);

                    return AwaitableUtility.Completed;
                }

                if (!backgroundImage.IsIndexed) {
                    // A screen takes the place of all that was there; a mod's page has see-through tears that would show it.
                    foreach (RenderTexture buffer in new[] { cutsceneState.CurrentIndexedBuffer, cutsceneState.CurrentDirectBuffer }) {
                        RenderTexture.active = buffer;
                        GL.Clear(false, true, Color.clear);
                    }
                    RenderTexture.active = null;
                }
                Drawing.DrawImage(backgroundImage, 0, 0, Orientation.Normal, Vector2.one, cutsceneState);
                cutsceneState.CopyBuffer(cutsceneState.CurrentDrawBufferIndex, cutsceneState.BackgroundBufferIndex);
                // A parchment screen (CHAPTER.SCR) gets the open book around it; a picture clears it.
                cutsceneState.ShowPage(backgroundImage);
                return AwaitableUtility.Completed;
            };
        }
    }
}