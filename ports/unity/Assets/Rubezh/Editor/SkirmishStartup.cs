using System.IO;
using Rubezh.Preview;
using UnityEditor.Build;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace Rubezh.EditorTools
{
    public static partial class SkirmishApk
    {
        private const string StartupScenePath = Generated + "/ArenaStartup.unity";

        // The build enters this scene once. Match exits reload SkirmishQA by its own build index.
        private static void CreateStartupScene()
        {
            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            var root = new GameObject("Arena Startup") { tag = "MainCamera" };
            var camera = root.AddComponent<Camera>();
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = new Color32(7, 20, 34, 255);
            camera.cullingMask = 0;
            camera.allowHDR = camera.allowMSAA = false;
            root.AddComponent<AudioListener>();

            var startup = root.AddComponent<ArenaStartup>();
            startup.sceneName = Path.GetFileNameWithoutExtension(ScenePath);
            startup.homeArt = Require<Texture2D>(Generated + "/HomeArt.asset");
            startup.sky = Require<Texture2D>(Generated + "/VanguardArrival.asset");
            startup.medals = Require<Texture2D>(Generated + "/ArenaLaurels.asset");
            startup.lobbyTexts = Require<TextAsset>(Imported + "ports/unity/Art/Map/lobby.csv");
            if (!EditorSceneManager.SaveScene(scene, StartupScenePath))
                throw new BuildFailedException("Could not save the startup scene.");
        }
    }
}
