using System.Collections;
using System.Collections.Generic;
using TMPro;
using UnityEngine;

// 回到太空船 → 任務結束:
//   1. 吃掉硬碟(Required Event)之後,玩家走進 Ship Zone
//   2. 停止沼澤活力、天敵,鎖住移動和舌頭,字幕說 Complete Line
//   3. 講完 → 畫面淡出到黑(頭上的 OVRScreenFade)
//   4. 全黑後:攝影機只畫 End Layer(背景純黑,世界、手、其他字幕都不畫),中間慢慢出現 End Text
// 之後停在黑畫面,不換場景。
public class MissionEndSequence : MonoBehaviour
{
    [Header("觸發")]
    [Tooltip("太空船範圍。角蜥(Player 的位置 = 腳底)走進來 = 回到太空船")]
    public GameZone shipZone;
    [Tooltip("收到這個引導事件之後才會觸發(吃掉硬碟)。空的 = 一開始就可以")]
    public string requiredEvent = "drive_eaten";
    [Tooltip("觸發時發出的引導事件")]
    public string completeEvent = "mission_complete";

    [Header("連結(留空 = 自動找)")]
    public Transform player;
    public LizardLocomotion locomotion;
    public DebugStickTurn stickTurn;
    public TongueTrigger tongue;
    public SwampVitality swamp;
    public HeronThreat heron;
    [Tooltip("顯示 Complete Line 的 GuideRunner")]
    public GuideRunner lineRunner;
    [Tooltip("觸發時要先停掉的引導(主引導、天敵台詞),避免字幕重疊")]
    public GuideRunner[] stopRunners;
    [Tooltip("字型。留空時在編輯器會自動填 Assets/Fonts/NotoSansTC SDF.asset")]
    public TMP_FontAsset font;

    [Header("台詞")]
    [TextArea(1, 3)] public string completeLine = "你成功完成任務\n準備返航";
    [Min(0.5f)] public float lineSeconds = 4f;

    [Header("黑幕")]
    [TextArea(1, 3)] public string endText = "外星任務結束";
    [Tooltip("全黑後攝影機只畫這一層(要是場景裡沒有物件在用的圖層)")]
    [Range(0, 31)] public int endLayer = 31;
    [Tooltip("淡出完成後再等幾秒才出現文字")]
    [Min(0f)] public float blackHoldSeconds = 0.8f;
    [Tooltip("文字淡入幾秒")]
    [Min(0.01f)] public float textFadeSeconds = 1.5f;
    [Tooltip("文字離眼睛多遠(真實公尺)")]
    public float textDistanceMeters = 1.5f;
    [Tooltip("文字高度(真實公尺)")]
    public float textHeightMeters = 0.16f;
    public Color textColor = Color.white;

    [Header("除錯")]
    public bool logEvents = true;

    public bool Finished => finished;

