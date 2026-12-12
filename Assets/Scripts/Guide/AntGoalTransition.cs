using System.Collections;
using UnityEngine;

// 場景1 第一關:吃滿 Goal Count 隻螞蟻 → (走進傳送點)→ 淡出 → 傳送到下一關起點 → 淡入 → 發出 Complete Event 給主引導。
//
// 計數:AntWander.EatenCount 是靜態計數,換場景、重新載入都不會歸零,
//   所以在 OnEnable 記下當時的值當起點,之後增加的才算(重新載入場景 = 新的物件 = 重新從 0 算)。
//   場景裡任何 AntWander 螞蟻被吃掉都算。
// 吃滿時:顯示 Show When Ready 的物件(傳送點外觀),發出 Reached Event 給主引導(暫停中先等)。
// 傳送點模式(Portal Zones 有東西):吃滿、主引導走到第 Wait For Step 步(台詞至少顯示 Min Line Seconds 秒)之後,
//   玩家(腳底)在任何一個範圍裡就換關;沒吃滿走進去 = 什麼都不會發生。
//   (吃到第 5 隻時已經站在範圍裡 → 等「傳送點已經開啟」那句顯示完才傳)
//   範圍用 GameZone.Contains 判斷,範圍物件停用也照樣算,所以「沒吃滿不傳送」靠的是這裡的判斷,不是物件開關。
// 沒有傳送點:吃滿而且主引導走到第 Wait For Step 步(台詞至少顯示 Min Line Seconds 秒)就自動換關。
// 暫停選單開著、正在換場景時都先等。
// 不啟動:這次從「下一關起點」或更後面的起點開始(LevelCheckpoints 目前起點不是第一個)= 已經過了這一關。
// 傳送照 SwampVitality.Respawn 的做法:關 CharacterController → 設位置 → SyncTransforms → ResetMotion,
//   全暗時等頭部追蹤正常再 ResetView,然後才淡入。淡出/淡入用頭上的 OVRScreenFade。
public class AntGoalTransition : MonoBehaviour
{
    [Header("目標")]
    [Tooltip("吃滿幾隻螞蟻就換關")]
    [Min(1)] public int goalCount = 5;

    [Header("傳送點(留空 = 吃滿自動換關)")]
    [Tooltip("吃滿之後,玩家走進任何一個範圍就換關(例如另外的傳送點、地洞)")]
    public GameZone[] portalZones;
    [Tooltip("沒吃滿時隱藏,吃滿才顯示(傳送點外觀)")]
    public GameObject[] showWhenReady;
    [Tooltip("吃滿時發出的引導事件(主引導「吃螞蟻」那一步的完成事件)")]
    public string reachedEvent = "ant_goal_reached";

    [Header("主引導")]
    [Tooltip("留空 = 用 LevelCheckpoints 的 Runner")]
    public GuideRunner runner;
    [Tooltip("主引導走到第幾步(從 1 算)才可以換關。0 = 不等引導")]
    [Min(0)] public int waitForStep = 3;
    [Tooltip("那一步的台詞至少顯示幾秒才換關(秒)")]
    [Min(0f)] public float minLineSeconds = 2f;
    [Tooltip("換關淡入後發出的引導事件(主引導那一步的完成事件)")]
    public string completeEvent = "ant_goal_done";

    [Header("下一關")]
    [Tooltip("留空 = 找場景裡第一個 LevelCheckpoints")]
    public LevelCheckpoints checkpoints;
    [Tooltip("傳送到 LevelCheckpoints 裡的哪個起點(同時設成「目前這一關」)")]
    public string nextCheckpoint = "第三關起點";
    [Tooltip("傳送時往上抬多少(世界單位),避免卡進地面")]
    public float spawnLift = 0.02f;

    [Header("玩家(留空 = 自動找)")]
    public Transform player;
    public LizardLocomotion locomotion;
    public TongueTrigger tongue;
    [Tooltip("換關期間關掉(避免拉動中被傳走),傳送完恢復")]
    public TonguePull[] tonguePulls;
    [Tooltip("右搖桿轉向,換關期間關掉")]
    public DebugStickTurn stickTurn;

    [Header("淡出淡入")]
    [Tooltip("淡出、淡入各幾秒(暫時改 OVRScreenFade.fadeTime,做完改回去)")]
    [Min(0.05f)] public float fadeSeconds = 0.6f;
    [Tooltip("傳送後保持全黑幾秒(期間重設視角)")]
    [Min(0f)] public float holdDarkSeconds = 0.5f;
    [Tooltip("保持全黑結束時頭部追蹤還不正常,最多再等幾秒")]
    [Min(0f)] public float maxWaitHeadTrackedSeconds = 3f;

    [Header("換關後關掉的物件(例如第一關的練習螞蟻)")]
    public GameObject[] disableOnTransition;

