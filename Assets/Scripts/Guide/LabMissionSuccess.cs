using UnityEngine;

// 實驗室(訓練基地):三個任務都完成、從場景1 回報太空艙回來時(MissionHub.MissionComplete),
// 不跑開場教學,改成播「任務成功」的台詞,播完停在實驗室(不再換場景)。
// 一般進實驗室(新遊戲)時清掉上一輪的任務進度。
[DefaultExecutionOrder(-500)]   // 在 GuideRunner.Start 之前換好台詞
public class LabMissionSuccess : MonoBehaviour
{
    public GuideRunner runner;
    [Tooltip("任務成功時關掉的物件(例如開場用的按鈕、面板)")]
    public GameObject[] hideOnSuccess;
    [Tooltip("用 || 分頁")]
    [TextArea(2, 8)]
    public string successLine = "任務成功！||你蒐集了足夠的水和螞蟻\n探查了地下洞穴\n也拿回了人類遺失的 USB||人類的希望　靠你延續下去了";
    [Tooltip("每頁顯示幾秒(也可以按繼續)")]
    public float pageSeconds = 0f;
    [Tooltip("恭喜完(台詞播完)後跳出遊戲結束選單:再玩一次 / 離開遊戲")]
    public bool endMenuAfterSuccess = true;
    public string endMenuTitle = "任務成功！";
    [Tooltip("台詞播完後等幾秒才跳出選單")]
    [Min(0f)] public float endMenuDelay = 1f;

    public static bool ShowingSuccess { get; private set; }

    GuideScript created;

    void Awake()
    {
        ShowingSuccess = MissionHub.MissionComplete;
        MissionHub.ResetMission();   // 不管是哪一種,下一輪都從頭開始
        if (!ShowingSuccess || runner == null) return;

        Debug.Log("[LabMissionSuccess] 任務完成回到實驗室,顯示任務成功");
        created = ScriptableObject.CreateInstance<GuideScript>();
        created.name = "任務成功(執行時產生)";
        created.defaultSpeaker = runner.script != null ? runner.script.defaultSpeaker : "";
        created.speakerSeparator = runner.script != null ? runner.script.speakerSeparator : "：";
        created.steps.Add(new GuideStep { note = "任務成功", line = successLine, allowContinue = true, autoAdvanceSeconds = pageSeconds });
        runner.script = created;
        runner.startStepNumber = 1;

        var transition = runner.GetComponent<GuideSceneTransition>();
        if (transition != null) transition.enabled = false;   // 播完不再去場景1
        if (hideOnSuccess != null) foreach (var go in hideOnSuccess) if (go != null) go.SetActive(false);
        // 2026-12-23 使用者:回到實驗室說成功之後不要再出現螞蟻
        foreach (var c in FindObjectsByType<LabAntConveyor>(FindObjectsInactive.Include, FindObjectsSortMode.None)) c.gameObject.SetActive(false);
        foreach (var a in FindObjectsByType<AntWander>(FindObjectsInactive.Include, FindObjectsSortMode.None)) a.gameObject.SetActive(false);
    }

    float endMenuAt = -1f;
    bool endMenuShown;

    void Update()
    {
        if (!ShowingSuccess || !endMenuAfterSuccess || endMenuShown || runner == null) return;
        if (!runner.IsFinished) { endMenuAt = -1f; return; }
        if (endMenuAt < 0f) { endMenuAt = Time.unscaledTime + endMenuDelay; return; }
        if (Time.unscaledTime < endMenuAt) return;
        var menu = FindFirstObjectByType<GamePauseMenu>();
        if (menu == null) return;
        endMenuShown = true;
        Debug.Log("[LabMissionSuccess] 恭喜完 → 遊戲結束選單");
        menu.OpenEnding(endMenuTitle);
    }

    void OnDestroy()
    {
        if (created != null) Destroy(created);
    }
}
