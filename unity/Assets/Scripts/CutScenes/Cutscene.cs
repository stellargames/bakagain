namespace BakAgain.CutScenes {
    using GameData.Resources.Animation;
    using System.Collections.Generic;

    internal class Cutscene {
        public Cutscene(string scriptFile, List<AnimatorScript> scripts, List<Frame> frames) {
            ScriptFile = scriptFile;
            Scripts = scripts;
            Frames = frames;
        }

        /// <summary>The animation script the frames come from, <c>C11.TTM</c>.</summary>
        public string ScriptFile { get; }
        public List<AnimatorScript> Scripts { get; }
        public List<Frame> Frames { get; }
    }
}