    [Header("除錯")]
    public bool logEvents = true;
    [Tooltip("測試用:不用吃螞蟻,一開始就當作吃滿(傳送點直接出現,走進去就傳到下一關)。\n" +
             "吃滿的引導事件等主引導走到「等這個事件」的那一步才發(太早發主引導會忽略、卡住);傳送一樣要等主引導走到第 Wait For Step 步。\n" +
             "打包正式版前記得取消勾選")]
    public bool testSkipAntGoal = false;

    public int Eaten => Mathf.Max(0, AntWander.EatenCount - baseline);
    public bool Reached => reached;
    public bool Done => done;
    bool UsePortals => portalZones != null && System.Array.Exists(portalZones, z => z != null);

    int baseline;
    bool reached, reachedEventSent, done, transitioning, active;
    CharacterController controller;

    void OnEnable()
    {
        baseline = AntWander.EatenCount;
    }

    void Awake()
    {
        SetShown(false);
    }

    void Start()
    {
        if (checkpoints == null) checkpoints = FindFirstObjectByType<LevelCheckpoints>();
        if (runner == null && checkpoints != null) runner = checkpoints.runner;
        if (runner == null) runner = FindFirstObjectByType<GuideRunner>();
        if (locomotion == null) locomotion = FindFirstObjectByType<LizardLocomotion>();
        if (player == null && locomotion != null) player = locomotion.transform;
        if (tongue == null) tongue = FindFirstObjectByType<TongueTrigger>();
        if (tonguePulls == null || tonguePulls.Length == 0) tonguePulls = FindObjectsByType<TonguePull>(FindObjectsSortMode.None);
        if (stickTurn == null) stickTurn = FindFirstObjectByType<DebugStickTurn>();
        if (player != null) controller = player.GetComponent<CharacterController>();

        // 從後面的起點開始(重新開始此關、測試起點)= 這一關已經過了
        if (checkpoints != null && checkpoints.CurrentIndex > 0)
        {
            Log($"從起點「{checkpoints.CurrentName}」開始,第一關已過,不啟動");
            done = true;
            SetDisabledObjects();
            return;
        }
        if (player == null) { Debug.LogError("[AntGoal] 找不到 Player(LizardLocomotion),不會換關。", this); return; }
        if (checkpoints == null || checkpoints.Find(nextCheckpoint)?.spawn == null)
            Debug.LogError($"[AntGoal] LevelCheckpoints 裡找不到起點「{nextCheckpoint}」或它沒有 Spawn,不會換關。", this);
        active = true;
        Log($"開始計數:吃滿 {goalCount} 隻" + (UsePortals ? "後走進傳送點" : "") + $"換到「{nextCheckpoint}」(起始計數 {baseline})");
    }

    // 外部重來(不重新載入場景的傳送)時呼叫:計數從現在重新算、傳送點重新隱藏
    public void ResetCount()
    {
        baseline = AntWander.EatenCount;
        lastLogged = 0;
        reached = false;
        reachedEventSent = false;
        SetShown(false);
    }

    int lastLogged;

    void Update()
    {
        if (!active || done || transitioning) return;

        if (!reached)
        {
            int eaten = testSkipAntGoal ? goalCount : Eaten;
            if (eaten != lastLogged) { lastLogged = eaten; Log($"吃掉螞蟻 {Mathf.Min(eaten, goalCount)}/{goalCount}"); }
            if (eaten < goalCount) return;
            reached = true;
            SetShown(true);
            Log((testSkipAntGoal ? "測試:跳過吃螞蟻," : "") + (UsePortals ? $"吃滿 {goalCount} 隻,傳送點開啟" : $"吃滿 {goalCount} 隻"));
        }
        // 暫停中 GuideRunner 會忽略事件,等回到遊戲再發
        // 測試跳過吃螞蟻:一開始就吃滿,要等主引導走到「吃螞蟻」那一步才發,不然會被忽略
        if (!reachedEventSent && !GamePauseMenu.IsPaused && (!testSkipAntGoal || RunnerWantsReached()))
        {
            reachedEventSent = true;
            if (!string.IsNullOrEmpty(reachedEvent)) { Log($"發出引導事件 {reachedEvent}"); GuideEvents.Raise(reachedEvent); }
        }

        if (GamePauseMenu.IsPaused || GuideSceneTransition.IsTransitioning) return;
        if (!GuideReady()) return;
        if (UsePortals && !InPortal()) return;
        var cp = checkpoints != null ? checkpoints.Find(nextCheckpoint) : null;
        if (cp == null || cp.spawn == null) return;
        StartCoroutine(TransitionRoutine(cp.spawn));
    }

    bool InPortal()
    {
        Vector3 pos = player.position;
        foreach (var z in portalZones)
            if (z != null && z.Contains(pos)) { Log($"走進傳送點「{z.name}」"); return true; }
        return false;
    }

    void SetShown(bool shown)
    {
        if (showWhenReady == null) return;
        foreach (var go in showWhenReady) if (go != null) go.SetActive(shown);
    }

