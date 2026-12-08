using UnityEngine;

// 正式版起點:讓遊戲(Editor 和打包後都一樣)從 LevelCheckpoints 的某個起點開始,例如「實驗室旁」。
// 做法和 DebugStartCheckpoint 一樣(在 LevelCheckpoints.Awake 之前設定 GameProgress.PendingCheckpoint),
// 但不分 Editor / Development Build,正式版也有作用。
// 每次開遊戲只套用一次:之後暫停選單「回到這一關開頭」、死亡重來都照正常流程。
// 暫停選單已經指定起點時不蓋掉。
[DefaultExecutionOrder(-1000)]   // 比 LevelCheckpoints(預設 0)早 Awake
public class GameStartCheckpoint : MonoBehaviour
{
    [Tooltip("要從哪個起點開始(LevelCheckpoints 裡的名稱)。留空 = 場景原本的出生點")]
    public string startCheckpoint = "實驗室旁";

    static bool appliedThisSession;
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics() { appliedThisSession = false; }

    void Awake()
    {
        if (appliedThisSession || string.IsNullOrEmpty(startCheckpoint)) return;
        appliedThisSession = true;
        if (!string.IsNullOrEmpty(GameProgress.PendingCheckpoint)) return;   // 暫停選單已經指定了
        GameProgress.PendingCheckpoint = startCheckpoint;
    }
}
