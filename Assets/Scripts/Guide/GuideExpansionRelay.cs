using UnityEngine;

// 膨脹量測和 AI 引導之間的轉接(不改 ExpansionInput;ExpansionCalibration 只用新增的 ClosedRecorded / Failed 事件):
// - 引導進入第 Measure Step 步(從 1 算,實驗室是第 7 步「手肘合起」)的最後一頁時呼叫 ExpansionCalibration.Restart() 開始量測
//   (台詞用 || 分頁時,前面的說明頁不量測)
// - 手靜止 Still Seconds 秒自動確認(呼叫 ExpansionCalibration.Tick(距離, true),等於按一下右手扳機;右手扳機仍可用)
//     併攏:雙手距離要小於 Closed Max Distance 才確認
//     張開:距離要比併攏時多 minHandRange,手肘角度要比併攏時多 minElbowRange 才確認;
//           距離夠但手肘不夠 → 發 elbow_not_open,不確認(避免量測失敗)
// - 轉發事件:
//     併攏量完 → calib_closed_done     張開量完 → calib_open_done
//     量測中手移動太快 → calib_moving   手張開但手肘沒打開 → elbow_not_open(量測中和量完之後都會發)
//     每個階段開始後 Grace Seconds 秒內不發提示;之後還沒擺好姿勢(每 Not Posed Repeat 秒一次):
//       併攏階段:雙手太遠 → calib_hands_apart;手肘沒夾緊 → calib_elbows_open
//       張開階段:calib_not_posed(手張開但手肘不夠 → elbow_not_open)
//     併攏要「雙手距離 < Closed Max Distance」而且「手肘角度 < Closed Max Elbow Angle」才算擺好
// - 量完後把新的手肘校準同步給 ExpansionInput(它只在校準中/開場時同步,自動確認會跳過,量完就不能膨脹)
// - 擺對姿勢時:字幕操作說明顯示「Hold Text」,字幕下方進度條顯示靜止確認的倒數
// - 量完後玩家張開手時,每 2 秒在 Console 印一次膨脹狀態(查「量完卻沒有膨脹」用,Log Expansion State 可關)
// - 量測失敗(ExpansionCalibration.Failed)→ 把引導拉回第 Measure Step 步的最後一頁(不重看說明頁)
public class GuideExpansionRelay : MonoBehaviour
{
    [Header("參考(留空會自動找)")]
    public GuideRunner runner;
    public ExpansionInput expansion;

    [Header("引導步驟(從 1 算)")]
    [Tooltip("進入這一步時開始量測;量測失敗時拉回這一步。實驗室「手肘合起」是第 7 步")]
    [Min(1)] public int measureStep = 7;

    [Header("靜止自動確認")]
    public bool autoConfirm = true;
    [Tooltip("兩隻手把都低於這個速度(實際公尺/秒)才算靜止")]
    [Min(0.001f)] public float stillSpeedMeters = 0.06f;
    [Tooltip("要靜止幾秒才確認")]
    [Min(0.1f)] public float stillSeconds = 2f;
    [Tooltip("併攏時雙手距離要小於這個值(實際公尺)才確認")]
    public float closedMaxDistanceMeters = 0.3f;
    [Tooltip("併攏時手肘角度(上臂和身體的夾角)要小於這個值才算夾緊;手肘追蹤無效時不檢查")]
    public float closedMaxElbowAngle = 25f;

    [Header("用手時(手部追蹤比手把抖;拿手把時照上面的值)")]
    [Tooltip("用手時:兩隻手低於這個速度(實際公尺/秒)才算靜止")]
    [Min(0.001f)] public float stillSpeedMetersHands = 0.12f;
    [Tooltip("用手時:併攏的手肘角度上限(兩手較小的那個)。2026-12-12 Link 實測雙手併攏時常在 30~43°")]
    public float closedMaxElbowAngleHands = 30f;
    [Tooltip("用手時:姿勢跑掉或手在動要持續超過這麼久(秒)才重新計時;雙手碰在一起時追蹤偶爾跳一下不算")]
    [Min(0f)] public float handsGlitchTolerance = 0.25f;
    [Tooltip("用手時:單一幀手速超過這個值(實際公尺/秒)當成追蹤跳動,不算進速度")]
    [Min(0.1f)] public float handsGlitchSpeedMeters = 2f;