    bool GuideReady()
    {
        if (waitForStep <= 0 || runner == null) return true;
        if (runner.IsFinished) return true;
        if (!runner.IsRunning) return false;
        int step = runner.StepIndex + 1;
        if (step > waitForStep) return true;
        return step == waitForStep && runner.TimeInStep >= minLineSeconds;
    }

    // 測試跳過吃螞蟻:主引導現在這一步(最後一頁)在等吃滿事件,或已經走過去了,才發
    bool RunnerWantsReached()
    {
        if (runner == null || runner.IsFinished || string.IsNullOrEmpty(reachedEvent)) return true;
        if (!runner.IsRunning) return false;
        if (waitForStep > 0 && runner.StepIndex + 1 >= waitForStep) return true;
        var step = runner.CurrentStep;
        return step != null && runner.IsLastPage && step.IsCompleteEvent(reachedEvent);
    }

    IEnumerator TransitionRoutine(Transform spawn)
    {
        transitioning = true;
        Log($"吃滿 {goalCount} 隻,換到「{nextCheckpoint}」");

        // 鎖住移動、轉向、舌頭
        bool stickWasEnabled = stickTurn != null && stickTurn.enabled;
        bool[] pullWasEnabled = new bool[tonguePulls != null ? tonguePulls.Length : 0];
        for (int i = 0; i < pullWasEnabled.Length; i++)
            if (tonguePulls[i] != null) { pullWasEnabled[i] = tonguePulls[i].enabled; tonguePulls[i].enabled = false; }
        if (locomotion != null) locomotion.enabled = false;
        if (stickTurn != null) stickTurn.enabled = false;
        if (tongue != null) { tongue.DropCaught(); tongue.SetOverride(this, 0f, false); }

        // 淡出
        var fade = OVRScreenFade.instance != null ? OVRScreenFade.instance : FindFirstObjectByType<OVRScreenFade>();
        float oldFadeTime = fade != null ? fade.fadeTime : 0f;
        if (fade != null)
        {
            fade.fadeTime = fadeSeconds;
            fade.FadeOut();
            yield return new WaitForSeconds(fadeSeconds + 0.05f);
        }
        else Debug.LogWarning("[AntGoal] 頭上沒有 OVRScreenFade,不淡出直接傳送。", this);

        // 傳送(全黑)
        Vector3 p = spawn.position + Vector3.up * spawnLift;
        Quaternion r = Quaternion.Euler(0f, spawn.eulerAngles.y, 0f);
        if (controller != null) controller.enabled = false;
        player.SetPositionAndRotation(p, r);
        if (controller != null) controller.enabled = true;
        Physics.SyncTransforms();
        if (checkpoints != null) checkpoints.SetCurrent(nextCheckpoint);
        else GameProgress.CurrentCheckpoint = nextCheckpoint;
        SetDisabledObjects();
        SetShown(false);
        Log($"傳送到 {p}");

        if (locomotion != null) { locomotion.enabled = true; locomotion.ResetMotion(); }

        // 全黑中等頭部追蹤正常,重設視角
        if (holdDarkSeconds > 0f) yield return new WaitForSeconds(holdDarkSeconds);
        float giveUpAt = Time.time + maxWaitHeadTrackedSeconds;
        while (!HeadTracked() && Time.time < giveUpAt) yield return null;
        if (locomotion != null && locomotion.enabled && HeadTracked()) locomotion.ResetView();

        // 恢復操作
        if (stickTurn != null) stickTurn.enabled = stickWasEnabled;
        for (int i = 0; i < pullWasEnabled.Length; i++)
            if (tonguePulls[i] != null) tonguePulls[i].enabled = pullWasEnabled[i];
        if (tongue != null) tongue.ReleaseOverride(this);

        // 淡入
        if (fade != null)
        {
            fade.FadeIn();
            yield return new WaitForSeconds(fadeSeconds + 0.05f);
            fade.fadeTime = oldFadeTime;
        }

        done = true;
        transitioning = false;
        // 暫停中 GuideRunner 會忽略事件(第 3 步就收不到而卡住),等回到遊戲再發
        while (GamePauseMenu.IsPaused) yield return null;
        if (!string.IsNullOrEmpty(completeEvent))
        {
            Log($"發出引導事件 {completeEvent}");
            GuideEvents.Raise(completeEvent);
        }
    }

    void SetDisabledObjects()
    {
        if (disableOnTransition == null) return;
        foreach (var go in disableOnTransition) if (go != null) go.SetActive(false);
    }

    static bool HeadTracked()
    {
        if (OVRManager.instance != null && !OVRManager.isHmdPresent) return false;
        var rig = GuideRigUtil.FindRig();
        var head = rig != null ? rig.centerEyeAnchor : null;
        return head != null && head.localPosition.y > 0.5f;
    }

    void Log(string msg) { if (logEvents) Debug.Log("[AntGoal] " + msg, this); }
}
