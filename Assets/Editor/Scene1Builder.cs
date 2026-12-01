using System.IO;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.SceneManagement;
using UnityEngine;

// 場景 1（NOVA 建模更新版）打包到頭盔。做法和 AntLaunch 的打包一樣：
// - 只打包場景 1，不看 Build Settings 的勾選，也不改場景清單
// - 打包期間暫時改套件名稱 / 產品名，所以裝到頭盔是另一個 App，不會蓋掉其他測試版
// - 打包結束後（不論成敗）把套件名稱 / 產品名改回原值
public static class Scene1Builder
{
    const string ScenePath = "Assets/NOVA/太空/Scenes/場景1.0.unity";
    const string PackageName = "com.yourname.lizardbase.scene1";
    const string ProductName = "LizardScene1";
    const string ApkPath = "Temp/Scene1Build/LizardScene1.apk";

    [MenuItem("Tools/場景1/打包並安裝到頭盔")]
    public static void BuildAndRun()
    {
        if (!File.Exists(ScenePath))
        {
            EditorUtility.DisplayDialog("場景1", "找不到 " + ScenePath, "OK");
            return;
        }
        if (EditorUserBuildSettings.activeBuildTarget != BuildTarget.Android)
        {
            EditorUtility.DisplayDialog("場景1", "目前的平台不是 Android,請先在 Build Profiles 切到 Android。", "OK");
            return;
        }
        if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;

        var android = NamedBuildTarget.Android;
        string oldId = PlayerSettings.GetApplicationIdentifier(android);
        string oldProduct = PlayerSettings.productName;

        if (!EditorUtility.DisplayDialog("場景1",
                $"只打包 {ScenePath},並安裝、啟動到接著的頭盔。\n\n" +
                $"打包期間暫時改成:\n套件 {PackageName}\n產品名 {ProductName}\n\n" +
                $"打包結束後改回:\n套件 {oldId}\n產品名 {oldProduct}",
                "開始", "取消"))
            return;

        Directory.CreateDirectory(Path.GetDirectoryName(ApkPath));
        try
        {
            PlayerSettings.SetApplicationIdentifier(android, PackageName);
            PlayerSettings.productName = ProductName;

            var options = new BuildPlayerOptions
            {
                scenes = new[] { ScenePath },
                locationPathName = ApkPath,
                target = BuildTarget.Android,
                targetGroup = BuildTargetGroup.Android,
                options = BuildOptions.AutoRunPlayer,
            };
            var report = BuildPipeline.BuildPlayer(options);
            Debug.Log($"[場景1] 打包結果:{report.summary.result},錯誤 {report.summary.totalErrors} 個,APK:{ApkPath}");
        }
        finally
        {
            PlayerSettings.SetApplicationIdentifier(android, oldId);
            PlayerSettings.productName = oldProduct;
            AssetDatabase.SaveAssets();
            Debug.Log($"[場景1] 套件名稱已改回 {PlayerSettings.GetApplicationIdentifier(android)},產品名 {PlayerSettings.productName}");
        }
    }
}
