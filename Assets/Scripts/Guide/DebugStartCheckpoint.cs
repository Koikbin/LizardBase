using UnityEngine;

// 測試用:讓場景直接從 LevelCheckpoints 的某個起點開始(例如「地洞重生點」),不用先走進去一次。
// 做法和暫停選單的「重新開始此關」一樣:在 LevelCheckpoints.Awake 之前設定 GameProgress.PendingCheckpoint,
// 所以起點位置、主引導從第幾步開始,都照 LevelCheckpoints 的設定。
//   - Editor(含 Quest Link)按 Play:Active In Editor 打勾就有作用
//   - 頭盔上的 Development Build:Active In Development Build 打勾才有作用
//   - 正式版(非 Development Build)一律沒有作用
// 每次開遊戲只套用一次:之後換場景、暫停選單重新開始都照正常流程。
// 暫停選單已經指定起點(「重新開始此關」)時不蓋掉。
[DefaultExecutionOrder(-1000)]   // 比 LevelCheckpoints(預設 0)早 Awake
public class DebugStartCheckpoint : MonoBehaviour
{
    [Tooltip("要從哪個起點開始(LevelCheckpoints 裡的名稱)")]
    public string startCheckpoint = "地洞入口外";
    [Tooltip("Editor 按 Play(含 Quest Link)時有作用")]
    public bool activeInEditor = true;
    [Tooltip("頭盔上的 Development Build 有作用。打包正式版前不用關,非 Development Build 一律沒有作用")]
    public bool activeInDevelopmentBuild = false;

    static bool appliedThisSession;
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics() { appliedThisSession = false; }

    void Awake()
    {
        if (appliedThisSession || string.IsNullOrEmpty(startCheckpoint)) return;
        bool active = Application.isEditor ? activeInEditor : (Debug.isDebugBuild && activeInDevelopmentBuild);
        if (!active) return;
        appliedThisSession = true;
        if (!string.IsNullOrEmpty(GameProgress.PendingCheckpoint)) return;   // 暫停選單已經指定了
        GameProgress.PendingCheckpoint = startCheckpoint;
        Debug.LogWarning($"[測試] 從起點「{startCheckpoint}」開始(DebugStartCheckpoint,測完記得取消勾選或刪掉)", this);
    }
}