    [Header("雙手併攏但手肘沒併攏(calib_elbows_open)")]
    [Tooltip("併攏階段:雙手距離已經夠近、手肘角度卻超過上限,持續一下就發 calib_elbows_open(字幕「手肘也要併攏」)")]
    public bool elbowOnlyHint = true;
    [Tooltip("併攏階段開始後幾秒才提示(讓玩家先看字擺姿勢)")]
    [Min(0f)] public float elbowOnlyHintAfterSeconds = 2f;
    [Tooltip("雙手併攏、手肘張著要持續幾秒才提示")]
    [Min(0f)] public float elbowOnlyHintHoldSeconds = 0.8f;
    [Tooltip("還沒改正時,每隔幾秒再提示一次")]
    [Min(1f)] public float elbowOnlyHintRepeat = 5f;

    [Header("提示時機")]
    [Tooltip("每個階段(併攏 / 張開)開始後幾秒內不發 calib_moving / calib_not_posed,讓玩家有時間看字和擺姿勢")]
    [Min(0f)] public float graceSeconds = 4f;
    [Tooltip("超過 Grace Seconds 還沒擺好姿勢,每隔幾秒發一次 calib_not_posed")]
    [Min(1f)] public float notPosedRepeat = 6f;

    [Header("維持姿勢")]
    [Tooltip("擺對姿勢時顯示在操作說明的文字")]
    public string holdText = "請維持這個姿勢";
    [Tooltip("擺對姿勢時顯示進度條(靜止確認的倒數)")]
    public bool showProgress = true;

    [Header("除錯")]
    [Tooltip("量完後玩家張開手時,每 2 秒在 Console 印膨脹狀態")]
    public bool logExpansionState = true;

    [Header("手亂動提示(calib_moving)")]
    [Tooltip("量測中手把速度超過這個值(實際公尺/秒)算亂動")]
    [Min(0.01f)] public float movingSpeedMeters = 0.5f;
    [Tooltip("兩次 calib_moving 至少間隔幾秒")]
    public float movingCooldown = 4f;

    [Header("手肘沒打開提示(elbow_not_open)")]
    [Tooltip("量完後:雙手距離換算值(0~1)高於這個值")]
    [Range(0f, 1f)] public float handsOpenAbove = 0.8f;
    [Tooltip("量完後:手肘換算值(0~1)低於這個值")]
    [Range(0f, 1f)] public float elbowClosedBelow = 0.4f;
    [Tooltip("要維持幾秒才發")]
    public float elbowHoldSeconds = 0.5f;
    [Tooltip("兩次 elbow_not_open 至少間隔幾秒")]
    public float elbowCooldown = 4f;

    ExpansionCalibration calibration;
    bool wasOnMeasurePage;
    bool measuring;
    bool wasDone;
    bool closedRecorded;
    float closedDistance, closedAngle;
    bool closedAngleValid;

    Vector3 prevLeft, prevRight;
    bool hasPrev;
    float handSpeed;
    float stillTimer;
    float nextMovingAt, nextElbowAt;
    float elbowTimer;
    float phaseStartAt, nextNotPosedAt;
    bool showingHold;
    float nextStateLogAt;
    float notPosedTime, movingTime;   // 用手:姿勢跑掉 / 手在動 持續了多久
    float elbowOnlyTime, nextElbowOnlyHintAt;

    static bool UsingHands => HandInput.Instance != null && HandInput.Instance.UsingHands;

