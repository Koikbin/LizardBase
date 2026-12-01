using UnityEngine;
using UnityEngine.SceneManagement;

// 只在 FullTest 場景：接上麥克風吹龍偵測，不用改場景檔。
//   1. 沒有 BlowMicDetector 就建一個（HUD、blowlog、wav）
//   2. 舌頭用 MicOnly（2026-11-30 實測：深度只在 19% 的吹氣時間看到吹龍，長度被採用的只有 5 幀，跟只用麥克風差不多）
//   3. 關掉 BlowoutDepthProbe（射線 + 深度圖長條偵測），省效能；舌頭縮回速度仍沿用它的 retractSpeed 設定
//   4. 關掉 B / A 測試標記（FullTest 裡 B = 地面校準、A = 遊戲結束後重新開始）
// 偵錯鍵（按住左手食指扳機 + X / Y / 左握把）在 FullTest 裡已經不會觸發膨脹校準、重設視角、抓地。
// 遊戲結束後重新開始會重新載入場景，所以每次載入 FullTest 都要再接一次（不能只用 AfterSceneLoad）。
// 其他場景什麼都不做。要停用：把 Enabled 改成 false。
public static class FullTestBlowBootstrap
{
    const string SceneName = "FullTest";
    public static bool Enabled = true;
    // false = 不關深度偵測（想在 FullTest 試 DepthAssist 時改這裡）
    public static bool DisableDepthProbe = true;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    static void Register()
    {
        SceneManager.sceneLoaded -= OnSceneLoaded;   // 編輯器關掉 Domain Reload 時避免重複登記
        SceneManager.sceneLoaded += OnSceneLoaded;
    }

    // sceneLoaded 在場景物件的 Awake / OnEnable 之後、Start 之前呼叫
    static void OnSceneLoaded(Scene scene, LoadSceneMode mode)
    {
        if (!Enabled || scene.name != SceneName) return;

        var mic = Object.FindAnyObjectByType<BlowMicDetector>();
        if (mic == null)
        {
            mic = new GameObject("BlowMicDetector (FullTestBlowBootstrap)").AddComponent<BlowMicDetector>();
            SceneManager.MoveGameObjectToScene(mic.gameObject, scene);
            Debug.Log("[FullTestBlow] 已建立 BlowMicDetector");
        }
        mic.logMarkers = false;

        foreach (var tongue in Object.FindObjectsByType<TongueTrigger>(FindObjectsSortMode.None))
        {
            tongue.lengthSource = TongueTrigger.LengthSource.MicOnly;
            Debug.Log($"[FullTestBlow] 舌頭用 MicOnly（吹龍輸入 {(tongue.useDepth ? "開" : "關")}，左搖桿按下切換）：{tongue.name}");
        }

        if (DisableDepthProbe)
        {
            foreach (var probe in Object.FindObjectsByType<BlowoutDepthProbe>(FindObjectsSortMode.None))
            {
                probe.enabled = false;
                Debug.Log("[FullTestBlow] 已關閉深度偵測：" + probe.name);
            }
        }
    }
}
