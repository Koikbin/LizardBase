using System.IO;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.SceneManagement;
using UnityEngine;

// 完整流程版(實驗室 → 場景1)打包到頭盔。做法照 Scene1Builder:
// - 打包清單 = 實驗室(第一個,開 App 先進這裡)+ 場景1,不看也不改 Build Settings
// - 打包期間暫時改套件名稱 / 產品名(頭盔上是另一個 App),結束後(不論成敗)改回原值
public static class FullFlowBuilder
{
    static readonly string[] Scenes =
    {
        "Assets/NOVA/實驗室/實驗室.unity",
        "Assets/NOVA/太空/Scenes/場景1.0.unity",
    };
    const string PackageName = "com.nova7.lizard.project.full2";
    const string ProductName = "Project Nova7 B";
    const string ApkPath = "Temp/FullFlowBuild/LizardFull.apk";

    [MenuItem("Tools/完整流程/打包並安裝到頭盔")]
    public static void BuildAndRun()
    {
        foreach (var s in Scenes)
        {
            if (File.Exists(s)) continue;
            EditorUtility.DisplayDialog("完整流程", "找不到 " + s, "OK");
            return;
        }
        if (EditorUserBuildSettings.activeBuildTarget != BuildTarget.Android)
        {
            EditorUtility.DisplayDialog("完整流程", "目前的平台不是 Android,請先在 Build Profiles 切到 Android。", "OK");
            return;
        }
        if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;

        var android = NamedBuildTarget.Android;
        string oldId = PlayerSettings.GetApplicationIdentifier(android);
        string oldProduct = PlayerSettings.productName;

        if (!EditorUtility.DisplayDialog("完整流程",
                $"打包 實驗室 → 場景1,並安裝、啟動到接著的頭盔。\n\n" +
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
                scenes = Scenes,
                locationPathName = ApkPath,
                target = BuildTarget.Android,
                targetGroup = BuildTargetGroup.Android,
                options = BuildOptions.AutoRunPlayer,
            };
            var report = BuildPipeline.BuildPlayer(options);
            Debug.Log($"[完整流程] 打包結果:{report.summary.result},錯誤 {report.summary.totalErrors} 個,APK:{ApkPath}");
        }
        finally
        {
            PlayerSettings.SetApplicationIdentifier(android, oldId);
            PlayerSettings.productName = oldProduct;
            AssetDatabase.SaveAssets();
            Debug.Log($"[完整流程] 套件名稱已改回 {PlayerSettings.GetApplicationIdentifier(android)},產品名 {PlayerSettings.productName}");
        }
    }
}
