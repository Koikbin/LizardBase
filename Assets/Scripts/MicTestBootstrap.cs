using UnityEngine;
using UnityEngine.SceneManagement;

// 只在 MicTest 場景：關掉 MicRecorder（避免和 BlowMicDetector 搶麥克風），
// 場景裡沒有 BlowMicDetector 就自動建一個。不用改場景檔就能單獨測麥克風吹龍偵測。
// 其他場景（FullTest、MechanismTest…）什麼都不做。
// 要回到錄音測試：把這個檔案的 Enabled 改成 false。
public static class MicTestBootstrap
{
    const string SceneName = "MicTest";
    public static bool Enabled = true;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void Run()
    {
        if (!Enabled) return;
        if (SceneManager.GetActiveScene().name != SceneName) return;

        // AfterSceneLoad 在 Awake 之後、Start 之前執行，所以 MicRecorder 的 Start（要權限、建面板）不會跑
        foreach (var rec in Object.FindObjectsByType<MicRecorder>(FindObjectsSortMode.None))
        {
            rec.enabled = false;
            Debug.Log("[MicTestBootstrap] 已停用 MicRecorder：" + rec.name);
        }

        if (Object.FindAnyObjectByType<BlowMicDetector>() == null)
        {
            // font 沒設：實機上 HUD 用英文（編輯器 Play 時 BlowMicDetector 會自己載入中文字型）
            new GameObject("BlowMicDetector (MicTestBootstrap)").AddComponent<BlowMicDetector>();
            Debug.Log("[MicTestBootstrap] 已建立 BlowMicDetector");
        }

        // 舌頭動畫（只用來看偵測效果，不會黏東西）
        if (Object.FindAnyObjectByType<MicTestTongueViz>() == null)
            new GameObject("MicTestTongueViz (MicTestBootstrap)").AddComponent<MicTestTongueViz>();
    }
}