    void Awake()
    {
        if (runner == null) runner = GetComponent<GuideRunner>();
        if (runner == null) runner = FindFirstObjectByType<GuideRunner>();
        if (expansion == null) expansion = FindFirstObjectByType<ExpansionInput>();
    }

    void OnDisable()
    {
        Unhook();
        // 暫停選單會關掉這個元件;進度條和「維持姿勢」先收起來,回來後重新計時
        if (showingHold) ShowHold(false, 0f);
        stillTimer = 0f;
    }

    void Hook()
    {
        if (calibration != null || expansion == null) return;
        calibration = expansion.GetComponent<ExpansionCalibration>();   // ExpansionInput.Start 才會加上
        if (calibration == null) return;
        calibration.ClosedRecorded += OnClosedRecorded;
        calibration.Failed += OnFailed;
    }

    void Unhook()
    {
        if (calibration == null) return;
        calibration.ClosedRecorded -= OnClosedRecorded;
        calibration.Failed -= OnFailed;
        calibration = null;
    }

    void Update()
    {
        if (expansion == null) return;
        Hook();
        UpdateHandSpeed();

        // 進入量測步驟的最後一頁 → 開始量測
        if (runner != null)
        {
            bool onMeasurePage = runner.IsRunning && runner.StepIndex + 1 == measureStep && runner.IsLastPage;
            if (onMeasurePage && !wasOnMeasurePage) BeginMeasure();
            wasOnMeasurePage = onMeasurePage;
        }

        bool done = ExpansionCalibration.IsDone;
        if (measuring && done && !wasDone)
        {
            measuring = false;
            ShowHold(false, 0f);
            SyncExpansionCalibration();
            Debug.Log($"[Guide] 膨脹量測完成:距離 {ExpansionCalibration.MinD:F2}→{ExpansionCalibration.MaxD:F2} m,手肘 {ExpansionCalibration.MinA:F0}→{ExpansionCalibration.MaxA:F0}°");
            GuideEvents.Raise("calib_open_done");
        }
        wasDone = done;

        if (measuring && !done) UpdateMeasuring();
        else { UpdateElbowHint(); LogExpansionState(); }
    }

    void BeginMeasure()
    {
        if (calibration == null) { Debug.LogWarning("[Guide] 找不到 ExpansionCalibration,無法開始量測。", this); return; }
        calibration.Restart();
        measuring = true;
        wasDone = false;
        closedRecorded = false;
        stillTimer = 0f;
        StartPhase();
        Debug.Log("[Guide] 開始膨脹量測(雙手併攏,靜止 " + stillSeconds.ToString("F1") + " 秒確認)");
    }

    void UpdateHandSpeed()
    {
        if (expansion.leftHand == null || expansion.rightHand == null) return;
        Vector3 l = expansion.leftHand.localPosition, r = expansion.rightHand.localPosition;   // TrackingSpace 本地 = 實際公尺
        float dt = Time.deltaTime;
        if (hasPrev && dt > 0f)
        {
            float v = Mathf.Max((l - prevLeft).magnitude, (r - prevRight).magnitude) / dt;
            // 用手:單幀跳很遠是追蹤跳動(雙手碰在一起時常見),不算
            if (!(UsingHands && v > handsGlitchSpeedMeters))
                handSpeed = Mathf.Lerp(handSpeed, v, 1f - Mathf.Exp(-15f * dt));
        }
        prevLeft = l; prevRight = r; hasPrev = true;
    }

    void StartPhase()
    {
        phaseStartAt = Time.time;
        nextNotPosedAt = Time.time + graceSeconds;
        nextMovingAt = Mathf.Max(nextMovingAt, Time.time + graceSeconds);
        elbowOnlyTime = 0f;
        ShowHold(false, 0f);
    }

