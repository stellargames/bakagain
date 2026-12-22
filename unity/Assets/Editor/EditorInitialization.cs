namespace BakAgain.Editor {
    using BakAgain.Core;
    using UnityEditor;
    using UnityEditor.SceneManagement;
    using UnityEngine;
    using UnityEngine.SceneManagement;

    [InitializeOnLoad]
    public class EditorInitialization {
        private const string MainScene = "Assets/Scenes/Main.unity";

        static EditorInitialization() {
            ResourceManagementInitializer.InitializeResourceManagement();
            EditorApplication.delayCall += LeaveUntitledScene;
        }

        /// <summary>
        /// Opens the game's scene in place of an untouched Untitled one. Play works there too, but its default sun
        /// blackens the floors underground, and a test run brings back whatever scene was open before it.
        /// </summary>
        private static void LeaveUntitledScene() {
            Scene scene = SceneManager.GetActiveScene();
            if (!Application.isBatchMode && !EditorApplication.isPlayingOrWillChangePlaymode
                && SceneManager.sceneCount == 1 && scene.path == "" && !scene.isDirty) {
                EditorSceneManager.OpenScene(MainScene);
            }
        }
    }
}
