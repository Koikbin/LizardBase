using UnityEngine;

// 跨場景保留的遊戲進度(靜態資料:換場景、重新載入都還在,關掉 App 才清空)。
//   PendingCheckpoint:下一個載入的場景要從哪個關卡起點開始(LevelCheckpoints 讀完就清掉)。null = 場景預設(第一個起點)
//   CurrentCheckpoint:目前這一關的起點名稱(暫停選單「回到這一關開頭」用)
//   GroundCalibrated :這次執行中有沒有按過右手 B 校準地面(收到 ground_calibrated 事件)
//   SkippedLab       :有沒有用暫停選單跳過實驗室訓練
public static class GameProgress
{
    public static string PendingCheckpoint;
    public static string CurrentCheckpoint;
    public static bool GroundCalibrated;
    public static bool SkippedLab;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics()
    {
        PendingCheckpoint = null;
        CurrentCheckpoint = null;
        GroundCalibrated = false;
        SkippedLab = false;
    }

    // GuideEvents 在 SubsystemRegistration 清空訂閱,所以這裡晚一點(BeforeSceneLoad)才訂閱
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    static void Hook()
    {
        GuideEvents.Raised -= OnEvent;
        GuideEvents.Raised += OnEvent;
    }

    static void OnEvent(string e)
    {
        if (e == "ground_calibrated") GroundCalibrated = true;
    }
}