    void UpdateMeasuring()
    {
        bool inGrace = Time.time - phaseStartAt < graceSeconds;

        if (!inGrace && handSpeed > movingSpeedMeters && Time.time >= nextMovingAt)
        {
            nextMovingAt = Time.time + movingCooldown;
            GuideEvents.Raise("calib_moving");
        }

        if (calibration == null) return;

        // 這一階段要的姿勢擺好了沒
        bool hands = UsingHands;
        float d = expansion.distance;
        bool posed;
        string notPosedEvent = "calib_not_posed";
        if (!closedRecorded)
        {
            bool handsOk = d <= closedMaxDistanceMeters;
            float maxElbow = hands ? closedMaxElbowAngleHands : closedMaxElbowAngle;
            bool elbowsOk = !expansion.ElbowReady || expansion.elbow.Angle <= maxElbow;
            posed = handsOk && elbowsOk;
            notPosedEvent = !handsOk ? "calib_hands_apart" : "calib_elbows_open";

            // 雙手已經併攏、手肘還張著 → 直接提示「手肘也要併攏」(不等 Grace / Not Posed Repeat;原本的提示被手動、追蹤跳動一直往後延)
            elbowOnlyTime = handsOk && !elbowsOk ? elbowOnlyTime + Time.deltaTime : 0f;
            if (elbowOnlyHint && Time.time - phaseStartAt >= elbowOnlyHintAfterSeconds &&
                elbowOnlyTime >= elbowOnlyHintHoldSeconds && Time.time >= nextElbowOnlyHintAt)
            {
                nextElbowOnlyHintAt = Time.time + elbowOnlyHintRepeat;
                Debug.Log($"[Guide] 量測:雙手併攏了但手肘張著(手肘 {expansion.elbow.Angle:F0}° 上限 {maxElbow:F0}°)");
                GuideEvents.Raise("calib_elbows_open");
            }
        }
        else
        {
            posed = d - closedDistance >= calibration.minHandRange;
            if (posed && expansion.Required && expansion.ElbowReady && closedAngleValid &&
                expansion.elbow.Angle - closedAngle < expansion.minElbowRange)
            {
                posed = false;
                if (!inGrace) RaiseElbowNotOpen("量測:手張開但手肘角度不夠");
            }
        }

        // 用手:姿勢跑掉、手在動要持續 handsGlitchTolerance 秒才算(追蹤跳一下不重新計時)
        float stillLimit = hands ? stillSpeedMetersHands : stillSpeedMeters;
        bool rawPosed = posed;
        if (hands)
        {
            notPosedTime = posed ? 0f : notPosedTime + Time.deltaTime;
            movingTime = handSpeed < stillLimit ? 0f : movingTime + Time.deltaTime;
            if (!posed && stillTimer > 0f && notPosedTime < handsGlitchTolerance) posed = true;
        }

        if (!posed)
        {
            stillTimer = 0f;
            ShowHold(false, 0f);
            if (!inGrace && Time.time >= nextNotPosedAt)
            {
                nextNotPosedAt = Time.time + notPosedRepeat;
                GuideEvents.Raise(notPosedEvent);
            }
            return;
        }

        // 姿勢對了:靜止才累積,動了就從頭算
        nextNotPosedAt = Time.time + notPosedRepeat;
        bool still = hands ? movingTime < handsGlitchTolerance : handSpeed < stillLimit;
        stillTimer = still ? stillTimer + Time.deltaTime : 0f;
        ShowHold(true, stillTimer / stillSeconds);

        if (!autoConfirm || stillTimer < stillSeconds) return;
        if (!rawPosed) return;   // 用手:時間到了但這一幀剛好追蹤跳動,等下一幀正常的值再確認(不要存到跳掉的距離)
        stillTimer = 0f;
        ShowHold(false, 0f);
        calibration.Tick(d, true);
    }

