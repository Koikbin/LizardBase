using UnityEngine;

// 這次執行中還沒校準過地面(例如跳過實驗室訓練)時,在引導的操作說明下面多顯示一行提醒;
// 收到 ground_calibrated(按右手 B 校準)就拿掉。不按也能玩。
public class GuideGroundReminder : MonoBehaviour
{
    [Tooltip("留空 = 找場景裡第一個 GuideRunner")]
    public GuideRunner runner;
    public string reminder = "一隻手放在要爬行的高度，另一隻手碰「校準地面」";

    bool showing;

    void Start()
    {
        if (runner == null) runner = FindFirstObjectByType<GuideRunner>();
        if (runner == null || GameProgress.GroundCalibrated) return;
        if (MissionHub.HideCalibration) return;   // 落地先選任務:開始關卡後由 MissionHub 接在進度下面顯示
        runner.SetExtraInstruction(reminder);
        showing = true;
        SpeakOnce();
    }

    // 提醒出現時念一次(2026-12-22:這句是字幕下面的補充說明,原本不會念)。MissionHub 把提醒接在關卡進度下面時也呼叫這個
    static bool spoken;
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics() { spoken = false; }

    public void SpeakOnce()
    {
        if (spoken || GameProgress.GroundCalibrated) return;
        var v = VoiceGuide.Active;
        if (v == null) return;
        spoken = v.SpeakText(reminder, "校準地面提醒", 10f);
    }

    void OnEnable() { GuideEvents.Raised += OnEvent; }
    void OnDisable() { GuideEvents.Raised -= OnEvent; }

    void OnEvent(string e)
    {
        if (e != "ground_calibrated" || !showing || runner == null) return;
        showing = false;
        if (runner.ExtraInstruction == reminder) runner.SetExtraInstruction(string.Empty);   // 已經換成關卡進度就不要清掉
    }
}
