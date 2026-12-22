using UnityEngine;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine.SceneManagement;
using System.IO;

[InitializeOnLoad]
public static class DungeonSetup
{
    const string ScenePath = "Assets/DiceDungeon.unity";
    static DungeonSetup() { EditorApplication.delayCall += EnsureScene; }
    [MenuItem("Dice Dungeon/Open Game")]
    public static void OpenGame() { EnsureScene(); EditorSceneManager.OpenScene(ScenePath); }
    [MenuItem("Dice Dungeon/Build Windows")]
    public static void BuildWindows()
    {
        EnsureScene();
        var target = Path.GetFullPath(Path.Combine(Application.dataPath, "../../DiceDungeon-Windows/DiceDungeon.exe"));
        Directory.CreateDirectory(Path.GetDirectoryName(target));
        var report = BuildPipeline.BuildPlayer(new BuildPlayerOptions
        {
            scenes = new[] { ScenePath },
            locationPathName = target,
            target = BuildTarget.StandaloneWindows64,
            options = BuildOptions.None
        });
        if (report.summary.result != UnityEditor.Build.Reporting.BuildResult.Succeeded)
            throw new System.Exception("Windows build failed: " + report.summary.result);
        Debug.Log("DICE DUNGEON build: " + target);
    }
    static void EnsureScene()
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode) return;
        EnsureMaterial();
        if(File.Exists(ScenePath)) return;
        var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
        new GameObject("Dice Dungeon").AddComponent<DiceDungeon>();
        EditorSceneManager.SaveScene(scene, ScenePath);
        EditorBuildSettings.scenes = new[] { new EditorBuildSettingsScene(ScenePath, true) };
    }
    static void EnsureMaterial()
    {
        const string materialPath="Assets/Resources/DiceOpaque.mat";
        if(AssetDatabase.LoadAssetAtPath<Material>(materialPath)) return;
        if(!AssetDatabase.IsValidFolder("Assets/Resources")) AssetDatabase.CreateFolder("Assets","Resources");
        var shader=Shader.Find("Standard") ?? Shader.Find("Diffuse");
        if(!shader) throw new System.Exception("No opaque rendering shader is available.");
        AssetDatabase.CreateAsset(new Material(shader),materialPath);
    }
}
