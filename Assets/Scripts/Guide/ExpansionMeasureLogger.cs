using UnityEngine;

// 診斷用(只印 log,畫面上看不到):膨脹量測那一步,每 0.5 秒印一次量測判斷要用到的值,
// 用來查「量測時沒偵測到手臂、沒有進度條」。掛在實驗室任一物件上;不需要時取消勾選或刪掉。
// 印的值和 GuideExpansionRelay.UpdateMeasuring 的判斷一樣:
//   併攏:雙手距離 <= closedMax 而且(手肘無效 或 手肘角度 <= closedMaxElbow)
//   張開:距離比併攏時多 minHandRange,手肘有效時角度也要多 minElbowRange
public class ExpansionMeasureLogger : MonoBehaviour
{
    [Tooltip("留空會自動找")]
    public GuideRunner runner;
    [Tooltip("留空會自動找")]
    public ExpansionInput expansion;
    [Tooltip("留空會自動找")]
    public GuideExpansionRelay relay;
    [Tooltip("只在這一步(從 1 算)印。0 = 一直印")]
    public int onlyStep = 7;
    public float interval = 0.5f;

    float next;

    void Update()
    {
        if (Time.unscaledTime < next) return;
        next = Time.unscaledTime + interval;
        if (runner == null) runner = FindFirstObjectByType<GuideRunner>();
        if (expansion == null) expansion = FindFirstObjectByType<ExpansionInput>();
        if (relay == null) relay = FindFirstObjectByType<GuideExpansionRelay>();
        if (expansion == null) { Debug.Log("[量測診斷] 找不到 ExpansionInput"); return; }

        int step = runner != null ? runner.StepIndex + 1 : -1;
        if (onlyStep > 0 && step != onlyStep) return;

        var e = expansion.elbow;
        string elbow = e == null ? "ElbowTracker=null"
            : $"權限 {e.permissionGranted} 啟動 {e.started} 有資料 {e.hasData} 關節 {e.jointsValid} 信心 {e.confidence:F2} 校準 {e.calibration} 同時模式 {e.simultaneousOn} 有效 {e.isValid} 左 {e.leftAngle:F0}° 右 {e.rightAngle:F0}°";
        string thresholds = relay != null
            ? $"併攏上限 {relay.closedMaxDistanceMeters:F2}m/{relay.closedMaxElbowAngle:F0}°"
            : "relay=null";
        Debug.Log($"[量測診斷] 第 {step} 步 第 {(runner != null ? runner.PageIndex + 1 : -1)} 頁 最後頁 {(runner != null && runner.IsLastPage)}"
            + $" | 量完 {ExpansionCalibration.IsDone} 校準中 {expansion.IsCalibrating} 元件開 {expansion.isActiveAndEnabled} relay開 {(relay != null && relay.isActiveAndEnabled)}"
            + $" | 雙手距離 {expansion.distance:F2}m {thresholds} | 用手肘 {expansion.useElbow} 需要手肘 {expansion.Required} ElbowReady {expansion.ElbowReady}"
            + $" | {elbow}"
            + $" | 左手 {(expansion.leftHand != null ? expansion.leftHand.localPosition.ToString("F2") : "null")} 右手 {(expansion.rightHand != null ? expansion.rightHand.localPosition.ToString("F2") : "null")}");
    }
}
