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

    void Awake()
    {
        if (runner == null) runner = GetComponent<GuideRunner>();
        if (runner == null) runner = FindFirstObjectByType<GuideRunner>();
        if (expansion == null) expansion = FindFirstObjectByType<ExpansionInput>();
    }

    void OnDisable() { Unhook(); }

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
            Debug.Log($"[Guide] 膨脹量測完成:距離 {ExpansionCalibration.MinD:F2}→{ExpansionCalibration.MaxD:F2} m,手肘 {ExpansionCalibration.MinA:F0}→{ExpansionCalibration.MaxA:F0}°");
            GuideEvents.Raise("calib_open_done");
        }
        wasDone = done;

        if (measuring && !done) UpdateMeasuring();
        else UpdateElbowHint();
    }

    void BeginMeasure()
    {
        if (calibration == null) { Debug.LogWarning("[Guide] 找不到 ExpansionCalibration,無法開始量測。", this); return; }
        calibration.Restart();
        measuring = true;
        wasDone = false;
        closedRecorded = false;
        stillTimer = 0f;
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
            handSpeed = Mathf.Lerp(handSpeed, v, 1f - Mathf.Exp(-15f * dt));
        }
        prevLeft = l; prevRight = r; hasPrev = true;
    }

    void UpdateMeasuring()
    {
        if (handSpeed > movingSpeedMeters && Time.time >= nextMovingAt)
        {
            nextMovingAt = Time.time + movingCooldown;
            GuideEvents.Raise("calib_moving");
        }

        if (!autoConfirm || calibration == null) return;
        stillTimer = handSpeed < stillSpeedMeters ? stillTimer + Time.deltaTime : 0f;
        if (stillTimer < stillSeconds) return;
        stillTimer = 0f;

        float d = expansion.distance;
        if (!closedRecorded)
        {
            if (d > closedMaxDistanceMeters) return;   // 還沒併攏
            calibration.Tick(d, true);
            return;
        }

        if (d - closedDistance < calibration.minHandRange) return;   // 還沒張開
        if (expansion.Required && expansion.ElbowReady && closedAngleValid &&
            expansion.elbow.Angle - closedAngle < expansion.minElbowRange)
        {
            RaiseElbowNotOpen("量測:手張開但手肘角度不夠");
            return;
        }
        calibration.Tick(d, true);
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
        GuideEvents.Raise("calib_closed_done");
    }

    void OnFailed(string reason)
    {
        Debug.Log($"[Guide] 膨脹量測失敗({reason}),拉回第 {measureStep} 步重新量");
        closedRecorded = false;
        if (reason == "raise_elbows") RaiseElbowNotOpen("量測失敗:手肘不夠");
        if (runner != null && runner.IsRunning)
        {
            runner.JumpTo(measureStep - 1, toLastPage: true);
            wasOnMeasurePage = true;   // 已經在這裡開始量測,Update 不要再開始一次
        }
        BeginMeasure();
    }
}