    // ExpansionInput 只在「校準中」和開場時把手肘校準抄到自己的欄位;
    // 自動確認是在這裡呼叫 Tick,它下一幀看到已完成就不再抄,elbowCalibrated 會停在 false(手肘值 0 → 不膨脹)
    void SyncExpansionCalibration()
    {
        expansion.elbowCalibrated = ExpansionCalibration.IsDone && ExpansionCalibration.HasElbow;
        expansion.minA = ExpansionCalibration.MinA;
        expansion.maxA = ExpansionCalibration.MaxA;
    }

    void ShowHold(bool on, float progress)
    {
        if (runner == null) return;
        if (on != showingHold)
        {
            showingHold = on;
            runner.SetExtraInstruction(on ? holdText : string.Empty);
        }
        runner.SetProgress(on && showProgress ? Mathf.Clamp01(progress) : -1f);
    }

    void LogExpansionState()
    {
        if (!logExpansionState || !ExpansionCalibration.IsDone || Time.time < nextStateLogAt) return;
        if (expansion.distance < ExpansionCalibration.MinD + 0.15f) return;   // 沒在張開手
        nextStateLogAt = Time.time + 2f;
        Debug.Log($"[Guide] 膨脹狀態:enabled {expansion.isActiveAndEnabled}  距離 {expansion.distance:F2}({ExpansionCalibration.MinD:F2}→{ExpansionCalibration.MaxD:F2})= {expansion.distanceT:F2}  " +
                  $"手肘 {(expansion.ElbowReady ? expansion.elbow.Angle.ToString("F0") + "°" : "無效")}({ExpansionCalibration.MinA:F0}→{ExpansionCalibration.MaxA:F0},已校準 {expansion.elbowCalibrated})= {expansion.elbowT:F2}  " +
                  $"手勢 {expansion.gestureT:F2}  靜止 {expansion.isStill}(頭速 {expansion.headSpeed:F2})  衰退 {expansion.useDecay}/{expansion.charge}  縮放 x{expansion.scale:F2}  " +
                  $"用預設值 {ExpansionCalibration.UsingDefaults}");
    }

    void UpdateElbowHint()
    {
        if (!ExpansionCalibration.IsDone || !expansion.ElbowReady || !expansion.elbowCalibrated) { elbowTimer = 0f; return; }
        bool bad = expansion.distanceT >= handsOpenAbove && expansion.elbowT < elbowClosedBelow;
        elbowTimer = bad ? elbowTimer + Time.deltaTime : 0f;
        if (elbowTimer >= elbowHoldSeconds) { elbowTimer = 0f; RaiseElbowNotOpen("手張開但手肘沒打開"); }
    }

    void RaiseElbowNotOpen(string why)
    {
        if (Time.time < nextElbowAt) return;
        nextElbowAt = Time.time + elbowCooldown;
        Debug.Log("[Guide] " + why);
        GuideEvents.Raise("elbow_not_open");
    }

    void OnClosedRecorded()
    {
        closedRecorded = true;
        closedDistance = expansion.distance;
        closedAngleValid = expansion.ElbowReady;
        closedAngle = closedAngleValid ? expansion.elbow.Angle : 0f;
        Debug.Log($"[Guide] 併攏量完:距離 {closedDistance:F2} m" + (closedAngleValid ? $",手肘 {closedAngle:F0}°" : ""));
        StartPhase();   // 張開階段重新給 Grace Seconds
        GuideEvents.Raise("calib_closed_done");
    }

    void OnFailed(string reason)
    {
        Debug.Log($"[Guide] 膨脹量測失敗({reason}),拉回第 {measureStep} 步重新量");
        closedRecorded = false;
        ShowHold(false, 0f);
        if (reason == "raise_elbows") RaiseElbowNotOpen("量測失敗:手肘不夠");
        if (runner != null && runner.IsRunning)
        {
            runner.JumpTo(measureStep - 1, toLastPage: true);
            wasOnMeasurePage = true;   // 已經在這裡開始量測,Update 不要再開始一次
        }
        BeginMeasure();
    }
}