    const string FontPath = "Assets/Fonts/NotoSansTC SDF.asset";
    bool armed, finished;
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
        if (locomotion == null) locomotion = FindFirstObjectByType<LizardLocomotion>();
        if (player == null && locomotion != null) player = locomotion.transform;
        if (stickTurn == null && player != null) stickTurn = player.GetComponent<DebugStickTurn>();
        if (tongue == null) tongue = FindFirstObjectByType<TongueTrigger>();
        if (swamp == null) swamp = FindFirstObjectByType<SwampVitality>();
        if (heron == null) heron = FindFirstObjectByType<HeronThreat>();
        armed = string.IsNullOrEmpty(requiredEvent);
    }

    void OnEnable() { GuideEvents.Raised += OnGuideEvent; }
    void OnDisable() { GuideEvents.Raised -= OnGuideEvent; }

    void OnDestroy()
    {
        foreach (var s in created) if (s != null) Destroy(s);
    }

    void Start()
    {
        if (shipZone == null) Debug.LogError("[MissionEnd] 沒有指定太空船範圍(Ship Zone),任務不會結束。", this);
        if (font != null) font.TryAddCharacters(completeLine + endText, out _);
    }

    void OnGuideEvent(string e)
    {
        if (!armed && e == requiredEvent)
        {
            armed = true;
            Log($"收到 {e},回到太空船就會結束任務");
        }
    }

    void Update()
    {
        // 結束後天敵一直保持關著(HeronStartGate 之類的可能在同一幀又把它打開)
        if (finished) { if (heron != null && heron.heronEnabled) heron.heronEnabled = false; return; }
        if (!armed || shipZone == null || player == null) return;
        if (!shipZone.Contains(player.position)) return;
        finished = true;
        StartCoroutine(EndRoutine());
    }

    IEnumerator EndRoutine()
    {
        Log("回到太空船,任務完成");
        if (swamp != null) swamp.StopAll();
        if (heron != null) heron.heronEnabled = false;
        if (locomotion != null) locomotion.enabled = false;
        if (stickTurn != null) stickTurn.enabled = false;
        if (tongue != null) { tongue.DropCaught(); tongue.SetOverride(this, 0f, false); }
        if (stopRunners != null) foreach (var r in stopRunners) if (r != null && r.IsRunning) r.Stop();
        if (!string.IsNullOrEmpty(completeEvent)) GuideEvents.Raise(completeEvent);

        PlayLine(completeLine);
        yield return new WaitForSeconds(lineSeconds + 0.3f);

        var fade = OVRScreenFade.instance != null ? OVRScreenFade.instance : FindFirstObjectByType<OVRScreenFade>();
        if (fade != null)
        {
            fade.FadeOut();
            yield return new WaitForSeconds(fade.fadeTime + 0.1f);
        }
        if (lineRunner != null && lineRunner.IsRunning) lineRunner.Stop();

        // 全黑:攝影機只畫 End Layer,背景純黑
        var rig = GuideRigUtil.FindRig();
        if (rig != null)
            foreach (var cam in rig.GetComponentsInChildren<Camera>(true))
            {
                cam.clearFlags = CameraClearFlags.SolidColor;
                cam.backgroundColor = Color.black;
                cam.cullingMask = 1 << endLayer;
            }
        Log("畫面全黑");
        if (blackHoldSeconds > 0f) yield return new WaitForSeconds(blackHoldSeconds);

        var text = BuildEndText(rig);
        if (text == null) yield break;
        float t = 0f;
        while (t < 1f)
        {
            t = Mathf.Min(1f, t + Time.unscaledDeltaTime / textFadeSeconds);
            var c = textColor;
            c.a = textColor.a * Mathf.SmoothStep(0f, 1f, t);
            text.color = c;
            yield return null;
        }
        Log($"顯示「{endText.Replace("\n", " ")}」");
    }

    TextMeshProUGUI BuildEndText(OVRCameraRig rig)
    {
        Transform head = rig != null ? rig.centerEyeAnchor : null;
        if (head == null) head = GuideRigUtil.ResolveHead(null, null);
        if (head == null) { Debug.LogWarning("[MissionEnd] 找不到頭,無法顯示結束文字。", this); return null; }

        // 掛在頭底下(本地單位 = 真實公尺),跟著頭,一直在正前方
        const float UnitsPerMeter = 1000f;
        var go = new GameObject("任務結束文字", typeof(RectTransform));
        go.layer = endLayer;
        var root = (RectTransform)go.transform;
        root.SetParent(head, false);
        root.localPosition = new Vector3(0f, 0f, textDistanceMeters);
        root.localRotation = Quaternion.identity;
        root.localScale = Vector3.one / UnitsPerMeter;
        root.sizeDelta = new Vector2(textDistanceMeters * 1.2f, textHeightMeters * 2f) * UnitsPerMeter;
        var canvas = go.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.WorldSpace;

        var textGo = new GameObject("文字", typeof(RectTransform));
        textGo.layer = endLayer;
        var trt = (RectTransform)textGo.transform;
        trt.SetParent(root, false);
        trt.anchorMin = Vector2.zero;
        trt.anchorMax = Vector2.one;
        trt.offsetMin = trt.offsetMax = Vector2.zero;
        var text = textGo.AddComponent<TextMeshProUGUI>();
        if (font != null) text.font = font;
        text.text = endText;
        text.alignment = TextAlignmentOptions.Center;
        text.fontStyle = FontStyles.Bold;
        text.fontSize = textHeightMeters * UnitsPerMeter;
        text.textWrappingMode = TextWrappingModes.NoWrap;
        text.raycastTarget = false;
        var c = textColor; c.a = 0f;
        text.color = c;
        return text;
    }

    void PlayLine(string line)
    {
        if (lineRunner == null || string.IsNullOrWhiteSpace(line)) return;
        if (lineRunner.IsRunning) lineRunner.Stop();
        var script = ScriptableObject.CreateInstance<GuideScript>();
        script.name = "任務完成台詞(執行時產生)";
        script.defaultSpeaker = "";
        script.steps.Add(new GuideStep { note = "任務完成", line = line, allowContinue = false, autoAdvanceSeconds = lineSeconds });
        created.Add(script);
        lineRunner.script = script;
        lineRunner.startStepNumber = 1;
        lineRunner.Play();
    }

    void Log(string msg)
    {
        if (logEvents) Debug.Log("[MissionEnd] " + msg, this);
    }
}
