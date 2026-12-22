using UnityEngine;

// 地面校準按鈕(伸手碰,取代右手 B;右手 B 照樣可用)。
// 玩家一隻手放在自己要爬行的高度,另一隻手碰按鈕 → LizardLocomotion.CalibrateGroundAtHands()
// (取兩隻手中比較低的那隻當地面,坐著、站著都可以)→ 發出 ground_calibrated(GuideGroundCalibrationRelay)。
//
// 什麼時候顯示:
//   During Calibration Step:引導目前的步驟在等 ground_calibrated 時(實驗室「地面校準」那一步)
//   Until Calibrated:這次執行中還沒校準過地面時(場景 1 跳過實驗室的人),校準完就收起來
// 按鈕在執行時建立(GuidePokeButton,身體前方),外觀、位置用下面的欄位。暫停選單打開時不動它(選單會自己藏、自己恢復)。
public class GroundCalibrationButton : MonoBehaviour
{
    public enum ShowMode { DuringCalibrationStep, UntilCalibrated }

    [Header("參考(留空會自動找)")]
    public LizardLocomotion locomotion;
    public GuideRunner runner;

    [Header("顯示")]
    public ShowMode showMode = ShowMode.DuringCalibrationStep;
    [Tooltip("引導步驟在等這個事件時顯示(During Calibration Step)")]
    public string calibratedEvent = "ground_calibrated";
    [Tooltip("引導台詞出現後幾秒才顯示")]
    [Min(0f)] public float appearDelay = 1f;
    [Tooltip("2026-12-22:等語音(台詞、操作說明)都講完、安靜這麼多秒才顯示,避免還在聽台詞時伸手誤觸。出現後就不再收起來。0 = 不等語音")]
    [Min(0f)] public float waitVoiceQuietSeconds = 0.6f;
    [Tooltip("等語音最多等幾秒(語音卡住時還是會出現)")]
    [Min(0f)] public float waitVoiceMaxSeconds = 25f;

    [Header("按鈕")]
    public string label = "校準地面";
    [Tooltip("按鈕發出的事件名稱(只有這個元件在聽)")]
    public string pressEvent = "ground_calibrate_press";
    [Tooltip("往前幾公尺、比眼睛低幾公尺、左右偏移(正數往右),實際公尺")]
    public float forwardMeters = 0.4f;
    public float belowEyeMeters = 0.3f;
    public float sideMeters = 0f;
    public Vector2 sizeMeters = new Vector2(0.16f, 0.07f);
    [Tooltip("除錯:按鈕顯示時每隔幾秒記錄左右手追蹤狀態與指尖距離。0 = 不記錄")]
    [Min(0f)] public float logHandsEverySeconds = 0f;

    GuidePokeButton button;
    float stepSeenAt = -1f;
    int lastStep = -2;
    float quietSince = -1f;
    bool shownThisStep;

    void OnEnable() { GuideEvents.Raised += OnEvent; }
    void OnDisable() { GuideEvents.Raised -= OnEvent; }

    void Start()
    {
        if (locomotion == null) locomotion = FindFirstObjectByType<LizardLocomotion>();
        if (runner == null) runner = FindFirstObjectByType<GuideRunner>();
        var go = new GameObject("地面校準按鈕");
        go.SetActive(false);   // 先設好欄位,啟用時 GuidePokeButton.Awake 才建外觀
        go.transform.SetParent(transform, false);
        button = go.AddComponent<GuidePokeButton>();
        button.eventName = pressEvent;
        button.runner = null;
        button.appearDelay = 0f;
        button.label = label;
        button.placement = GuidePokeButton.Placement.BodyRelative;
        button.forwardMeters = forwardMeters;
        button.belowEyeMeters = belowEyeMeters;
        button.sideMeters = sideMeters;
        button.sizeMeters = sizeMeters;
        button.logHandsEverySeconds = logHandsEverySeconds;
        if (locomotion != null) button.bodyReference = locomotion.transform;
    }

    void Update()
    {
        if (button == null || GamePauseMenu.IsPaused) return;
        bool want = ShouldShow();
        if (button.gameObject.activeSelf != want) button.gameObject.SetActive(want);
    }

    bool ShouldShow()
    {
        if (showMode == ShowMode.UntilCalibrated) return !GameProgress.GroundCalibrated && !MissionHub.HideCalibration;
        if (runner == null || !runner.IsRunning || runner.IsShowingCompleteLine) return false;
        var step = runner.CurrentStep;
        if (step == null || !step.IsCompleteEvent(calibratedEvent)) { lastStep = -2; return false; }
        if (runner.StepIndex != lastStep) { lastStep = runner.StepIndex; stepSeenAt = Time.time; quietSince = -1f; shownThisStep = false; }
        if (shownThisStep) return true;
        if (Time.time < stepSeenAt + appearDelay) return false;
        if (waitVoiceQuietSeconds > 0f && Time.time < stepSeenAt + waitVoiceMaxSeconds)
        {
            // 主台詞講完到操作說明開始之間只差一幀,所以要連續安靜一小段時間才算講完
            if (VoiceGuide.AnyVoicePlaying()) { quietSince = -1f; return false; }
            if (quietSince < 0f) quietSince = Time.time;
            if (Time.time < quietSince + waitVoiceQuietSeconds) return false;
        }
        shownThisStep = true;
        return true;
    }

    void OnEvent(string e)
    {
        if (e != pressEvent) return;
        if (locomotion == null) locomotion = FindFirstObjectByType<LizardLocomotion>();
        if (locomotion == null) { Debug.LogWarning("[Guide] 地面校準按鈕:找不到 LizardLocomotion", this); return; }
        locomotion.CalibrateGroundAtHands();
    }
}
