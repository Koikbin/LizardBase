using System.IO;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.SceneManagement;
using UnityEngine;

// 只打包實驗室到頭盔(測實驗室流程用,不含場景1,打包和安裝都比較快)。做法照 FullFlowBuilder / Scene1Builder:
// - 打包清單只有實驗室,不看也不改 Build Settings
// - 打包期間暫時改套件名稱 / 產品名(頭盔上是另一個 App,不會蓋掉 LizardFull / LizardScene1),結束後改回原值
// - 引導結束時場景1 不在 App 裡,GuideSceneTransition 會留在實驗室(不淡出、不換場景)
public static class LabOnlyBuilder
{
    const string ScenePath = "Assets/NOVA/實驗室/實驗室.unity";
    const string PackageName = "com.yourname.lizardbase.lab";
    const string ProductName = "LizardLab";
    const string ApkPath = "Temp/LabBuild/LizardLab.apk";

    [MenuItem("Tools/實驗室/打包並安裝到頭盔")]
    public static void BuildAndRun()
    {
        if (!File.Exists(ScenePath))
        {
            EditorUtility.DisplayDialog("實驗室", "找不到 " + ScenePath, "OK");
            return;
        }
        if (EditorUserBuildSettings.activeBuildTarget != BuildTarget.Android)
        {
            EditorUtility.DisplayDialog("實驗室", "目前的平台不是 Android,請先在 Build Profiles 切到 Android。", "OK");
            return;
        }
        if (EditorApplication.isPlaying)
        {
            EditorUtility.DisplayDialog("實驗室", "請先停止 Play 再打包。", "OK");
            return;
        }
        if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;

        var android = NamedBuildTarget.Android;
        string oldId = PlayerSettings.GetApplicationIdentifier(android);
        string oldProduct = PlayerSettings.productName;

        if (!EditorUtility.DisplayDialog("實驗室",
                $"只打包 {ScenePath},並安裝、啟動到接著的頭盔。\n" +
                "(不含場景1:引導結束後會留在實驗室)\n\n" +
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
            Debug.Log($"[實驗室] 打包結果:{report.summary.result},錯誤 {report.summary.totalErrors} 個,APK:{ApkPath}");
        }
        finally
        {
            PlayerSettings.SetApplicationIdentifier(android, oldId);
            PlayerSettings.productName = oldProduct;
            AssetDatabase.SaveAssets();
            Debug.Log($"[實驗室] 套件名稱已改回 {PlayerSettings.GetApplicationIdentifier(android)},產品名 {PlayerSettings.productName}");
        }
    }
}
