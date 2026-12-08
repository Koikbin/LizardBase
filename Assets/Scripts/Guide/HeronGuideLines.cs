using System.Collections.Generic;
using TMPro;
using UnityEngine;

/// 天敵相關的 AI 台詞,每句只說一次(每次載入場景算一次)。
///   0. 天敵開著、玩家第一次在天敵觸發區域裡(跟 HeronThreat 用同一個區域)
///   1. 天敵開始走向玩家(HeronThreat 從待命變成接近)
///   2. 天敵進入 Near Distance 公尺內(水平距離)
///   3. 天敵停下準備攻擊(HeronThreat 變成攻擊狀態,第一口咬下前)
///   4. 天敵身上螞蟻黏滿(AntHitVolume.StunStarted)
/// 台詞用自己的 GuideRunner + GuideSubtitle 顯示(跟主引導分開),顯示 Line Seconds 秒後自己消失,沒有「繼續」按鈕。
/// 上一句還在顯示時,下一句排隊等它講完。
public class HeronGuideLines : MonoBehaviour
{
    [Header("連結(留空 = 自動找)")]
    public HeronThreat heron;
    public AntHitVolume hitVolume;
    [Tooltip("顯示台詞用的 GuideRunner(它的 Script 欄位會在執行時被換成這裡的台詞)")]
    public GuideRunner runner;
    [Tooltip("台詞字型(預先載入字元用)。留空時在編輯器會自動填 Assets/Fonts/NotoSansTC SDF.asset")]
    public TMP_FontAsset font;

    [Header("台詞")]
    [Tooltip("天敵開著、玩家第一次在天敵觸發區域裡時說")]
    [TextArea(1, 3)] public string zoneLine = "天敵正在逼近\n趕快跑";
    [TextArea(1, 3)] public string approachLine = "糟糕！有不明生物靠近\n我們最好離遠一點";
    [TextArea(1, 3)] public string nearLine = "我們逃不掉了\n可以嘗試噴射殘骸拖慢他的速度";
    [TextArea(1, 3)] public string attackLine = "膨脹自己的身體防禦！";
    [TextArea(1, 3)] public string stunLine = "不明生物因為殘骸毒素發作\n暫時無法攻擊\n趁現在趕快離開";
    [Tooltip("說話者(空的 = 不顯示,跟實驗室一樣)")]
    public string speaker = "";

    [Header("時間與距離")]
    [Tooltip("天敵進入這個水平距離(公尺,世界座標)內說第 2 句。玩家縮小 0.25 倍,5 公尺 ≈ 蜥蜴感覺的 20 公尺")]
    [Min(0f)] public float nearDistance = 5f;
    [Tooltip("每句顯示幾秒")]
    [Min(0.5f)] public float lineSeconds = 5f;

    const string FontPath = "Assets/Fonts/NotoSansTC SDF.asset";

    bool saidZone, saidApproach, saidNear, saidAttack, saidStun;
    StageManager stages;
    HeronThreat.State lastState = HeronThreat.State.Hidden;
    readonly Queue<string> queue = new Queue<string>();
    readonly List<GuideScript> created = new List<GuideScript>();

    void Reset()
    {
#if UNITY_EDITOR
        if (font == null) font = UnityEditor.AssetDatabase.LoadAssetAtPath<TMP_FontAsset>(FontPath);
#endif
    }

    void Awake()
    {
#if UNITY_EDITOR
        if (font == null) font = UnityEditor.AssetDatabase.LoadAssetAtPath<TMP_FontAsset>(FontPath);
#endif
        if (heron == null) heron = FindFirstObjectByType<HeronThreat>();
        if (hitVolume == null && heron != null) hitVolume = heron.GetComponent<AntHitVolume>();
        if (runner == null) runner = GetComponent<GuideRunner>();
    }

    void OnEnable()
    {
        if (hitVolume != null) hitVolume.StunStarted += OnStun;
    }

    void OnDisable()
    {
        if (hitVolume != null) hitVolume.StunStarted -= OnStun;
    }

    void OnDestroy()
    {
        foreach (var s in created) if (s != null) Destroy(s);
    }

    void Start()
    {
        if (heron == null) Debug.LogWarning("[HeronLines] 找不到 HeronThreat,天敵台詞不會出現。", this);
        if (runner == null) Debug.LogWarning("[HeronLines] 沒有 GuideRunner,天敵台詞不會出現。", this);
        if (font != null) font.TryAddCharacters(speaker + zoneLine + approachLine + nearLine + attackLine + stunLine, out _);
        if (heron != null) lastState = heron.CurrentState;
    }

    void Update()
    {
        if (heron != null && heron.heronEnabled)
        {
            var state = heron.CurrentState;
            if (!saidZone && PlayerInHeronZone()) Say(ref saidZone, zoneLine, "玩家在天敵區域裡");
            if (!saidApproach && state == HeronThreat.State.Approach && lastState == HeronThreat.State.Hidden)
                Say(ref saidApproach, approachLine, "天敵開始靠近");

            if (!saidNear && (state == HeronThreat.State.Approach || state == HeronThreat.State.Attack) && heron.player != null)
            {
                Vector3 d = heron.transform.position - heron.player.position;
                d.y = 0f;
                if (d.magnitude <= nearDistance) Say(ref saidNear, nearLine, $"天敵進入 {nearDistance:F1} 公尺");
            }

            if (!saidAttack && state == HeronThreat.State.Attack && lastState != HeronThreat.State.Attack)
                Say(ref saidAttack, attackLine, "天敵準備攻擊");

            lastState = state;
        }

        // 上一句講完了 → 講下一句
        if (queue.Count > 0 && runner != null && !runner.IsRunning) PlayLine(queue.Dequeue());
    }

    // 跟 HeronThreat 一樣的區域:StageManager 的天敵區域邊界,沒標就用廢棄實驗室邊界;都沒有 = 不限制
    bool PlayerInHeronZone()
    {
        if (heron.player == null) return false;
        if (!heron.requireZone) return true;
        if (stages == null) stages = heron.stages != null ? heron.stages : FindFirstObjectByType<StageManager>();
        if (stages == null) return true;
        ForestBoundary zone = stages.predatorBoundary;
        if (zone == null || zone.polygon == null || zone.polygon.Length < 3) zone = stages.labBoundary;
        if (zone == null || zone.polygon == null || zone.polygon.Length < 3) return true;
        return zone.Contains(heron.player.position);
    }

    void OnStun()
    {
        Say(ref saidStun, stunLine, "天敵黏滿螞蟻");
    }

    void Say(ref bool said, string line, string why)
    {
        if (said) return;
        said = true;
        if (string.IsNullOrWhiteSpace(line)) return;
        Debug.Log($"[HeronLines] {why}:{line}", this);
        queue.Enqueue(line);
        if (runner != null && !runner.IsRunning) PlayLine(queue.Dequeue());
    }

    void PlayLine(string line)
    {
        if (runner == null) return;
        var script = ScriptableObject.CreateInstance<GuideScript>();
        script.name = "天敵台詞(執行時產生)";
        script.defaultSpeaker = speaker;
        script.steps.Add(new GuideStep
        {
            note = "天敵台詞",
            line = line,
            allowContinue = false,
            autoAdvanceSeconds = lineSeconds,
        });
        created.Add(script);
        runner.script = script;
        runner.startStepNumber = 1;
        runner.Play();
    }
}
