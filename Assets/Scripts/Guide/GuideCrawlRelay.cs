using UnityEngine;

// 爬行練習:引導走到 Step Number 這一步時,記下玩家位置;玩家水平爬超過 Crawl Meters(實際公尺,自動除以玩家縮放)
// 就發出 Event Name(填在這一步的完成事件)。爬的進度顯示在字幕下方的進度條。
public class GuideCrawlRelay : MonoBehaviour
{
    public GuideRunner runner;
    [Tooltip("第幾步是爬行練習(從 1 開始算)")]
    [Min(1)] public int stepNumber = 5;
    [Tooltip("玩家(LizardLocomotion 所在的物件)。留空 = 自動找")]
    public Transform player;
    [Tooltip("要爬多遠才算完成(實際公尺。玩家 0.25 倍大時,實際 1 公尺 = 世界 0.25)")]
    [Min(0.1f)] public float crawlMeters = 1.5f;
    public string eventName = "crawled";
    [Tooltip("打勾 = 引導還沒走到爬行練習這一步之前,玩家不能爬也不能跳(只能轉頭看)。走到這一步才放開")]
    public bool lockMovementBeforeStep = true;
    [Tooltip("打勾 = 爬滿就鎖住不能再爬(隊友 12-18 加的)。2026-12-21 使用者要求練習完可以自由行走:預設不勾,欄位名稱換過,場景裡舊的勾選不會沿用")]
    public bool lockAfterCrawled = false;

    const string LockReason = "訓練基地:還沒到爬行練習";
    const string DoneReason = "訓練基地:爬行練習完成";
    LizardLocomotion locomotion;

    void UpdateLock()
    {
        if (!lockMovementBeforeStep) return;
        if (locomotion == null) locomotion = FindFirstObjectByType<LizardLocomotion>();
        if (locomotion == null) return;
        // 引導還沒開始播(剛進場景、第一個面板還沒出來)也算「還沒到」:一開場就不能爬
        bool before = runner != null && !runner.IsFinished && !done
                      && (!runner.IsRunning || runner.StepIndex + 1 < stepNumber);
        if (before && locomotion.MoveBlockedBy == null) locomotion.MoveBlockedBy = LockReason;
        else if (!before && locomotion.MoveBlockedBy == LockReason) locomotion.MoveBlockedBy = null;
    }

    void OnDisable()
    {
        if (locomotion != null && locomotion.MoveBlockedBy == LockReason) locomotion.MoveBlockedBy = null;
    }

    bool active;
    bool done;
    float travelled;
    Vector3 lastPos;

    void Update()
    {
        UpdateLock();
        bool inStep = runner != null && runner.IsRunning && runner.StepIndex + 1 == stepNumber && runner.IsLastPage && !runner.IsShowingCompleteLine;
        if (inStep != active)
        {
            active = inStep;
            if (active)
            {
                if (player == null)
                {
                    var loco = FindFirstObjectByType<LizardLocomotion>();
                    if (loco != null) player = loco.transform;
                }
                if (player != null) lastPos = player.position;
                travelled = 0f;
            }
            else if (runner != null) runner.SetProgress(-1f);
        }
        if (!active || done || player == null) return;

        // 累計爬過的水平距離(轉彎繞圈也算),不是直線距離
        Vector3 d = player.position - lastPos;
        d.y = 0f;
        lastPos = player.position;
        var rig = GuideRigUtil.FindRig();
        float scale = Mathf.Max(0.01f, rig != null ? rig.transform.lossyScale.x : 1f);
        if (d.magnitude < 0.5f * scale) travelled += d.magnitude / scale;   // 一幀跳太遠(傳送、重設)不算

        runner.SetProgress(Mathf.Clamp01(travelled / crawlMeters));
        if (travelled < crawlMeters) return;
        done = true;
        runner.SetProgress(-1f);
        // 爬滿了就不能再爬(不然一直往前爬,出發時已經離開原本的位置)
        if (locomotion == null) locomotion = FindFirstObjectByType<LizardLocomotion>();
        if (lockAfterCrawled && locomotion != null && locomotion.MoveBlockedBy == null) locomotion.MoveBlockedBy = DoneReason;
        GuideEvents.Raise(eventName);
    }
}
