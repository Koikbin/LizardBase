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
        runner.SetExtraInstruction(reminder);
        showing = true;
    }

    void OnEnable() { GuideEvents.Raised += OnEvent; }
    void OnDisable() { GuideEvents.Raised -= OnEvent; }

    void OnEvent(string e)
    {
        if (e != "ground_calibrated" || !showing || runner == null) return;
        showing = false;
        runner.SetExtraInstruction(string.Empty);
    }
}
