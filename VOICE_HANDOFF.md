# VOICE_HANDOFF — AI 引導字幕配音調查

調查日期：2026-12-15　分支：`redesign/heron`（HEAD 540ed2e）。`場景1.0.unity` 有未 commit 的修改，以下場景數值都是從**目前工作目錄**的檔案讀出來的。
這份只做調查，沒有改任何程式或資產。行號都對應目前的檔案。

---

## 1. 環境

| 項目 | 內容 | 來源 |
|---|---|---|
| Unity 版本 | **6000.3.24f1**（Unity 6.3） | `ProjectSettings/ProjectVersion.txt` |
| 目標平台 | Android，minSdk 32 / targetSdk 34 | `ProjectSettings/ProjectSettings.asset` |
| Quest 型號 | Manifest 宣告 `quest2\|questpro\|quest3\|quest3s\|stanley`；**實際測試機是 Quest 3**（Build And Run，不走 Link） | `Assets/Plugins/Android/AndroidManifest.xml:16` |
| XR 外掛 | **OpenXR**（`OpenXRLoader` 是 Android 和 Standalone 唯一的 loader）＋ Meta OpenXR 功能 | `Assets/XR/XRGeneralSettingsPerBuildTarget.asset`、`Assets/XR/Settings/OpenXRPackageSettings.asset` |
| XR 套件 | `com.meta.xr.sdk.all` 207.0.0、`com.meta.xr.mrutilitykit` 207.0.1、`com.unity.xr.openxr` 1.16.1、`com.unity.xr.meta-openxr` 2.7.0、`com.unity.xr.management` 4.7.0 | `Packages/manifest.json` |
| 攝影機／輸入 | `OVRCameraRig`、`OVRInput`（Meta XR Core SDK），有開手部追蹤（`handTrackingSupport: 1`） | `Assets/Oculus/OculusProjectConfig.asset` |
| 音訊全域設定 | `AudioManager`：Volume 1、DSP Buffer 1024、Sample Rate 0（系統預設）、Disable Audio 關 | `ProjectSettings/AudioManager.asset` |

### AudioMixer

**專案裡沒有任何 AudioMixer**（`Assets/` 底下找不到 `.mixer` 檔，_Recovery 也沒有）。所以沒有 mixer、group、snapshot。
每個場景 AudioSource 的 `OutputAudioMixerGroup` 都是空的，程式產生的 AudioSource 也都沒指定 mixer。

---

## 2. 引導系統核心程式

### 2.1 架構

```
任何腳本 ──GuideEvents.Raise("事件")──▶ GuideRunner ──LineChanged(LineInfo)──▶ （目前沒有訂閱者，就是留給語音的）
                                           │
                                           └──DisplayChanged──▶ GuideSubtitle（組 rich text 顯示在 TMP 上）
```

- **GuideScript**（ScriptableObject）＝一份台詞，裡面是 `List<GuideStep>`。
- **GuideStep** ＝一步：台詞（可用 `||` 分頁）、操作說明、完成條件、完成句、逾時提示、條件提示。
- **GuideRunner** ＝依序執行一份 GuideScript。場景裡同時有**好幾個 GuideRunner**（見第 3 節），各自有自己的 GuideSubtitle。
- 執行時才產生的一句台詞（天敵關、沼澤、任務結束）：程式 `ScriptableObject.CreateInstance<GuideScript>()` 做一份**只有一步**的 GuideScript，`autoAdvanceSeconds = 秒數`、`allowContinue = false`，塞給自己那個 GuideRunner 再 `Play()`。所以**這些台詞也都經過 GuideRunner**。

### 2.2 `Assets/Scripts/Guide/GuideScript.cs`（GuideScript、GuideStep、GuideConditionalHint 都在這個檔，完整原始碼）

```csharp
using System;
using System.Collections.Generic;
using System.Text;
using UnityEngine;

// AI 引導的台詞資料。在 Project 視窗右鍵 Create > LizardBase > AI 引導台詞 建立,
// 或用選單 LizardBase/AI 引導/建立實驗室範例台詞。
// 執行時 GuideRunner 只讀不寫(在編輯器裡改 ScriptableObject 會直接存回檔案)。
[CreateAssetMenu(menuName = "LizardBase/AI 引導台詞", fileName = "GuideScript")]
public class GuideScript : ScriptableObject
{
    [Tooltip("預設說話者,顯示成「說話者 + 分隔符號 + 台詞」。空的 = 不顯示說話者。")]
    public string defaultSpeaker = "AI";
    [Tooltip("說話者和台詞之間的分隔符號")]
    public string speakerSeparator = "：";
    [Tooltip("提示台詞(逾時提示、條件提示)前面也加說話者")]
    public bool speakerOnHints = false;

    public List<GuideStep> steps = new List<GuideStep>();

    // 組出畫面上要顯示的一句話(含說話者前綴)。台詞是空的就回傳空字串,不加前綴。
    public string Format(GuideStep step, string text, bool isHint)
    {
        if (string.IsNullOrEmpty(text)) return string.Empty;
        if (isHint && !speakerOnHints) return text;
        string speaker = step != null && !string.IsNullOrEmpty(step.speaker) ? step.speaker : defaultSpeaker;
        if (step != null && step.hideSpeaker) speaker = null;
        return string.IsNullOrEmpty(speaker) ? text : speaker + speakerSeparator + text;
    }

    // 整份台詞會用到的所有文字,給字型預先載入用
    public string CollectAllText()
    {
        var sb = new StringBuilder();
        sb.Append(defaultSpeaker).Append(speakerSeparator);
        foreach (var s in steps)
        {
            if (s == null) continue;
            sb.Append(s.speaker).Append(s.line).Append(s.instruction).Append(s.hintLine).Append(s.completeLine);
            if (s.conditionalHints == null) continue;
            foreach (var c in s.conditionalHints) if (c != null) sb.Append(c.line);
        }
        return sb.ToString();
    }
}

[Serializable]
public class GuideStep
{
    [Tooltip("備註,只給人看(例如步驟名稱),會出現在 Console 紀錄裡")]
    public string note;

    [Header("台詞")]
    [Tooltip("說話者。空的 = 用台詞資料的預設說話者")]
    public string speaker;
    [Tooltip("勾選 = 這一步不顯示說話者")]
    public bool hideSpeaker;
    [Tooltip("用 || 分頁,依序顯示,按繼續換下一頁;同一頁內照常換行。完成事件、條件提示、逾時提示、操作說明只在最後一頁")]
    [TextArea(2, 6)] public string line;
    [Tooltip("台詞下一行顯示的操作說明(不加說話者),例如「雙手放在地上,按下右手 B」")]
    [TextArea(1, 3)] public string instruction;
    [Tooltip("這一步要顯示的圖片(目前只留欄位,還不會顯示)")]
    public Sprite image;

    [Header("完成條件")]
    [Tooltip("收到這個事件就進下一步。多個事件用逗號分隔。空的 = 只能靠繼續或自動前進")]
    public string completeEvent;
    [Tooltip("可以按「繼續」進下一步(實體按鈕、右手搖桿按下、鍵盤 0)")]
    public bool allowContinue = true;
    [Tooltip("勾選 = 完成事件在這一步開始前就發生過,也算完成")]
    public bool acceptEarly = false;
    [Tooltip("幾秒後自動進下一步。0 = 不自動")]
    [Min(0f)] public float autoAdvanceSeconds = 0f;

    [Header("完成後")]
    [Tooltip("這一步完成(完成事件、繼續、自動前進、提前完成)後顯示這一句,隱藏操作說明和繼續按鈕,幾秒後自動進下一步。空的 = 直接進下一步")]
    [TextArea(1, 4)] public string completeLine;
    [Tooltip("完成句顯示幾秒")]
    [Min(0f)] public float completeLineSeconds = 2f;
    [Tooltip("這一步完成後(有完成句就在完成句之後)字幕先隱藏幾秒,再顯示下一步。0 = 不停頓")]
    [Min(0f)] public float pauseAfterSeconds = 0f;

    [Header("逾時提示")]
    [Tooltip("超過幾秒還沒完成就顯示提示。0 = 不提示")]
    [Min(0f)] public float hintDelaySeconds = 0f;
    [TextArea(1, 4)] public string hintLine;

    [Header("條件提示(收到事件時顯示一句,不進下一步)")]
    public List<GuideConditionalHint> conditionalHints = new List<GuideConditionalHint>();

    public const string PageSeparator = "||";

    // 把 line 依 || 拆成多頁(每頁去掉前後空白)。沒有 || = 一頁;line 空的 = 一頁空字串
    public string[] Pages()
    {
        if (string.IsNullOrEmpty(line) || !line.Contains(PageSeparator)) return new[] { line ?? string.Empty };
        var parts = line.Split(new[] { PageSeparator }, StringSplitOptions.None);
        for (int i = 0; i < parts.Length; i++) parts[i] = parts[i].Trim();
        return parts;
    }

    public bool IsCompleteEvent(string eventName)
    {
        if (string.IsNullOrWhiteSpace(completeEvent)) return false;
        foreach (var e in completeEvent.Split(','))
            if (e.Trim() == eventName) return true;
        return false;
    }

    public IEnumerable<string> CompleteEvents()
    {
        if (string.IsNullOrWhiteSpace(completeEvent)) yield break;
        foreach (var e in completeEvent.Split(','))
        {
            string t = e.Trim();
            if (t.Length > 0) yield return t;
        }
    }
}

[Serializable]
public class GuideConditionalHint
{
    [Tooltip("收到其中任何一個事件就顯示")]
    public List<string> events = new List<string>();
    [TextArea(1, 4)] public string line;
    [Tooltip("顯示幾秒後回到主台詞")]
    [Min(0.1f)] public float displaySeconds = 4f;

    public bool Matches(string eventName)
    {
        if (events == null) return false;
        foreach (var e in events)
            if (!string.IsNullOrWhiteSpace(e) && e.Trim() == eventName) return true;
        return false;
    }
}
```

### 2.3 `Assets/Scripts/Guide/GuideRunner.cs`（完整原始碼）

```csharp
using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Events;

// 依序執行 GuideScript 的每一步:
//   - 收到完成事件 / 繼續 / 自動前進秒數到了 → 下一步
//   - 超過提示秒數 → 顯示逾時提示
//   - 收到條件提示的事件 → 暫時顯示提示句,幾秒後回到主台詞,不進下一步
// 顯示(字幕)和之後的語音都只聽 LineChanged / DisplayChanged,不需要知道流程細節。
// 完成句:completeLine 不是空的 → 完成後先顯示這句 completeLineSeconds 秒(不收繼續、不顯示提示、不處理事件)再進下一步。
//   JumpTo(例如量測失敗拉回)不算完成,不會顯示完成句。
// 分頁:line 用 || 分成多頁,按繼續換下一頁(前面幾頁一定可以按繼續)。
//   完成事件、條件提示、逾時提示、操作說明、acceptEarly 只在最後一頁生效;allowContinue 只管最後一頁。
public class GuideRunner : MonoBehaviour
{
    public enum LineKind { Main, Hint, ConditionalHint, Cleared, CompleteLine }

    public struct LineInfo
    {
        public int stepIndex;
        public int pageIndex;
        public LineKind kind;
        public string text;          // 已加上說話者前綴
        public GuideStep step;
    }

    [Tooltip("台詞資料")]
    public GuideScript script;
    [Tooltip("開始時自動播放")]
    public bool playOnStart = true;
    [Tooltip("開始後等幾秒才顯示第一句(等頭盔追蹤穩定)")]
    [Min(0f)] public float startDelay = 1f;
    [Tooltip("開場從第幾步開始(從 1 算)。LevelCheckpoints 會依關卡起點改這個值")]
    [Min(1)] public int startStepNumber = 1;
    [Tooltip("「提前完成也算」的步驟,台詞至少顯示幾秒才進下一步")]
    [Min(0f)] public float earlyCompleteDelay = 1.5f;
    [Tooltip("每一步開始後幾秒內不接受「繼續」(避免連按跳過兩步)")]
    [Min(0f)] public float continueIgnoreSeconds = 0.5f;
    [Tooltip("提示出現時取代主台詞(關掉 = 提示接在主台詞下面)")]
    public bool hintReplacesLine = true;
    [Tooltip("在 Console 印出收到的事件和步驟變化")]
    public bool logEvents = true;

    [Header("事件")]
    [Tooltip("全部步驟結束時觸發(之後接畫面漸黑)")]
    public UnityEvent onFinished;
    [Tooltip("每一步開始時觸發,參數 = 步驟索引(從 0 開始)")]
    public UnityEvent<int> onStepStarted;

    // 給語音用:每次「該說/該顯示的一句話」改變時觸發
    public event Action<LineInfo> LineChanged;
    // 給字幕和按鈕用:任何顯示狀態改變時觸發
    public event Action DisplayChanged;

    public bool IsRunning { get; private set; }
    public bool IsFinished { get; private set; }
    public int StepIndex { get; private set; } = -1;
    public GuideStep CurrentStep => script != null && StepIndex >= 0 && StepIndex < script.steps.Count ? script.steps[StepIndex] : null;
    public float StepStartTime { get; private set; }
    public float TimeInStep => IsRunning ? Time.time - StepStartTime : 0f;
    // 分頁(從 0 算)
    public int PageIndex { get; private set; }
    public int PageCount => pages != null ? pages.Length : 0;
    public bool IsLastPage => PageIndex >= PageCount - 1;
    public float PageStartTime { get; private set; }
    // 正在顯示完成句(等著自動進下一步)
    public bool IsShowingCompleteLine { get; private set; }
    public float TimeInPage => IsRunning ? Time.time - PageStartTime : 0f;
    // 目前可以按「繼續」(而且還沒在等著換步):不是最後一頁一定可以,最後一頁看 allowContinue
    public bool CanContinue => IsRunning && pendingAdvanceAt < 0f && CurrentStep != null && (!IsLastPage || CurrentStep.allowContinue);

    // 顯示用
    public string MainText { get; private set; } = string.Empty;        // 主台詞(含說話者)
    public string InstructionText { get; private set; } = string.Empty; // 操作說明
    public string HintText { get; private set; } = string.Empty;        // 目前的提示(逾時或條件),沒有 = 空
    public bool HintReplacesLine => hintReplacesLine;

    readonly HashSet<string> seenEvents = new HashSet<string>();
    string[] pages;
    float startAt = -1f;
    float pendingAdvanceAt = -1f;
    bool timedHintShown;
    string timedHintText = string.Empty;
    string condHintText = string.Empty;
    float condHintUntil = -1f;

    void OnEnable() { GuideEvents.Raised += OnGuideEvent; }
    void OnDisable() { GuideEvents.Raised -= OnGuideEvent; }

    void Start()
    {
        if (script == null)
        {
            Debug.LogError("[Guide] GuideRunner 沒有指定台詞資料(Script)。", this);
            return;
        }
        if (playOnStart) startAt = Time.time + startDelay;
    }

    // ---------- 公開操作 ----------

    public void Play()
    {
        if (script == null || script.steps.Count == 0)
        {
            Debug.LogWarning("[Guide] 台詞資料是空的,無法開始。", this);
            return;
        }
        seenEvents.Clear();
        IsFinished = false;
        IsRunning = true;
        startAt = -1f;
        StartStep(Mathf.Clamp(startStepNumber - 1, 0, script.steps.Count - 1));
    }

    public void Stop()
    {
        IsRunning = false;
        StepIndex = -1;
        pendingAdvanceAt = -1f;
        IsShowingCompleteLine = false;
        ClearDisplay();
    }

    // toLastPage = 直接跳到那一步的最後一頁(例如量測失敗重來,不用再看一次說明)
    public void JumpTo(int index, bool toLastPage = false)
    {
        if (script == null || index < 0 || index >= script.steps.Count) return;
        IsRunning = true;
        IsFinished = false;
        StartStep(index, toLastPage ? int.MaxValue : 0);
    }

    // ---------- 流程 ----------

    void Update()
    {
        if (startAt >= 0f && Time.time >= startAt) Play();
        if (!IsRunning) return;

        var step = CurrentStep;
        if (step == null) { Finish(); return; }

        if (pendingAdvanceAt >= 0f)
        {
            if (Time.time < pendingAdvanceAt) return;
            if (IsShowingCompleteLine)
            {
                if (!pausingAfter && step.pauseAfterSeconds > 0f) BeginPauseAfter(step);
                else Advance();
            }
            else Complete("提前完成");   // acceptEarly 等完 earlyCompleteDelay,有完成句的話接著顯示
            return;
        }

        float t = TimeInPage;
        if (step.autoAdvanceSeconds > 0f && t >= step.autoAdvanceSeconds)
        {
            if (!IsLastPage) NextPage("自動前進");
            else Complete("自動前進");
            return;
        }

        if (!IsLastPage) return;   // 逾時提示、條件提示只在最後一頁

        if (!timedHintShown && step.hintDelaySeconds > 0f && !string.IsNullOrEmpty(step.hintLine) && t >= step.hintDelaySeconds)
        {
            timedHintShown = true;
            timedHintText = script.Format(step, step.hintLine, true);
            if (logEvents) Debug.Log($"[Guide] 第 {StepIndex + 1} 步逾時,顯示提示:{step.hintLine}");
            RefreshHint(LineKind.Hint);
        }

        if (condHintUntil >= 0f && Time.time >= condHintUntil)
        {
            condHintUntil = -1f;
            condHintText = string.Empty;
            RefreshHint(timedHintShown ? LineKind.Hint : LineKind.Main);
        }
    }

    void OnGuideEvent(string eventName)
    {
        if (GamePauseMenu.IsPaused)
        {
            if (logEvents) Debug.Log($"[Guide] 遊戲暫停中,忽略事件 {eventName}");
            return;
        }
        if (eventName != GuideEvents.Continue) seenEvents.Add(eventName);

        if (!IsRunning || pendingAdvanceAt >= 0f)
        {
            if (logEvents) Debug.Log($"[Guide] 收到事件 {eventName}(引導沒在等事件,忽略)");
            return;
        }
        var step = CurrentStep;
        if (step == null) return;

        if (eventName == GuideEvents.Continue)
        {
            if (!IsLastPage)
            {
                if (TimeInPage < continueIgnoreSeconds)
                {
                    if (logEvents) Debug.Log("[Guide] 收到繼續,但這一頁剛開始,忽略(避免連按)");
                    return;
                }
                NextPage("繼續");
                return;
            }
            if (!step.allowContinue)
            {
                if (logEvents) Debug.Log($"[Guide] 收到繼續,但第 {StepIndex + 1} 步不能按繼續跳過,忽略");
                return;
            }
            if (TimeInPage < continueIgnoreSeconds)
            {
                if (logEvents) Debug.Log("[Guide] 收到繼續,但這一頁剛開始,忽略(避免連按)");
                return;
            }
            Complete("繼續");
            return;
        }

        if (!IsLastPage)
        {
            if (logEvents) Debug.Log($"[Guide] 收到事件 {eventName},第 {StepIndex + 1} 步還在第 {PageIndex + 1}/{PageCount} 頁(最後一頁才等事件),忽略");
            return;
        }

        if (step.IsCompleteEvent(eventName))
        {
            Complete(eventName);
            return;
        }

        if (step.conditionalHints != null)
        {
            foreach (var h in step.conditionalHints)
            {
                if (h == null || !h.Matches(eventName)) continue;
                condHintText = script.Format(step, h.line, true);
                condHintUntil = Time.time + h.displaySeconds;
                if (logEvents) Debug.Log($"[Guide] 收到 {eventName},顯示條件提示 {h.displaySeconds:F1} 秒:{h.line}");
                RefreshHint(LineKind.ConditionalHint);
                return;
            }
        }

        if (logEvents) Debug.Log($"[Guide] 收到事件 {eventName},第 {StepIndex + 1} 步沒在等這個事件,忽略");
    }

    void StartStep(int index, int page = 0)
    {
        StepIndex = index;
        StepStartTime = Time.time;
        var step = CurrentStep;
        pages = step.Pages();

        if (logEvents)
        {
            string label = string.IsNullOrEmpty(step.note) ? "" : $"({step.note})";
            Debug.Log($"[Guide] 第 {index + 1}/{script.steps.Count} 步{label} 開始。完成:{(string.IsNullOrWhiteSpace(step.completeEvent) ? "-" : step.completeEvent)}"
                      + $"  繼續:{(step.allowContinue ? "可" : "不可")}  自動:{step.autoAdvanceSeconds:F1}s  頁數:{pages.Length}");
        }

        SetPage(page);
        onStepStarted?.Invoke(index);
        Emit(LineKind.Main, MainText);
    }

    void NextPage(string reason)
    {
        if (logEvents) Debug.Log($"[Guide] 第 {StepIndex + 1} 步第 {PageIndex + 1}/{PageCount} 頁結束({reason})");
        SetPage(PageIndex + 1);
        Emit(LineKind.Main, MainText);
    }

    // 換到某一頁(不發事件)。最後一頁才處理 acceptEarly。
    void SetPage(int page)
    {
        PageIndex = Mathf.Clamp(page, 0, pages.Length - 1);
        PageStartTime = Time.time;
        pendingAdvanceAt = -1f;
        IsShowingCompleteLine = false;
        timedHintShown = false;
        timedHintText = string.Empty;
        condHintText = string.Empty;
        condHintUntil = -1f;

        var step = CurrentStep;
        MainText = script.Format(step, pages[PageIndex], false);
        InstructionText = ComposeInstruction(step);
        HintText = string.Empty;

        if (pages.Length > 1 && logEvents) Debug.Log($"[Guide] 第 {StepIndex + 1} 步第 {PageIndex + 1}/{pages.Length} 頁");

        if (IsLastPage && step.acceptEarly)
        {
            foreach (var e in step.CompleteEvents())
            {
                if (!seenEvents.Contains(e)) continue;
                if (logEvents) Debug.Log($"[Guide] {e} 之前已經發生過,這一步算提前完成");
                pendingAdvanceAt = Time.time + earlyCompleteDelay;
                break;
            }
        }
    }

    // ---------- 額外的操作說明(例如場景1 沒校準地面時提醒按右手 B) ----------

    string extraInstruction = string.Empty;

    // 每一步的操作說明下面再多顯示一行;空字串 = 拿掉
    public void SetExtraInstruction(string text)
    {
        extraInstruction = text ?? string.Empty;
        if (!IsRunning || CurrentStep == null || IsShowingCompleteLine) return;
        InstructionText = ComposeInstruction(CurrentStep);
        DisplayChanged?.Invoke();
    }

    // ---------- 進度條(例如膨脹量測「維持姿勢」倒數)----------

    // 0~1 = 字幕下方顯示橫向進度條;小於 0 = 不顯示。GuideSubtitle 每幀讀取
    public float Progress { get; private set; } = -1f;
    public void SetProgress(float value) { Progress = value; }

    string ComposeInstruction(GuideStep step)
    {
        // 操作說明只在最後一頁顯示(前面幾頁是說明台詞)
        string a = step != null && IsLastPage ? step.instruction ?? string.Empty : string.Empty;
        if (string.IsNullOrEmpty(extraInstruction)) return a;
        return string.IsNullOrEmpty(a) ? extraInstruction : a + "\n" + extraInstruction;
    }

    void Complete(string reason)
    {
        if (logEvents) Debug.Log($"[Guide] 第 {StepIndex + 1} 步完成({reason})");
        var step = CurrentStep;
        if (step != null && !string.IsNullOrWhiteSpace(step.completeLine))
        {
            ShowCompleteLine(step);
            return;
        }
        if (step != null && step.pauseAfterSeconds > 0f) { BeginPauseAfter(step); return; }
        Advance();
    }

    // 完成後停頓:字幕隱藏、不能按繼續,幾秒後進下一步
    bool pausingAfter;
    void BeginPauseAfter(GuideStep step)
    {
        pausingAfter = true;
        IsShowingCompleteLine = true;   // 沿用完成句的狀態:擋住繼續、Update 時間到就 Advance
        pendingAdvanceAt = Time.time + step.pauseAfterSeconds;
        timedHintShown = false;
        timedHintText = condHintText = string.Empty;
        condHintUntil = -1f;
        if (logEvents) Debug.Log($"[Guide] 第 {StepIndex + 1} 步完成後停頓 {step.pauseAfterSeconds:F1} 秒");
        ClearDisplay();
    }

    void ShowCompleteLine(GuideStep step)
    {
        IsShowingCompleteLine = true;
        pendingAdvanceAt = Time.time + Mathf.Max(0f, step.completeLineSeconds);
        timedHintShown = false;
        timedHintText = condHintText = string.Empty;
        condHintUntil = -1f;
        MainText = script.Format(step, step.completeLine, false);
        InstructionText = string.Empty;
        HintText = string.Empty;
        if (logEvents) Debug.Log($"[Guide] 第 {StepIndex + 1} 步顯示完成句 {step.completeLineSeconds:F1} 秒:{step.completeLine}");
        Emit(LineKind.CompleteLine, MainText);
    }

    void Advance()
    {
        pausingAfter = false;
        pendingAdvanceAt = -1f;
        IsShowingCompleteLine = false;
        int next = StepIndex + 1;
        if (script == null || next >= script.steps.Count) Finish();
        else StartStep(next);
    }

    void Finish()
    {
        IsRunning = false;
        IsFinished = true;
        IsShowingCompleteLine = false;
        if (logEvents) Debug.Log("[Guide] 全部步驟結束");
        ClearDisplay();
        onFinished?.Invoke();
    }

    void ClearDisplay()
    {
        MainText = InstructionText = HintText = string.Empty;
        Emit(LineKind.Cleared, string.Empty);
    }

    void RefreshHint(LineKind kind)
    {
        HintText = !string.IsNullOrEmpty(condHintText) ? condHintText : timedHintShown ? timedHintText : string.Empty;
        Emit(kind, kind == LineKind.Main ? MainText : HintText);
    }

    void Emit(LineKind kind, string text)
    {
        LineChanged?.Invoke(new LineInfo { stepIndex = StepIndex, pageIndex = PageIndex, kind = kind, text = text, step = CurrentStep });
        DisplayChanged?.Invoke();
    }
}
```

### 2.4 `Assets/Scripts/Guide/GuideEvents.cs`（事件中心，完整原始碼）

```csharp
using System;
using UnityEngine;

// AI 引導系統的事件中心。任何腳本都可以發出事件:
//     GuideEvents.Raise("ate_ant");
// GuideRunner 訂閱 Raised,依照台詞資料決定要進下一步、顯示條件提示,或忽略。
// 「繼續」也是一個事件(GuideEvents.Continue = "continue"),實體按鈕、搖桿、鍵盤都只是發這個事件。
//
// 進 Play 時怎麼清掉舊訂閱:
//   專案目前 Enter Play Mode Options 開著但選項是 0,每次進 Play 仍會重新載入程式(Domain Reload),
//   靜態事件自然變回空的。為了以後有人關掉 Domain Reload,下面的 ResetOnPlay 用
//   RuntimeInitializeOnLoadMethod(SubsystemRegistration) 在每次進 Play、任何場景物件 Awake 之前
//   把 Raised 設成 null,上一次 Play 留下的訂閱(指向已被銷毀的物件)就不會被呼叫。
public static class GuideEvents
{
    public const string Continue = "continue";

    // 參數 = 事件名稱(已去掉前後空白)
    public static event Action<string> Raised;

    public static void Raise(string eventName)
    {
        if (string.IsNullOrWhiteSpace(eventName)) return;
        eventName = eventName.Trim();

        var handlers = Raised;
        if (handlers == null) return;
        // 一個訂閱者出錯,不要讓其他訂閱者收不到
        foreach (Action<string> h in handlers.GetInvocationList())
        {
            try { h(eventName); }
            catch (Exception e) { Debug.LogException(e); }
        }
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetOnPlay()
    {
        Raised = null;
    }
}
```

### 2.5 `Assets/Scripts/Guide/GuideContinueInput.cs`（「繼續」輸入之一，完整原始碼）

「繼續」= `GuideEvents.Raise("continue")`。來源有：這個元件（右手搖桿按下）、`GuidePokeButton`（伸手碰的按鈕）、`GuideDebugKeys`（鍵盤 0，偵錯用）。

```csharp
using UnityEngine;

// 測試用的「繼續」:右手搖桿按下 → GuideEvents.Raise("continue")。頭盔上也有作用。
// 正式做法是 GuidePokeButton(伸手去碰的按鈕)。要關掉就取消勾選這個元件。
// 右手搖桿按下目前沒有其他腳本使用(TongueTrigger 用的是左手搖桿按下)。
public class GuideContinueInput : MonoBehaviour
{
    public bool rightThumbstickClick = true;

    void Update()
    {
        if (rightThumbstickClick && OVRInput.GetDown(OVRInput.Button.PrimaryThumbstick, OVRInput.Controller.RTouch))
        {
            Debug.Log("[Guide] 右手搖桿按下 → 繼續");
            GuideEvents.Raise(GuideEvents.Continue);
        }
    }
}
```

### 2.6 其他「決定下一句何時出現」的程式

#### (a) `HeronGuideLines.cs` — 排隊播放（完整原始碼）

上一句還在播（`runner.IsRunning`）時新的一句先排隊，講完才換。**注意：場景1.0 裡這個元件目前是停用的（`m_Enabled: 0`）**，天敵台詞改由 HeronLevel 負責。

```csharp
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
```

#### (b) `HeronLevel.cs` — 新句子直接蓋掉舊句子（節錄 1618–1638）

不排隊：`lineRunner.Play()` 會直接 `StartStep(0)`，前一句立刻被換掉（中間**不會**發 `Cleared`）。另外 `HeronLevel.cs:1104`（預告中玩家跑開）和 `:1355`（關卡結束）會 `lineRunner.Stop()` 把台詞停掉。

```csharp
    void Say(string line) => Say(line, lineSeconds);

    // 給瞄準提示等其他元件用:顯示一句台詞(主引導的位置,天敵關進行中才顯示)
    public void SayLine(string line, float seconds)
    {
        if (!InLevel) return;
        Say(line, seconds);
    }

    void Say(string line, float seconds)
    {
        if (lineRunner == null || string.IsNullOrWhiteSpace(line)) return;
        var script = ScriptableObject.CreateInstance<GuideScript>();
        script.name = "天敵關台詞(執行時產生)";
        script.defaultSpeaker = speaker;
        script.steps.Add(new GuideStep { note = "天敵關台詞", line = line, allowContinue = false, autoAdvanceSeconds = Mathf.Max(0.5f, seconds) });
        createdScripts.Add(script);
        lineRunner.script = script;
        lineRunner.startStepNumber = 1;
        lineRunner.Play();   // 新的一句直接蓋掉上一句
    }
```

#### (c) `SwampVitality.cs` — 排隊播放（節錄 505–534）＋死亡時停掉

`:407` 每幀檢查佇列；`:547` 死亡時 `lineRunner.Stop()` 並清空佇列；`:628–638` `HideMainGuide()` 把主引導 `enabled = false`；`:690–691` 重來後 `mainGuide.JumpTo(原本那一步)`（同一句會再發一次 `LineChanged`）。`CaveColdController.cs:482–546` 的做法一模一樣。

```csharp

    // ---------- 台詞 ----------

    void Raise(string e)
    {
        if (string.IsNullOrEmpty(e)) return;
        Log($"發出引導事件 {e}");
        GuideEvents.Raise(e);
    }

    void Say(string line, string why)
    {
        if (string.IsNullOrWhiteSpace(line)) return;
        Log($"{why}:{line}");
        lineQueue.Enqueue(line);
        if (lineRunner != null && !lineRunner.IsRunning) PlayLine(lineQueue.Dequeue());
    }

    void PlayLine(string line)
    {
        if (lineRunner == null) return;
        var script = ScriptableObject.CreateInstance<GuideScript>();
        script.name = "沼澤台詞(執行時產生)";
        script.defaultSpeaker = "";
        script.steps.Add(new GuideStep { note = "沼澤台詞", line = line, allowContinue = false, autoAdvanceSeconds = lineSeconds });
        created.Add(script);
        lineRunner.script = script;
        lineRunner.startStepNumber = 1;
        lineRunner.Play();
    }
```

#### (d) `MissionEndSequence.cs` — 先停掉其他 Runner 再播（節錄 200–217）

`:125` 把 `stopRunners` 全部 `Stop()`，`:128` 播完成句，`:129` 等 `lineSeconds + 0.3` 秒，`:137` 停掉、`:193` 直接把 `endText` 寫到 UI（不經過 GuideRunner）。

```csharp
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

```

#### (e) 其他會跳步驟的地方

| 位置 | 做什麼 |
|---|---|
| `GuideExpansionRelay.cs:360` | 量測失敗 → `runner.JumpTo(measureStep - 1, toLastPage: true)`（實驗室第 7 步最後一頁再發一次） |
| `LevelCheckpoints.cs:66` | 依關卡起點改 `runner.startStepNumber`（從中間某步開始） |
| `GuideRunner.startDelay` | prefab 預設 1 秒；**實驗室和場景1 的場景都覆寫成 4 秒** |
| `GamePauseMenu` | 暫停時 `Time.timeScale = 0` ＋ `AudioListener.pause = true`；GuideRunner 用 `Time.time`，所以自動前進也停；暫停中收到的事件會被忽略（`GuideRunner.cs:185`） |

### 2.7 每一種 step 怎麼前進

| 類型 | 欄位設定 | 怎麼前進 | 實際例子 |
|---|---|---|---|
| **只能按繼續** | `allowContinue=1`、沒事件、`auto=0` | 玩家按繼續 | 實驗室第 2 步「為了讓你能在外星成功生存…植入各種蜥蜴的特殊基因」 |
| **分頁** | `line` 裡有 `\|\|` | 前面幾頁一定可以按繼續換頁；事件、提示、操作說明只在最後一頁有效 | 實驗室第 1 步：「我們正要前往 Nova7 星球…」→（繼續）→「在你出發之前…」 |
| **只等動作** | 有 `completeEvent`、`allowContinue=0` | 收到事件 | 實驗室第 3 步「為了適應外星的重力場…」等 `ground_calibrated`；第 7 步等 `calib_closed_done` |
| **等動作或按繼續** | 有 `completeEvent`、`allowContinue=1` | 兩者任一 | 實驗室第 5 步（舌頭拉動身體，4 頁）等 `tongue_pulled` 或繼續 |
| **等動作，事先做到也算** | `acceptEarly=1` | 進這一步時事件早就發生過 → 至少顯示 `earlyCompleteDelay`（1.5 秒）就前進 | 場景1 第 3 步「先補充體力\n用舌頭吃掉 5 隻螞蟻」等 `ant_goal_reached` |
| **只靠計時** | `autoAdvanceSeconds>0`、`allowContinue=0`、沒事件 | 時間到 | 場景1 第 1 步「現在你在 Nova7」3 秒、第 2 步 6 秒；**所有執行時產生的單句**（天敵 4～6 秒、沼澤 6 秒、任務結束 4 秒） |
| **看不見的等待步** | `line` 空的＋事件 | 字幕不顯示（`hideWhenEmpty`），等事件 | 場景1 第 6 步等 `drive_seen`、第 8 步等 `drive_eaten` |
| **完成句** | `completeLine` 不是空的 | 完成後顯示完成句 `completeLineSeconds` 秒（不收繼續）再前進 | 實驗室第 3 步完成後「調整完成」2 秒 |
| **完成後停頓** | `pauseAfterSeconds>0` | 完成後字幕隱藏幾秒再進下一步（會發 `Cleared`） | 實驗室第 5 步停 2.5 秒 |
| **條件提示** | `conditionalHints` | 收到事件 → 提示句取代主台詞 `displaySeconds` 秒 → 回到主台詞（**會再發一次 `LineKind.Main`**） | 實驗室第 7 步收到 `calib_hands_apart` →「請配合量測\n雙手要靠在一起」4 秒 |
| **逾時提示** | `hintDelaySeconds`＋`hintLine` | 超過秒數還沒完成就顯示 | **目前四份資產都沒有用到**（全部是 0／空的） |
| **被打斷** | — | `Play()`／`JumpTo()`／`Stop()`／元件被停用 | 天敵關每句都蓋掉前一句；沼澤死亡時 `Stop()` |

`LineInfo.kind` 的種類：`Main`（每步開始、換頁、條件提示結束回主台詞）、`Hint`（逾時提示）、`ConditionalHint`、`CompleteLine`、`Cleared`（Stop、完成後停頓、全部結束）。

---

## 3. 所有台詞的來源

### 3.1 場景裡的 GuideRunner 一覽

| 場景 | GameObject | GuideScript | 用途 |
|---|---|---|---|
| `Assets/NOVA/實驗室/實驗室.unity` | `AIGuide`（prefab `Assets/Scripts/Guide/Prefabs/AIGuide.prefab` 的實例） | `LabGuideScript.asset` | 實驗室教學（主引導） |
| `Assets/NOVA/太空/Scenes/場景1.0.unity` | `AIGuide_Scene1`（prefab `AIGuide_Scene1.prefab`，是 AIGuide 的 variant） | `Scene1GuideScript.asset` | 場景1 主引導 |
| 場景1.0 | `天敵引導` | 執行時產生 | HeronLevel（和停用中的 HeronGuideLines）共用 |
| 場景1.0 | `沼澤台詞` | 執行時產生 | SwampVitality 的三句、MissionEndSequence 的完成句（兩個元件的 lineRunner 都指向這裡） |
| 場景1.0 | `沼澤死亡引導` | `SwampDeathGuideScript.asset` | 沼澤死亡 |
| 場景1.0 | `失溫引導` | `ColdDeathGuideScript.asset` | 地洞失溫死亡（地洞目前停用，見 level-flow 改版） |

四份 GuideScript 資產的 `defaultSpeaker` 都是空的，所以 `LineInfo.text` 不會有「AI：」這種前綴。

### 3.2 來源清單

| # | 來源 | 檔案／位置 | 台詞存在哪 | 句數（可配音） |
|---|---|---|---|---|
| A | 實驗室教學 | `Assets/Scripts/Guide/LabGuideScript.asset`（11 步） | ScriptableObject | 主台詞 17 頁＋完成句 1＋條件提示 6 ＝ **24**（另有操作說明 2 段） |
| B | 場景1 主引導 | `Assets/Scripts/Guide/Scene1GuideScript.asset`（10 步，2 步是空的） | ScriptableObject | **8** |
| C | 沼澤死亡 | `Assets/Scripts/Swamp/SwampDeathGuideScript.asset` | ScriptableObject | **1** |
| D | 地洞失溫死亡 | `Assets/Scripts/CaveCold/ColdDeathGuideScript.asset` | ScriptableObject | **1**（地洞停用中） |
| E | 天敵關 | `Assets/Scripts/HeronLevel.cs:139–332`，`Say()` 在 `:1618–1638` | 序列化欄位；**場景1.0 / GameObject `天敵關` 上的值為準** | 17 個欄位、**16 句不同**（`filledLine` = `blockedLine`） |
| F | 瞄準提示 | `Assets/Scripts/HeronAimHint.cs:32, 71, 72`，經 `HeronLevel.SayLine()`（`:1621`） | 序列化欄位；場景1.0 / `瞄準提示(半透明舌頭)` | **3** |
| G | 天敵台詞（舊） | `Assets/Scripts/Guide/HeronGuideLines.cs:25–29` | 序列化欄位；場景1.0 / `天敵引導`（**元件停用**） | **5**（目前不會出現） |
| H | 沼澤 | `Assets/Scripts/Swamp/SwampVitality.cs:64–66`，`Say()` `:515` | 序列化欄位；場景1.0 / `沼澤活力` | **3** |
| I | 任務結束 | `Assets/Scripts/Swamp/MissionEndSequence.cs:37` | 序列化欄位；場景1.0 / `任務結束` | **1**（`endText` 另外直接寫 UI，見 7.2） |
| J | 地面校準提醒 | `Assets/Scripts/Guide/GuideGroundReminder.cs:9`，`runner.SetExtraInstruction()` | 序列化欄位；場景1.0 的 prefab 覆寫值 | 1（操作說明類，**不會發 `LineChanged`**） |
| K | 量測維持姿勢 | `Assets/Scripts/Guide/GuideExpansionRelay.cs:70`，`SetExtraInstruction()` `:309` | 序列化欄位；實驗室 / `GuideRelays` | 1（同上，不發 `LineChanged`） |

**總數**：目前會出現、適合配音的 **57 句**（A 24 + B 8 + C 1 + D 1 + E 16 + F 3 + H 3 + I 1）。
加上停用中的 HeronGuideLines 5 句 = 62；再加操作說明類 4 段（實驗室 2 段、J、K）最多 66。

### 3.3 逐句列表

> 引號裡的 `\n` 是換行，`　` 是全形空白，`||` 是分頁（配音時每一頁一個檔）。

#### A. `LabGuideScript.asset`（實驗室）

| 步 | note | 前進 | 台詞 |
|---|---|---|---|
| 1 | 任務說明 | 繼續（2 頁） | p1「我們正要前往 Nova7 星球\n之前的研究團隊在那裡遺失了重要的機密資料」 p2「在你出發之前\n你需要了解在那裡生存的必要技能」 |
| 2 | 植入基因 | 繼續 | 「為了讓你能在外星成功生存\n我們已在你身上植入各種蜥蜴的特殊基因」 |
| 3 | 地面校準 | 等 `ground_calibrated` | 「為了適應外星的重力場\n現在我們要調整你的表皮質量」　操作說明「一隻手放在你要爬行的高度\n另一隻手碰「校準地面」」　完成句「調整完成」 |
| 4 | 舌頭捕捉獵物 | 繼續 | 「現在試著用舌頭捕捉獵物\n牠們是你在外星重要的生存資源」 |
| 5 | 舌頭拉動身體 | 等 `tongue_pulled` 或繼續（4 頁），完成後停 2.5 秒 | p1「你強大的舌頭也能拉動你的身體\n需要快速移動時很實用」 p2「對著吹龍吹氣\n讓舌頭黏住發光的點」 p3「等圓圈填滿就黏穩了\n黏穩後　雙手一起往後拉　把自己拉過去」 p4「現在測試用舌頭拉動你的身體」　操作說明「對著吹龍吹氣，讓舌頭黏住發光的點，等圓圈填滿\n→ 雙手一起往後拉」 |
| 6 | 膨脹技能 | 繼續（2 頁） | p1「透過角蜥的基因\n你現在擁有膨脹的技能」 p2「遭遇未知天敵時　雙手握拳　張開你的雙臂\n膨脹身體來獲得短暫的防禦能力」 |
| 7 | 量測：手肘合起 | 等 `calib_closed_done`（2 頁） | p1「為了配合外星的特殊重力場\n我們要調整你的身體膨脹係數」 p2「現在雙手併攏　手肘夾緊身體\n我們來量測你的身體尺寸」　條件提示：`calib_hands_apart`「請配合量測\n雙手要靠在一起」、`calib_elbows_open`「請配合量測\n手肘也要併攏」、`calib_moving`「請保持不動\n雙手靠近就好　不用碰在一起」 |
| 8 | 量測：手肘張開 | 等 `calib_open_done` | 「接著把手臂和手肘張開到最大」　條件提示：`calib_moving`／`calib_not_posed`「請配合量測\n把手臂和手肘張開到最大」、`elbow_not_open`「請配合量測\n手肘也要往外張開到最大」 |
| 9 | 膨脹練習（台詞未定） | 繼續 | 主台詞**空的**　條件提示：`elbow_not_open`「記得把手肘完全張開\n才能激發角蜥的膨脹能力」 |
| 10 | 噴射殭屍 | 繼續（2 頁） | p1「科學團隊在你身上開發了噴射殭屍技能\n被你捕食的獵物殘骸會變成具有腐蝕性的強大武器」 p2「按下按鈕啟動噴射\n噴出致命的殭屍殘骸」 |
| 11 | 出任務 | 繼續 → 結束後漸黑換場景 | 「你已經知道必備的生存技能\n可以出任務了」 |

#### B. `Scene1GuideScript.asset`（場景1）

| 步 | 前進 | 台詞 |
|---|---|---|
| 1 | 3 秒（`hideSpeaker`） | 「現在你在 Nova7」 |
| 2 | 6 秒 | 「你已經到了外星\n請努力找回我們的機密資料」 |
| 3 | 等 `ant_goal_reached`（acceptEarly） | 「先補充體力\n用舌頭吃掉 5 隻螞蟻」 |
| 4 | 等 `ant_goal_done`（acceptEarly） | 「體力補充完成！\n傳送點已經開啟\n走進傳送點或地洞前往實驗室」 |
| 5 | 6 秒 | 「現在去實驗室找我們要的機密資料」 |
| 6 | 等 `drive_seen` | （空的，看不見） |
| 7 | 5 秒 | 「那塊硬碟就是我們要的資料！」 |
| 8 | 等 `drive_eaten` | （空的，看不見） |
| 9 | 4 秒 | 「成功取得資料\n準備返航」 |
| 10 | 6 秒 | 「從另一側的窗戶爬出\n太空船在那個方向」 |

#### C／D. 死亡

- `SwampDeathGuideScript.asset`：「你的身體活力已經耗盡\n無法移動」（等 `swamp_retry` 或繼續）
- `ColdDeathGuideScript.asset`：「你的身體已經失溫\n無法移動」（等 `cold_retry` 或繼續）

#### E. `HeronLevel.cs`（場景1.0 / `天敵關` 的值；`lineSeconds` 場景值 4、`stunLineSeconds` 4、`betweenLineSeconds` 6）

| 欄位 | 場景值 | 什麼時候說（呼叫處） |
|---|---|---|
| `warningLine` | 「小心，天敵來了！」 | 第一次遭遇開始 `:723` |
| `againLine` | 「小心，天敵又來了！」 | 第二次遭遇 `:618`、`:643` |
| `targetLine` | 「噴射殘骸到標靶上！」⚠️ 程式預設是「把螞蟻殘骸吹到天敵頭上的標靶！」，**場景值不同，以場景為準** | 標靶段 `:769`、慢動作到底 `:1391`、`HeronAimHint.cs:345` 收起提示時換回 |
| `windupLine` | 「雙手握拳，張開雙臂，讓身體膨脹！」 | 天敵準備啄 `:962`、`:1408` |
| `timingWindupLine` | 「看準天敵啄下來的瞬間，雙手握拳張開雙臂膨脹！」 | 時機模式才用 `:1407`（目前進實驗室前預設關） |
| `tooCloseLine` | 「來不及了，準備膨脹防禦！」 | 天敵太近 `:589`；標靶時間到 `:596` |
| `blockedLine` | 「成功防禦！天敵暫時失去攻擊能力」 | `:987`、`:1250` |
| `filledLine` | 「成功防禦！天敵暫時失去攻擊能力」（**和 blockedLine 一模一樣**） | 經 `Defended(why, line)` `:900` |
| `perfectLine` | 「完美防禦！快用舌頭打標靶！」 | 時機模式 `:982`、`:987` |
| `counterLine` | 「擋下了！快用舌頭打標靶！」 | `:982`（`counterBeforeLab` 開時） |
| `counterFailLine` | 「沒打到，天敵又要啄了！」 | `:1240`、`:1250` |
| `betweenLine` | 「趁現在爬進實驗室！」 | 成功防禦後延遲 `:605` |
| `stunLine` | 「你被天敵攻擊了，暫時動不了！快膨脹保護自己！」 | 被啄中 `:1049` |
| `freezeLine` | 「身體僵住了！」 | 被定住時 `:555`，**每 6 秒可以重複一次**，每次只顯示 2 秒 |
| `postLabStartLine` | 「小心，天敵追出來了！」 | 出實驗室 `:1289` |
| `postLabCounterLine` | 「天敵衝過來了！用舌頭打標靶！」 | `:1401` |
| `postLabDoneLine` | 「天敵被打跑了！」 | `:1309` |

#### F. `HeronAimHint.cs`（場景1.0 / `瞄準提示(半透明舌頭)`）

`introLine`「噴射功能已開啟，使用它攻擊天敵」、`hintLine`「移動到正確角度才打得到」、`weakLine`「吹大力一點」。`SayOnce()`（`:357`）同一句不重複送；顯示秒數 = 標靶剩下的秒數（`TargetSecondsLeft`，執行時才知道）。

#### G. `HeronGuideLines.cs`（停用中）

`zoneLine`「天敵正在逼近\n趕快跑」、`approachLine`「糟糕！有不明生物靠近\n我們最好離遠一點」、`nearLine`「我們逃不掉了\n可以嘗試噴射殘骸拖慢他的速度」、`attackLine`「膨脹自己的身體防禦！」、`stunLine`「不明生物因為殘骸毒素發作\n暫時無法攻擊\n趁現在趕快離開」。

#### H. `SwampVitality.cs`（場景1.0 / `沼澤活力`，`lineSeconds` 6）

`enterLine`「你現在陷入沼澤\n身體活力開始下降\n抓住樹枝離開沼澤」、`branchLine`「樹現在也在下沉了\n趕緊到下一棵樹」、`leaveLine`「成功離開沼澤\n太空船就在前方\n趕快回去」。

#### I. `MissionEndSequence.cs`（場景1.0 / `任務結束`，`lineSeconds` 4）

`completeLine`「你成功完成任務\n準備返航」。

#### J／K. 操作說明類（不經 `LineChanged`）

- `GuideGroundReminder.reminder`（場景1.0 覆寫值）：「一隻手放在要爬行的高度，另一隻手碰「校準地面」」
- `GuideExpansionRelay.holdText`（實驗室 / `GuideRelays`）：「請維持這個姿勢」

---

## 4. 台詞文字的特殊狀況

### 4.1 rich text 標籤

- **台詞本身（四份資產、所有序列化欄位）都沒有** `<color>`、`<b>`、`<size>` 等標籤。
- 標籤是**顯示時才加上去**的：`GuideSubtitle.Refresh()`（`GuideSubtitle.cs:308–329`）把主台詞、提示、操作說明各包成 `<color=#RRGGBBAA>…`，操作說明再加 `<size=NN%>`。`LineInfo.text` 拿到的是**還沒加標籤**的字串（`MainText` / `HintText`），可以直接當檔名對照用。
- 其他有標籤、但不經過 GuideRunner 的：`StageManager.cs:543` `<color=#FFE066>`、`:560` `<size=70%>`（HUD，場景1 `showHud: 0`）；`HeronDeathScreen.cs:90` `<mark=#…>`。
- 要注意的特殊字元：`\n` 換行、`　` 全形空白（實驗室第 5、6、7 步）、`→`（第 5 步操作說明）、`「」`。

### 4.2 執行時才插入的內容

- **GuideStep 的台詞文字沒有** `string.Format`、`$"..."`、`{0}`、數字、距離、玩家名稱。
- 但有**執行時才決定的部分**：
  - **選哪一句**：`HeronLevel.cs:982` `perfect ? perfectLine : counterLine`、`:1250` `ok ? blockedLine : counterFailLine`、`:1407` `timingThisBite ? timingWindupLine : windupLine`、`HeronAimHint.cs:237` `introShowing ? introLine : (reachable ? hintLine : weakLine)`。
  - **顯示秒數**：`HeronLevel.cs:1391` `Mathf.Max(lineSeconds, phaseEndTime - Time.time)`、`:1408` `curStill`、`HeronAimHint` 用 `TargetSecondsLeft`。語音長度如果比這些秒數長，會被下一句蓋掉或被 `Cleared` 切掉。
  - **說話者前綴**：`GuideScript.Format()` 會在前面加「說話者＋分隔符號」。目前四份資產和所有執行時產生的 GuideScript 的說話者都是空的，所以沒有前綴。
- 有 `{0}` 的是**手臂面板**，不是引導台詞：`HeronWristPanel` `targetFormat`「標靶 {0}」、`windowFormat`「到窗戶 {0}」；`SwampVitalityWristPanel` `format`「活力 {0}」；`CaveColdWristPanel.cs:115`。

### 4.3 同一句在不同地方重複出現

| 文字 | 出現位置 |
|---|---|
| 「成功防禦！天敵暫時失去攻擊能力」 | `HeronLevel.filledLine` 和 `HeronLevel.blockedLine`（完全一樣） |
| 「噴射殘骸到標靶上！」 | `HeronLevel.targetLine`，由 HeronLevel 自己（`:769`、`:1391`）和 `HeronAimHint.cs:345` 重複送出 |
| 「身體僵住了！」 | 同一個欄位，被定住時每 6 秒可以再說一次 |
| 「請配合量測\n把手臂和手肘張開到最大」 | 實驗室第 8 步的條件提示，`calib_moving` 和 `calib_not_posed` 共用同一句；量測失敗被拉回時也會重複 |
| 實驗室第 7 步最後一頁 | 量測失敗 `JumpTo(..., toLastPage: true)` 會再播一次 |
| 主引導當前那一步 | 沼澤／失溫死亡重來後 `JumpTo(原本那一步)` 會再播一次 |
| 相近但**不完全一樣** | 實驗室第 3 步操作說明「一隻手放在**你**要爬行的高度\n另一隻手碰「校準地面」」vs `GuideGroundReminder`「一隻手放在要爬行的高度，另一隻手碰「校準地面」」；場景1 第 9 步「成功取得資料\n準備返航」vs 任務結束「你成功完成任務\n準備返航」；「…用舌頭打標靶！」三句（perfect／counter／postLabCounter）前半不同 |

### 4.4 偵錯或校準用的文字（不要配音）

這些**都不經過 GuideRunner**，配音時不會碰到，列出來確認：

| 文字 | 位置 |
|---|---|
| 「FIST ON / FIST off / GRIP ON / GRIP off」＋數值 | `ExpansionInput.cs:452`、`:494` |
| 「BLOW ON / BLOW OFF」 | `TongueTrigger.cs:172`（打包版唯一留著的偵錯字） |
| 麥克風 HUD（hiDb、門檻等數字） | `BlowMicDetector.cs:983`（兩個場景 `showHud: 0`） |
| 手部追蹤偵錯 | `HandInput.cs:476` |
| 手肘量測數字 | `ElbowProbeDisplay.cs:71` |
| 「SPRAY!」 | `SprayInput.cs:82` |
| 舌頭深度偵錯 | `TongueDepthDebug.cs:139` |
| 天敵狀態標籤 | `HeronThreat.cs:1697` `LabelText()` |
| 射程檢查「OK:全力打得到標靶 3.53(…)」 | `HeronLevel.rangeCheckInfo`，只在 Inspector 顯示 |
| 錄音測試步驟 | `MicRecorder.cs:339–418`（只在 MicTest 場景） |
| 「請維持這個姿勢」＋進度條 | `GuideExpansionRelay` 操作說明（量測中顯示；要不要配音請自己決定，它不發 `LineChanged`） |

---

## 5. 麥克風和吹氣偵測

### 5.1 誰在用

`BlowMicDetector` 放在**實驗室和場景1.0**（兩個場景的參數都是預設值，見下表）。使用者：

- `TongueTrigger.cs:313` — 閘門開 → 舌頭伸出，長度跟著 `BlowLevel01`
- `TonguePull.cs:653` — 吹氣黏住（舌頭拉動身體）
- `DataDriveEat.cs:536` — 吃硬碟要吹
- `Assets/AntLaunch/MicBlowSource.cs:49` — 噴射螞蟻殘骸（`IsBlowing` ＋ 力道 `BlowLevel01`）

### 5.2 門檻怎麼決定

每約 50 ms 對最近 2048 個取樣做 FFT，算三個值：

- `hiDb`：12–17 kHz 能量（吹龍的哨音約 14 kHz）
- `loDb`：100–4000 Hz 能量（說話）
- `TonalDb`：8–20 kHz 裡最強那一格比中位數高幾 dB（純音高、嘶聲低）

開閘門條件（`BlowMicDetector.cs:415–418`），連續成立 `onsetSeconds` 才開：

```
ThresholdDb = max(absThresholdDb, NoiseFloorDb + marginDb)
hiDb > (閘門開著 ? ThresholdDb − holdMarginDb : ThresholdDb)
且 hiDb − loDb > ratioDb
且 最近 tonalWindowSeconds 內 TonalDb 最大值 > tonalThresholdDb
```

| 參數 | 值（兩個場景相同） | 說明 |
|---|---|---|
| `absThresholdDb` | −55 | 絕對門檻（2026-11-21 實測） |
| `marginDb` | 15 | 要比底噪高多少 |
| `ratioDb` | 0 | hi − lo（原本 8，11-30 降成 0） |
| `tonalThresholdDb` | 28 | 吹龍 27～41、用力吹氣 17～24 |
| `onsetSeconds` / `releaseSeconds` | 0.1 / 0.3 | |
| `holdMarginDb` | 10 | 開著時門檻降 10 dB |
| `maxOpenSeconds` / `rearmQuietSeconds` | 10 / 0.5 | 卡住保護 |
| 底噪 | 最近 5 秒 hiDb 的第 20 百分位，平滑 1 秒，**只在閘門關閉時更新**（`:414`） | |

### 5.3 有沒有校準流程

**沒有給玩家的麥克風校準流程。** 只有自動底噪追蹤（上面那條），加上偵錯用：按住左手食指扳機＋X 循環切換 `absThresholdDb`（−35／−40／−45／−50／−55）。
（實驗室的「校準」是**地面校準**和**膨脹手肘量測**，和麥克風無關。）

### 5.4 哪些 GuideStep 在等玩家吹氣

| 台詞 | 檔案 | 怎麼等 |
|---|---|---|
| 實驗室第 4 步「現在試著用舌頭捕捉獵物…」 | `LabGuideScript.asset` | 叫玩家吹（伸舌頭），但**只能靠繼續前進**，沒有事件 |
| 實驗室第 5 步 p2「對著吹龍吹氣\n讓舌頭黏住發光的點」～p4 | `LabGuideScript.asset` | 等 `tongue_pulled`（吹氣黏住＋雙手往後拉） |
| 實驗室第 10 步 p2「按下按鈕啟動噴射\n噴出致命的殭屍殘骸」 | `LabGuideScript.asset` | 繼續（噴射本身要吹） |
| 場景1 第 3 步「先補充體力\n用舌頭吃掉 5 隻螞蟻」 | `Scene1GuideScript.asset` | 等 `ant_goal_reached`（吹氣伸舌頭吃） |
| 場景1 第 8 步（看不見）吃硬碟 | `Scene1GuideScript.asset` | 等 `drive_eaten`（`DataDriveEat` 要吹） |
| 「噴射殘骸到標靶上！」、「噴射功能已開啟…」、「吹大力一點」、「移動到正確角度才打得到」 | `HeronLevel.cs` / `HeronAimHint.cs` | 天敵關計時台詞，玩家要吹氣噴射 |
| 「快用舌頭打標靶！」三句、「天敵衝過來了！用舌頭打標靶！」 | `HeronLevel.cs` | 吹氣伸舌頭打 |

### 5.5 播音效時有沒有保護措施

**沒有。** `BlowMicDetector.cs` 完全沒有參考 AudioSource／AudioListener，也沒有「正在播音效就暫停或提高門檻」的邏輯。唯一相關的是：

- 底噪只在閘門關時更新、取第 20 百分位：持續的背景聲會把門檻慢慢墊高，**短促的聲音不會**。
- 尖銳度條件：嘶聲類（說話的ㄙ、ㄕ）不容易過。
- **沒驗證過的部分**：Quest 3 的麥克風擷取有沒有系統回音消除（Unity `Microphone` 在 Quest 上用哪個輸入來源）、喇叭播放的聲音會不會進到麥克風。另外 `HeronSfx` 的「天敵出現」是方波（523/392 Hz），奇次諧波會落在 12–17 kHz，理論上有尖銳的峰；**沒有實測過會不會誤開閘門**。配音錄音如果有高頻嘶聲或混了音效，建議上頭盔用 `blowlog` 確認。

### 5.6 `Assets/Scripts/BlowMicDetector.cs`（完整原始碼，1005 行）

```csharp
using System;
using System.IO;
using System.Text;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
#if UNITY_ANDROID
using UnityEngine.Android;
#endif

// 麥克風吹龍偵測：吹龍的聲音集中在 12–17 kHz（峰值約 14 kHz），說話在 4 kHz 以下。
// 每約 50 ms 對最近 2048 個取樣做 FFT（Hann 窗），算 hiDb（12–17 kHz）與 loDb（100–4000 Hz），
// hiDb 夠高、而且比 loDb 高，持續 onsetSeconds 才開閘門；不成立後再等 releaseSeconds 才關。
// 門檻只在一支吹龍、安靜房間調過，噪音環境沒驗證，全部可在 Inspector 調。
//
// 頭盔內（都要先按住修飾鍵，預設左手食指扳機）：Y = HUD 開/關，X = 循環切換 absThresholdDb，
// 左手握把 = 循環切換舌頭的 LengthSource。按住修飾鍵時，ExpansionInput 的 X 校準、LizardLocomotion 的 Y 視角重設與左握把抓地會跳過。
// 卡住保護：閘門連續開超過 maxOpenSeconds 就強制關（底噪不動），安靜 rearmQuietSeconds 後才能再開。
// 紀錄：persistentDataPath/BlowLogs/blowlog_日期_時間.csv（每 0.05 秒一行）
//       與 blowevents_日期_時間.csv（每次閘門開→關一行：開的時間、深度第一次看到長條的時間、差多少）。
// 掛在任一物件上（建議 TonguePivot，和 TongueTrigger 同物件）。tongue / depthProbe 留空會自己找。
public class BlowMicDetector : MonoBehaviour
{
    [Header("麥克風")]
    public int requestedSampleRate = 48000;

    [Header("頻帶（Hz）")]
    public float hiBandMin = 12000f;
    public float hiBandMax = 17000f;
    public float loBandMin = 100f;
    public float loBandMax = 4000f;

    [Header("判斷「有在吹」")]
    [Tooltip("hiDb 至少要超過這個絕對門檻（dBFS）")]
    public float absThresholdDb = -55f;   // 2026-11-21 實測：吹龍的 hiDb 多在 -40 ~ -55，-45 會漏掉一半
    [Tooltip("hiDb 至少要比底噪高這麼多（dB）")]
    public float marginDb = 15f;
    [Tooltip("hiDb - loDb 要大於這個（dB）。用來擋說話")]
    // 2026-11-30：8 → 0。尖銳度已經擋掉吹氣和「ㄈ」，hi-lo 8 反而擋到低音較大的吹龍（嘴沒含緊漏氣時 hi-lo 只有 0~9）。
    // 三次錄音模擬：吹龍覆蓋率 75% → 82%，誤開沒有增加；降到 -5 開始多出誤開
    public float ratioDb = 0f;
    [Tooltip("尖銳度：8~20 kHz 裡最強那一點比中位數強幾 dB。吹龍是純音（很尖），吹氣、發「f」的音是嘶聲（不尖）。" +
             "最近 tonalWindowSeconds 內只要有一次超過這個值就算通過。0 = 不檢查。" +
             "2026-11-21 實測：吹龍多在 27~41，用力吹氣 17~24")]
    public float tonalThresholdDb = 28f;
    [Tooltip("尖銳度看最近幾秒內的最大值（吹的開頭、結尾偶爾不夠尖，不要因此重新計時）")]
    public float tonalWindowSeconds = 0.15f;
    [Tooltip("條件連續成立超過幾秒才開閘門")]
    public float onsetSeconds = 0.1f;
    [Tooltip("條件不成立後再等幾秒才關閘門（吹龍停吹後要時間彈回去）")]
    public float releaseSeconds = 0.3f;
    [Tooltip("閘門已經開著時，hiDb 只要高於「門檻 − 這個值」就不關（開門難、維持容易）。尖銳度和 hi-lo 條件不變。" +
             "2026-11-21 實測：輕輕長吹時吹龍聲在 -54 ~ -62 徘徊，門檻 -55 會一直斷掉；10 dB 時兩口長吹都整口連續，吹氣誤開沒增加")]
    public float holdMarginDb = 10f;
    [Tooltip("卡住保護：閘門連續開超過幾秒就強制關閉，之後要先安靜一下才能再開（底噪不動）。0 = 不限制（注意：正常連續吹超過這個時間也會被切斷）")]
    public float maxOpenSeconds = 10f;   // 2026-11-21 實測有一口氣連續吹 4.6 秒，5 秒太短
    [Tooltip("卡住保護後，hiDb 要連續低於門檻幾秒才能再開閘門")]
    public float rearmQuietSeconds = 0.5f;
    [Tooltip("修飾鍵 + X 循環切換的 absThresholdDb 預設值")]
    public float[] absThresholdPresets = { -35f, -40f, -45f, -50f, -55f };

    [Header("底噪")]
    [Tooltip("取最近幾秒的 hiDb 來算底噪（只在閘門關閉時更新）")]
    public float noiseWindowSeconds = 5f;
    [Tooltip("底噪取最近 hiDb 由小排到大的第幾 %（0.5 = 中位數）。2026-11-21 實測：用中位數時，連續吹氣（閘門有擋掉）會把底噪從 -108 拉到 -52，門檻變 -37；改用 0.2 只看比較安靜的時候，一陣一陣的聲音就不會算進去，一直存在的背景聲照樣量得到")]
    [Range(0f, 1f)] public float noiseFloorPercentile = 0.2f;
    [Tooltip("底噪往目標值靠近的時間常數（秒），越大越慢")]
    public float noiseFloorSmoothSeconds = 1f;

    [Header("BlowLevel01")]
    [Tooltip("hiDb 從「維持門檻」到「維持門檻 + 這個值」對應到 0 → 1（預設 -65 ~ -35）")]
    public float levelRangeDb = 30f;
    [Tooltip("BlowLevel 變大時的平滑時間常數（秒）")]
    public float levelAttackSeconds = 0.05f;
    [Tooltip("BlowLevel 變小時的平滑時間常數（秒）")]
    public float levelReleaseSeconds = 0.25f;

    [Header("連動（留空自動找）")]
    public TongueTrigger tongue;
    public BlowoutDepthProbe depthProbe;

    [Header("HUD")]
    [Tooltip("中文字型。留空 = HUD 用英文。在編輯器裡會自動填 Assets/Fonts/NotoSansTC SDF.asset")]
    public TMP_FontAsset font;
    public bool showHud = true;
    [Tooltip("HUD 在眼睛前方幾公尺")]
    public float hudDistance = 1.2f;
    [Tooltip("HUD 比視線中心低幾公尺")]
    public float hudDrop = 0.3f;
    public bool enableControllerKeys = true;
    [Tooltip("偵錯按鍵（X 門檻、Y HUD、左握把 舌頭來源）要先按住這個鍵才有效。預設 = 左手食指扳機（FullTest 裡沒有其他程式用它）")]
    public OVRInput.Button modifierButton = OVRInput.Button.PrimaryIndexTrigger;
    public OVRInput.Controller modifierController = OVRInput.Controller.LTouch;

    [Header("紀錄")]
    public bool writeLog = true;
    public float logInterval = 0.05f;
    public float flushInterval = 2f;
    [Tooltip("把整段麥克風聲音存成 blowaudio_日期_時間.wav（單聲道 16-bit），之後可以離線換門檻重算。blowlog 的 wavSample 欄 = 那一刻錄到第幾個取樣")]
    public bool saveWav = true;
    [Tooltip("測試標記：按住右手 B = BLOW（正在吹）、按住右手 A = TILT（含著吹龍不吹），寫進 blowlog 的 mark 欄。只讀按鍵不攔截；注意 FullTest 裡 B = 地面校準、A = 遊戲結束後重新開始")]
    public bool logMarkers = true;

    [Header("Editor 測試（Link）")]
    [Tooltip("只在 Unity Editor 有效：按住空白鍵 = 在吹（IsBlowing、BlowLevel01 跟著變）。用 Link 測舌頭黏住、雙手往後拉時用；打包到頭盔不會有作用")]
    public bool editorSpaceKeyBlow = true;

    // ───── 輸出 ─────
    // 麥克風閘門本身（不含 Editor 空白鍵模擬）
    public bool GateOpen { get; private set; }
    float _micLevel01;
    float _keyLevel01;
    bool _keyHeld, _keyLogged;
    // 對外：麥克風閘門，或 Editor 裡按住空白鍵
    public bool IsBlowing => GateOpen || _keyHeld;
    public float BlowLevel01 => Mathf.Max(_micLevel01, _keyLevel01);
    public float HiDb { get; private set; } = -120f;
    public float LoDb { get; private set; } = -120f;
    // 這次分析的尖銳度，以及最近 tonalWindowSeconds 內的最大值（判斷用的是後者）
    public float TonalDb { get; private set; }
    public float TonalRecentMaxDb { get; private set; }
    public float ThresholdDb { get; private set; }
    // 閘門開著時用的較低門檻（ThresholdDb − holdMarginDb），BlowLevel 也從這裡開始算
    public float HoldThresholdDb => ThresholdDb - Mathf.Max(0f, holdMarginDb);
    public float NoiseFloorDb { get; private set; } = -120f;
    public bool MicRunning => _clip != null && Microphone.IsRecording(null);
    public int SampleRate => _sampleRate;
    public float LastGateOpenTime { get; private set; } = -1f;
    public float LastDepthFirstStripTime { get; private set; } = -1f;
    // 卡住保護後的「重新待命」：hiDb 連續低於門檻 rearmQuietSeconds 之前，閘門不能開
    public bool Rearming { get; private set; }
    // 修飾鍵（預設左手食指扳機）是否按住。ExpansionInput / LizardLocomotion 用它跳過 X / Y / 左握把的遊戲功能。
    // 場景裡沒有啟用中的 BlowMicDetector 時一律 false。
    // 每次讀取都直接查按鍵（不是存上一幀的值），所以不受各腳本 Update 先後順序影響。
    public static bool ModifierHeld =>
        s_active != null && s_active.enableControllerKeys && OVRInput.Get(s_active.modifierButton, s_active.modifierController);
    static BlowMicDetector s_active;

    // 目前啟用中的偵測器（沒有就是 null），給 DepthSnapshot 這類工具用
    public static BlowMicDetector Active => s_active;
    // blowlog 的 t 欄（從開紀錄起算的秒數），其他紀錄可以用它對齊
    public float LogTime => Time.time - _logStart;
    // 讓其他工具在 blowlog 的 event 欄記一筆（例如拍照編號）
    public void LogEvent(string e)
    {
        if (!string.IsNullOrEmpty(e)) AddEvent(e.Replace(',', ' '));
    }

    void OnEnable() { s_active = this; }
    void OnDisable() { if (s_active == this) s_active = null; }

    // 編輯器關掉 Domain Reload 時，上一次 Play 留下的 static 要清掉
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics() { s_active = null; }

    // ───── FFT ─────
    const int N = 2048;
    const float HopSeconds = 0.05f;
    readonly float[] _window = new float[N];
    readonly float[] _re = new float[N];
    readonly float[] _im = new float[N];
    readonly float[] _history = new float[N];   // 最近 N 個取樣（環狀）
    int _historyPos;
    float _powerRef;                             // 滿刻度正弦波在單側頻譜的能量和
    float[] _readBuf = new float[128];
    int _chunk = 128;

    AudioClip _clip;
    int _sampleRate;
    int _channels = 1;
    int _lastMicPos;
    int _pendingSamples;
    int _hopSamples;
    bool _permissionAsked;
    float _nextMicRetry;
    string _micError;

    // 閘門
    // 尖銳度
    float[] _tonalBins;
    readonly float[] _tonalHist = new float[20];
    int _tonalHead, _tonalCount;

    float _condTime;
    float _releaseTime;
    float _openTime;
    float _quietTime;
    float _stuckShownUntil = -1f;
    string _closeReason = "normal";

    // 底噪
    float[] _noiseHist;
    float[] _noiseSort;
    int _noiseCount, _noiseHead;
    bool _noiseInit;

    // 深度
    DepthStripDetector _strip;
    float _nextStripSearch;
    bool _prevStrip;
    float _stripRiseTime = -1f;
    float _gateOpenAt = -1f;
    float _depthFirstInGate = -1f;

    // 紀錄
    StreamWriter _log, _events;
    float _nextLogAt, _nextFlushAt, _logStart;
    string _pendingEvent;
    string _logDir, _stamp;

    // 原始錄音
    FileStream _wav;
    byte[] _wavBytes = new byte[256];
    readonly byte[] _wavHeader = new byte[44];
    long _wavSamples;
    int _wavRate;
    int _wavIndex;
    float _lastReadTime = -1f;
    readonly StringBuilder _sb = new StringBuilder(256);

    // HUD
    GameObject _hudRoot;
    Image _hudBg, _barFill;
    TextMeshProUGUI _hudText;
    bool _zh;
    static readonly Color GateOn = new Color(0.10f, 0.55f, 0.20f, 0.88f);
    static readonly Color GateOff = new Color(0.25f, 0.25f, 0.25f, 0.88f);

    void Start()
    {
#if UNITY_EDITOR
        if (font == null) font = UnityEditor.AssetDatabase.LoadAssetAtPath<TMP_FontAsset>(FontPath);
#endif
        _zh = font != null;
        if (tongue == null) tongue = FindAnyObjectByType<TongueTrigger>();
        if (depthProbe == null) depthProbe = FindAnyObjectByType<BlowoutDepthProbe>();

        for (int i = 0; i < N; i++)
            _window[i] = 0.5f * (1f - Mathf.Cos(2f * Mathf.PI * i / (N - 1)));
        double sumW2 = 0;
        for (int i = 0; i < N; i++) sumW2 += _window[i] * _window[i];
        // Parseval：振幅 1 的正弦波，單側頻譜 |X|² 總和 ≈ N · (0.5 · Σw²) / 2
        _powerRef = (float)(N * sumW2 / 4.0);

        int histLen = Mathf.Max(5, Mathf.RoundToInt(noiseWindowSeconds / HopSeconds));
        _noiseHist = new float[histLen];
        _noiseSort = new float[histLen];

        ThresholdDb = absThresholdDb;
        if (writeLog) OpenLogs();
        BuildHud();
    }

    // ───────────── 麥克風 ─────────────

    bool HasPermission()
    {
#if UNITY_ANDROID && !UNITY_EDITOR
        return Permission.HasUserAuthorizedPermission(Permission.Microphone);
#else
        return true;
#endif
    }

    void EnsureMic()
    {
        if (MicRunning) return;
        if (Time.unscaledTime < _nextMicRetry) return;
        _nextMicRetry = Time.unscaledTime + 2f;

        if (!HasPermission())
        {
#if UNITY_ANDROID && !UNITY_EDITOR
            // 和相機權限同時要時，系統可能吃掉其中一個對話框，所以沒拿到就每 2 秒再要一次（拒絕後系統不會再跳）
            Permission.RequestUserPermission(Permission.Microphone);
#endif
            _permissionAsked = true;
            _micError = _zh ? "沒有麥克風權限" : "No microphone permission";
            return;
        }
        if (Microphone.devices.Length == 0)
        {
            _micError = _zh ? "找不到麥克風" : "No microphone device";
            return;
        }

        _clip = Microphone.Start(null, true, 1, requestedSampleRate);
        if (_clip == null)
        {
            _micError = _zh ? "麥克風開不起來" : "Microphone.Start failed";
            return;
        }
        _sampleRate = _clip.frequency;
        _channels = Mathf.Max(1, _clip.channels);
        _hopSamples = Mathf.Max(1, Mathf.RoundToInt(_sampleRate * HopSeconds));
        _lastMicPos = 0;
        _pendingSamples = 0;
        // 找能整除 clip 長度的 chunk（48000 → 128）
        _chunk = 128;
        while (_chunk > 1 && _clip.samples % _chunk != 0) _chunk >>= 1;
        _readBuf = new float[_chunk * _channels];
        _micError = null;
        if (_sampleRate < 2f * hiBandMax)
            _micError = (_zh ? "取樣率太低：" : "Sample rate too low: ") + _sampleRate;
        Debug.Log($"[BlowMic] mic started rate={_sampleRate} ch={_channels} permissionAsked={_permissionAsked}");
        _lastReadTime = Time.unscaledTime;
        OpenWav();
    }

    // 從上次位置讀到現在的位置（環狀），放進 _history
    void ReadNewSamples()
    {
        int pos = Microphone.GetPosition(null);
        if (pos < 0) return;
        // 麥克風緩衝只有 1 秒：兩次讀取隔太久（載入、卡頓），中間的聲音會被蓋掉，wav 會少一段
        float now = Time.unscaledTime;
        if (_lastReadTime >= 0f && now - _lastReadTime > 0.9f)
            AddEvent($"mic_gap({now - _lastReadTime:F2}s)");
        _lastReadTime = now;
        int total = _clip.samples;
        int count = pos - _lastMicPos;
        if (count < 0) count += total;
        // 每次只讀整數個 chunk（chunk 整除 clip 長度，所以一個 chunk 不會跨過結尾），剩下的下個 frame 再讀
        count -= count % _chunk;
        if (count <= 0) return;

        for (int done = 0; done < count; done += _chunk)
        {
            _clip.GetData(_readBuf, _lastMicPos);   // GetData 會讀滿整個陣列，所以陣列長度固定 = chunk
            for (int i = 0; i < _chunk; i++)
            {
                _history[_historyPos] = _readBuf[i * _channels];
                _historyPos = (_historyPos + 1) % N;
            }
            WriteWavChunk();
            _lastMicPos = (_lastMicPos + _chunk) % total;
        }
        _pendingSamples += count;
    }

    // ───────────── 每 frame ─────────────

    void Update()
    {
        HandleKeys();
        EnsureMic();

        if (MicRunning)
        {
            ReadNewSamples();
            if (_hopSamples > 0 && _pendingSamples >= _hopSamples)
            {
                int hops = _pendingSamples / _hopSamples;
                _pendingSamples -= hops * _hopSamples;
                // 卡頓時一次補好幾個 hop：只算最新的一個窗，但閘門計時用實際經過的時間
                Analyze(hops * _hopSamples / (float)_sampleRate);
            }
        }
        else if (GateOpen)
        {
            SetGate(false);
        }

        UpdateEditorKeyBlow();
        UpdateDepthEvents();
        WriteLogRow();
        RefreshHud();
    }

    // Editor 專用：按住空白鍵模擬吹氣（不經過麥克風閘門，不寫閘門事件）
    void UpdateEditorKeyBlow()
    {
        bool held = false;
#if UNITY_EDITOR && ENABLE_INPUT_SYSTEM
        var kb = UnityEngine.InputSystem.Keyboard.current;
        held = editorSpaceKeyBlow && kb != null && kb.spaceKey.isPressed;
#endif
        _keyHeld = held;
        float target = held ? 1f : 0f;
        float tau = target > _keyLevel01 ? levelAttackSeconds : levelReleaseSeconds;
        float k = tau <= 0f ? 1f : 1f - Mathf.Exp(-Time.deltaTime / tau);
        _keyLevel01 = Mathf.Lerp(_keyLevel01, target, k);
        if (!held && _keyLevel01 < 0.01f) _keyLevel01 = 0f;
        if (held && !_keyLogged)
        {
            _keyLogged = true;
            Debug.Log("[BlowMic] Editor：空白鍵模擬吹氣（editorSpaceKeyBlow，打包後無效）");
        }
    }

    void Analyze(float dt)
    {
        for (int i = 0; i < N; i++)
        {
            _re[i] = _history[(_historyPos + i) % N] * _window[i];
            _im[i] = 0f;
        }
        Fft(_re, _im);

        HiDb = BandDb(hiBandMin, hiBandMax);
        LoDb = BandDb(loBandMin, loBandMax);
        TonalDb = Tonality(8000f, 20000f);
        // 最近 tonalWindowSeconds 的尖銳度最大值
        int keep = Mathf.Clamp(Mathf.RoundToInt(tonalWindowSeconds / HopSeconds), 1, _tonalHist.Length);
        _tonalHist[_tonalHead] = TonalDb;
        _tonalHead = (_tonalHead + 1) % _tonalHist.Length;
        if (_tonalCount < _tonalHist.Length) _tonalCount++;
        float tmax = float.MinValue;
        for (int i = 1; i <= Mathf.Min(keep, _tonalCount); i++)
            tmax = Mathf.Max(tmax, _tonalHist[(_tonalHead - i + _tonalHist.Length) % _tonalHist.Length]);
        TonalRecentMaxDb = tmax;

        // 底噪：閘門關閉時才更新
        if (!GateOpen) PushNoise(HiDb, dt);
        ThresholdDb = Mathf.Max(absThresholdDb, NoiseFloorDb + marginDb);

        // 開門要過 ThresholdDb；已經開著只要過 HoldThresholdDb
        bool cond = HiDb > (GateOpen ? HoldThresholdDb : ThresholdDb) && (HiDb - LoDb) > ratioDb
                    && (tonalThresholdDb <= 0f || TonalRecentMaxDb > tonalThresholdDb);
        if (Rearming)
        {
            // 卡住保護後：要先安靜一段時間才能再開
            _condTime = 0f;
            if (HiDb < ThresholdDb)
            {
                _quietTime += dt;
                if (_quietTime >= rearmQuietSeconds)
                {
                    Rearming = false;
                    AddEvent("rearmed");
                }
            }
            else _quietTime = 0f;
        }
        else if (cond)
        {
            _condTime += dt;
            _releaseTime = 0f;
            if (!GateOpen && _condTime > onsetSeconds) SetGate(true);
        }
        else
        {
            _condTime = 0f;
            if (GateOpen)
            {
                _releaseTime += dt;
                if (_releaseTime > releaseSeconds) SetGate(false);
            }
        }

        if (GateOpen)
        {
            _openTime += dt;
            if (maxOpenSeconds > 0f && _openTime > maxOpenSeconds) ForceClose();
        }

        float target = GateOpen ? Mathf.Clamp01((HiDb - HoldThresholdDb) / Mathf.Max(0.01f, levelRangeDb)) : 0f;
        float tau = target > _micLevel01 ? levelAttackSeconds : levelReleaseSeconds;
        float k = tau <= 0f ? 1f : 1f - Mathf.Exp(-dt / tau);
        _micLevel01 = Mathf.Lerp(_micLevel01, target, k);
    }

    // 尖銳度（dB）：頻帶裡最強那一格的能量 / 中位數。純音很高，嘶聲很低
    float Tonality(float fMin, float fMax)
    {
        float binHz = _sampleRate / (float)N;
        int k0 = Mathf.Max(1, Mathf.CeilToInt(fMin / binHz));
        int k1 = Mathf.Min(N / 2 - 1, Mathf.FloorToInt(fMax / binHz));
        int n = k1 - k0 + 1;
        if (n < 3) return 0f;
        if (_tonalBins == null || _tonalBins.Length < n) _tonalBins = new float[n];
        float peak = 0f;
        for (int k = k0; k <= k1; k++)
        {
            float p = _re[k] * _re[k] + _im[k] * _im[k];
            _tonalBins[k - k0] = p;
            if (p > peak) peak = p;
        }
        Array.Sort(_tonalBins, 0, n);
        float median = _tonalBins[n / 2];
        return 10f * Mathf.Log10((peak + 1e-20f) / (median + 1e-20f));
    }

    float BandDb(float fMin, float fMax)
    {
        float binHz = _sampleRate / (float)N;
        int k0 = Mathf.Max(1, Mathf.CeilToInt(fMin / binHz));
        int k1 = Mathf.Min(N / 2 - 1, Mathf.FloorToInt(fMax / binHz));
        if (k1 < k0) return -120f;
        double p = 0;
        for (int k = k0; k <= k1; k++) p += _re[k] * _re[k] + _im[k] * _im[k];
        return Mathf.Max(-120f, 10f * Mathf.Log10((float)(p / _powerRef) + 1e-12f));
    }

    void PushNoise(float db, float dt)
    {
        _noiseHist[_noiseHead] = db;
        _noiseHead = (_noiseHead + 1) % _noiseHist.Length;
        if (_noiseCount < _noiseHist.Length) _noiseCount++;

        float target = Percentile(_noiseHist, _noiseCount, noiseFloorPercentile);

        if (!_noiseInit || _noiseCount < 10)
        {
            NoiseFloorDb = target;   // 剛開始資料少，直接用
            _noiseInit = true;
        }
        else
        {
            float k = noiseFloorSmoothSeconds <= 0f ? 1f : 1f - Mathf.Exp(-dt / noiseFloorSmoothSeconds);
            NoiseFloorDb = Mathf.Lerp(NoiseFloorDb, target, k);
        }
    }

    // 由小排到大後第 p（0~1）位置的值
    float Percentile(float[] src, int count, float p)
    {
        if (count <= 0) return NoiseFloorDb;
        Array.Copy(src, _noiseSort, count);   // 兩個環狀陣列長度都和 _noiseSort 一樣
        Array.Sort(_noiseSort, 0, count);
        int i = Mathf.Clamp(Mathf.FloorToInt(Mathf.Clamp01(p) * count), 0, count - 1);
        return _noiseSort[i];
    }

    // 卡住保護：強制關閘門，底噪直接換成最近這段（含閘門開著的時候）hiDb 的中位數，進入重新待命
    // 卡住保護：強制關閘門，進入重新待命（hiDb 要先安靜 rearmQuietSeconds 才能再開）。
    // 不動底噪：2026-11-21 一口吹 5.1 秒觸發時，舊做法把底噪換成最近 5 秒的中位數（-108 → -24，門檻 -9），
    // 之後幾秒什麼都吹不開；改用第 20% 也是 -27（5 秒全是吹龍聲）。
    // 真正持續的噪音：閘門關著時底噪照常更新，幾秒內就會升到噪音的程度，門檻跟著提高，待命自然解除。
    void ForceClose()
    {
        AddEvent($"stuck_force_close(open {_openTime:F1}s floor {NoiseFloorDb:F1})");   // 不能有逗號（CSV）
        Debug.Log($"[BlowMic] 卡住保護：閘門開了 {_openTime:F1} 秒，強制關閉，底噪維持 {NoiseFloorDb:F1}");
        _closeReason = "stuck";
        SetGate(false);

        Rearming = true;
        _quietTime = 0f;
        _condTime = 0f;
        _stuckShownUntil = Time.time + 3f;
    }

    void SetGate(bool open)
    {
        GateOpen = open;
        _releaseTime = 0f;
        _openTime = 0f;
        float t = Time.time;
        if (open)
        {
            _gateOpenAt = t;
            LastGateOpenTime = t;
            // 深度在閘門開之前就已經看到長條：記長條開始的時間（差值會是負的 = 深度比較早）
            _depthFirstInGate = _prevStrip ? _stripRiseTime : -1f;
            if (_depthFirstInGate >= 0f) LastDepthFirstStripTime = _depthFirstInGate;
            AddEvent("gate_open");
        }
        else
        {
            AddEvent("gate_close");
            WriteGateEvent(_gateOpenAt, t, _depthFirstInGate, _closeReason);
            _closeReason = "normal";
            _gateOpenAt = -1f;
            _depthFirstInGate = -1f;
        }
    }

    void UpdateDepthEvents()
    {
        // 由 BlowoutDepthProbe 執行時建立，所以要一直找；場景裡沒有深度偵測（例如 MicTest）時每秒找一次就好
        if (_strip == null && Time.unscaledTime >= _nextStripSearch)
        {
            _nextStripSearch = Time.unscaledTime + 1f;
            _strip = FindAnyObjectByType<DepthStripDetector>();
        }
        bool found = _strip != null && _strip.HornFound;
        if (found && !_prevStrip)
        {
            _stripRiseTime = Time.time;
            AddEvent("depth_strip_on");
            if (GateOpen && _depthFirstInGate < 0f)
            {
                _depthFirstInGate = Time.time;
                LastDepthFirstStripTime = Time.time;
                AddEvent("depth_first_in_gate");
            }
        }
        _prevStrip = found;
    }

    // 原地 radix-2 FFT（長度須為 2 的次方）
    static void Fft(float[] re, float[] im)
    {
        int n = re.Length;
        for (int i = 1, j = 0; i < n; i++)
        {
            int bit = n >> 1;
            for (; (j & bit) != 0; bit >>= 1) j ^= bit;
            j ^= bit;
            if (i < j)
            {
                float t = re[i]; re[i] = re[j]; re[j] = t;
                t = im[i]; im[i] = im[j]; im[j] = t;
            }
        }
        for (int len = 2; len <= n; len <<= 1)
        {
            double ang = -2.0 * Math.PI / len;
            float wr = (float)Math.Cos(ang), wi = (float)Math.Sin(ang);
            int half = len >> 1;
            for (int i = 0; i < n; i += len)
            {
                float cr = 1f, ci = 0f;
                for (int k = 0; k < half; k++)
                {
                    int a = i + k, b = a + half;
                    float xr = re[b] * cr - im[b] * ci;
                    float xi = re[b] * ci + im[b] * cr;
                    re[b] = re[a] - xr; im[b] = im[a] - xi;
                    re[a] += xr; im[a] += xi;
                    float ncr = cr * wr - ci * wi;
                    ci = cr * wi + ci * wr;
                    cr = ncr;
                }
            }
        }
    }

    // ───────────── 按鍵 ─────────────

    void HandleKeys()
    {
        // 一定要按住修飾鍵才有效。按住時 ExpansionInput（X 校準）、LizardLocomotion（Y 視角重設、左握把抓地）會跳過
        if (!ModifierHeld) return;
        // 修飾鍵 + Y：HUD 開關
        if (OVRInput.GetDown(OVRInput.Button.Two, OVRInput.Controller.LTouch))
            showHud = !showHud;
        // 修飾鍵 + X：循環切換 absThresholdDb
        if (OVRInput.GetDown(OVRInput.Button.One, OVRInput.Controller.LTouch) && absThresholdPresets.Length > 0)
        {
            int nearest = 0;
            for (int i = 1; i < absThresholdPresets.Length; i++)
                if (Mathf.Abs(absThresholdPresets[i] - absThresholdDb) < Mathf.Abs(absThresholdPresets[nearest] - absThresholdDb))
                    nearest = i;
            absThresholdDb = absThresholdPresets[(nearest + 1) % absThresholdPresets.Length];
            AddEvent("abs_threshold_" + absThresholdDb.ToString("F0"));
        }
        // 修飾鍵 + 左手握把：循環切換舌頭來源
        if (tongue != null && OVRInput.GetDown(OVRInput.Button.PrimaryHandTrigger, OVRInput.Controller.LTouch))
        {
            int count = Enum.GetValues(typeof(TongueTrigger.LengthSource)).Length;
            tongue.lengthSource = (TongueTrigger.LengthSource)(((int)tongue.lengthSource + 1) % count);
            AddEvent("source_" + tongue.lengthSource);
        }
    }

    // ───────────── 紀錄 ─────────────

    void OpenLogs()
    {
        try
        {
            string dir = Path.Combine(Application.persistentDataPath, "BlowLogs");
            Directory.CreateDirectory(dir);
            string stamp = DateTime.Now.ToString("yyyyMMdd_HHmmss");
            _logDir = dir;
            _stamp = stamp;
            _log = new StreamWriter(Path.Combine(dir, $"blowlog_{stamp}.csv"), false, new UTF8Encoding(false), 65536);
            _log.WriteLine("t,hiDb,loDb,tonalDb,thresholdDb,noiseFloorDb,isBlowing,blowLevel,depthStrip,depthImageLength,depthLength01,tongueInput,tongueExtension,lengthSource,rearming,mark,wavSample,event");
            _events = new StreamWriter(Path.Combine(dir, $"blowevents_{stamp}.csv"), false, new UTF8Encoding(false), 4096);
            _events.WriteLine("gateOpen_t,gateClose_t,depthFirstStrip_t,depthMinusGate_s,closeReason");
            _logStart = Time.time;
            _nextLogAt = Time.unscaledTime;
            _nextFlushAt = Time.unscaledTime + flushInterval;
            Debug.Log("[BlowMic] log dir " + dir);
        }
        catch (Exception e)
        {
            Debug.LogError("[BlowMic] 無法開紀錄檔：" + e.Message);
            _log = null; _events = null;
        }
    }

    void AddEvent(string e)
    {
        _pendingEvent = string.IsNullOrEmpty(_pendingEvent) ? e : _pendingEvent + ";" + e;
    }

    float Rel(float t) => t < 0f ? -1f : t - _logStart;

    void WriteGateEvent(float open, float close, float depth, string reason)
    {
        if (_events == null || open < 0f) return;
        string d = depth >= 0f ? Rel(depth).ToString("F3") : "";
        string diff = depth >= 0f ? (depth - open).ToString("F3") : "";
        _events.WriteLine($"{Rel(open):F3},{Rel(close):F3},{d},{diff},{reason}");
    }

    void WriteLogRow()
    {
        if (_log == null) return;
        float now = Time.unscaledTime;
        if (now >= _nextLogAt)
        {
            _nextLogAt = Mathf.Max(_nextLogAt + logInterval, now);   // 掉幀時不補寫多行
            bool strip = _strip != null && _strip.HornFound;
            _sb.Clear();
            _sb.Append((Time.time - _logStart).ToString("F3")).Append(',')
               .Append(HiDb.ToString("F1")).Append(',')
               .Append(LoDb.ToString("F1")).Append(',')
               .Append(TonalDb.ToString("F1")).Append(',')
               .Append(ThresholdDb.ToString("F1")).Append(',')
               .Append(NoiseFloorDb.ToString("F1")).Append(',')
               .Append(IsBlowing ? 1 : 0).Append(',')
               .Append(BlowLevel01.ToString("F3")).Append(',')
               .Append(strip ? 1 : 0).Append(',')
               .Append(_strip != null ? _strip.ImageLength.ToString("F1") : "").Append(',')
               .Append(depthProbe != null ? depthProbe.Length01.ToString("F3") : "").Append(',')
               .Append(tongue != null ? tongue.RawInput.ToString("F3") : "").Append(',')
               .Append(tongue != null ? tongue.Extension.ToString("F3") : "").Append(',')
               .Append(tongue != null ? tongue.lengthSource.ToString() : "").Append(',')
               .Append(Rearming ? 1 : 0).Append(',')
               .Append(CurrentMark()).Append(',')
               .Append(_wav != null ? _wavSamples.ToString() : "").Append(',')
               .Append(_pendingEvent ?? "");
            _log.WriteLine(_sb.ToString());
            _pendingEvent = null;
        }
        if (now >= _nextFlushAt)
        {
            _nextFlushAt = now + flushInterval;
            _log.Flush();
            _events?.Flush();
            PatchWavHeader();
        }
    }

    // 按住右手 B = BLOW、右手 A = TILT（兩個都按算 BLOW）
    string CurrentMark()
    {
        if (!logMarkers) return "";
        if (OVRInput.Get(OVRInput.Button.Two, OVRInput.Controller.RTouch)) return "BLOW";
        if (OVRInput.Get(OVRInput.Button.One, OVRInput.Controller.RTouch)) return "TILT";
        return "";
    }

    void CloseLogs()
    {
        if (GateOpen) WriteGateEvent(_gateOpenAt, Time.time, _depthFirstInGate, "end");   // 結束時閘門還開著
        _log?.Flush(); _log?.Dispose(); _log = null;
        _events?.Flush(); _events?.Dispose(); _events = null;
        CloseWav();
    }

    void OnApplicationPause(bool paused)
    {
        if (paused) { _log?.Flush(); _events?.Flush(); PatchWavHeader(); }
    }

    // ───────────── 原始錄音 wav ─────────────

    void OpenWav()
    {
        if (!saveWav || _logDir == null) return;
        if (_wav != null)
        {
            // 麥克風重開：取樣率一樣就接著寫同一個檔（中間會少一段，event 欄有記），不一樣就開新檔
            if (_wavRate == _sampleRate) { AddEvent("mic_restart"); return; }
            CloseWav();
        }
        try
        {
            string name = $"blowaudio_{_stamp}" + (_wavIndex > 0 ? $"_{_wavIndex}" : "") + ".wav";
            _wavIndex++;
            _wav = new FileStream(Path.Combine(_logDir, name), FileMode.Create, FileAccess.Write, FileShare.Read, 65536);
            _wavRate = _sampleRate;
            _wavSamples = 0;
            WriteWavHeaderBytes();
            _wav.Write(_wavHeader, 0, 44);
            AddEvent("wav_start(" + name + ")");
            Debug.Log("[BlowMic] wav " + name + " rate=" + _wavRate);
        }
        catch (Exception e)
        {
            Debug.LogError("[BlowMic] 無法開 wav：" + e.Message);
            _wav = null;
        }
    }

    // 剛讀進 _readBuf 的 chunk（只取第一聲道）轉 16-bit 寫進 wav
    void WriteWavChunk()
    {
        if (_wav == null) return;
        int bytes = _chunk * 2;
        if (_wavBytes.Length < bytes) _wavBytes = new byte[bytes];
        for (int i = 0; i < _chunk; i++)
        {
            short v = (short)(Mathf.Clamp(_readBuf[i * _channels], -1f, 1f) * 32767f);
            _wavBytes[2 * i] = (byte)(v & 0xff);
            _wavBytes[2 * i + 1] = (byte)((v >> 8) & 0xff);
        }
        try
        {
            _wav.Write(_wavBytes, 0, bytes);
            _wavSamples += _chunk;
        }
        catch (Exception e)
        {
            Debug.LogError("[BlowMic] 寫 wav 失敗，停止錄音檔：" + e.Message);
            try { _wav.Dispose(); } catch { }
            _wav = null;
        }
    }

    void WriteWavHeaderBytes()
    {
        int dataLen = (int)Math.Min(int.MaxValue - 36, _wavSamples * 2);
        var h = _wavHeader;
        void Ascii(int at, string s) { for (int i = 0; i < 4; i++) h[at + i] = (byte)s[i]; }
        void I32(int at, int v) { h[at] = (byte)v; h[at + 1] = (byte)(v >> 8); h[at + 2] = (byte)(v >> 16); h[at + 3] = (byte)(v >> 24); }
        void I16(int at, int v) { h[at] = (byte)v; h[at + 1] = (byte)(v >> 8); }
        Ascii(0, "RIFF"); I32(4, 36 + dataLen); Ascii(8, "WAVE");
        Ascii(12, "fmt "); I32(16, 16); I16(20, 1); I16(22, 1);          // PCM、單聲道
        I32(24, _wavRate); I32(28, _wavRate * 2); I16(32, 2); I16(34, 16);
        Ascii(36, "data"); I32(40, dataLen);
    }

    // 定時把目前長度寫回檔頭：App 被直接關掉時，wav 最多只少最後幾秒，還是打得開
    void PatchWavHeader()
    {
        if (_wav == null) return;
        try
        {
            long end = _wav.Position;
            WriteWavHeaderBytes();
            _wav.Position = 0;
            _wav.Write(_wavHeader, 0, 44);
            _wav.Position = end;
            _wav.Flush();
        }
        catch (Exception e) { Debug.LogError("[BlowMic] 更新 wav 檔頭失敗：" + e.Message); }
    }

    void CloseWav()
    {
        if (_wav == null) return;
        PatchWavHeader();
        try { _wav.Dispose(); } catch { }
        _wav = null;
    }

    void OnDestroy()
    {
        CloseLogs();
        if (_clip != null) Microphone.End(null);
        if (_hudRoot != null) Destroy(_hudRoot);
    }

    // ───────────── HUD ─────────────

    void BuildHud()
    {
        Transform anchor = null;
        var rig = FindAnyObjectByType<OVRCameraRig>();
        if (rig != null) anchor = rig.centerEyeAnchor;
        if (anchor == null && Camera.main != null) anchor = Camera.main.transform;
        if (anchor == null) { Debug.LogWarning("[BlowMic] 找不到 CenterEyeAnchor，HUD 沒建立"); return; }

        // 世界座標 Canvas，1 單位 = 1 mm（跟著 rig 縮放，玩家看起來的大小不變），0.5 m × 0.3 m
        _hudRoot = new GameObject("BlowMicHUD", typeof(RectTransform));
        _hudRoot.layer = 2; // Ignore Raycast
        _hudRoot.transform.SetParent(anchor, false);
        _hudRoot.transform.localPosition = new Vector3(0f, -hudDrop, hudDistance);
        _hudRoot.transform.localRotation = Quaternion.identity;
        _hudRoot.transform.localScale = Vector3.one * 0.001f;
        var canvas = _hudRoot.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.WorldSpace;
        canvas.sortingOrder = 200;
        ((RectTransform)_hudRoot.transform).sizeDelta = new Vector2(500f, 300f);

        // 永遠畫在最前面，不被地面、牆擋住
        var uiMat = new Material(Canvas.GetDefaultCanvasMaterial());
        uiMat.SetInt("unity_GUIZTestMode", (int)UnityEngine.Rendering.CompareFunction.Always);
        uiMat.renderQueue = 4000;

        _hudBg = MakeImage("Background", _hudRoot.transform, GateOff, Vector2.zero, Vector2.one, uiMat);
        var barBack = MakeImage("LevelBar", _hudBg.transform, new Color(0f, 0f, 0f, 0.6f),
                                new Vector2(0.04f, 0.05f), new Vector2(0.96f, 0.13f), uiMat);
        _barFill = MakeImage("Fill", barBack.transform, new Color(0.4f, 1f, 0.4f, 1f),
                             Vector2.zero, new Vector2(0f, 1f), uiMat);

        var go = new GameObject("Text", typeof(RectTransform));
        go.layer = 2;
        go.transform.SetParent(_hudBg.transform, false);
        var rt = (RectTransform)go.transform;
        rt.anchorMin = new Vector2(0f, 0.15f); rt.anchorMax = new Vector2(1f, 1f);
        rt.offsetMin = new Vector2(16f, 0f); rt.offsetMax = new Vector2(-16f, -8f);
        _hudText = go.AddComponent<TextMeshProUGUI>();
        if (font != null) _hudText.font = font;
        _hudText.fontSize = 24;
        _hudText.enableAutoSizing = true;
        _hudText.fontSizeMax = 24;
        _hudText.fontSizeMin = 12;
        _hudText.alignment = TextAlignmentOptions.TopLeft;
        _hudText.textWrappingMode = TextWrappingModes.Normal;
        _hudText.richText = true;
        _hudText.raycastTarget = false;
        _hudText.color = Color.white;
        var tm = _hudText.fontMaterial;   // 產生實例，不改共用字型材質
        tm.SetFloat(ShaderUtilities.ShaderTag_ZTestMode, (float)UnityEngine.Rendering.CompareFunction.Always);
        tm.renderQueue = 4001;
    }

    static Image MakeImage(string name, Transform parent, Color color, Vector2 min, Vector2 max, Material mat)
    {
        var go = new GameObject(name, typeof(RectTransform));
        go.layer = 2;
        go.transform.SetParent(parent, false);
        var rt = (RectTransform)go.transform;
        rt.anchorMin = min; rt.anchorMax = max;
        rt.offsetMin = Vector2.zero; rt.offsetMax = Vector2.zero;
        var img = go.AddComponent<Image>();
        img.color = color;
        img.material = mat;
        img.raycastTarget = false;
        return img;
    }

    string ModifierLabel()
    {
        if (modifierButton == OVRInput.Button.PrimaryIndexTrigger && modifierController == OVRInput.Controller.LTouch)
            return _zh ? "左手食指扳機" : "L-trigger";
        return $"{modifierController} {modifierButton}";
    }

    void RefreshHud()
    {
        if (_hudRoot == null) return;
        if (_hudRoot.activeSelf != showHud) _hudRoot.SetActive(showHud);
        if (!showHud) return;

        _hudBg.color = IsBlowing ? GateOn : GateOff;
        var frt = _barFill.rectTransform;
        frt.anchorMax = new Vector2(Mathf.Clamp01(BlowLevel01), 1f);

        bool strip = _strip != null && _strip.HornFound;
        // 場景裡沒有舌頭 / 深度偵測（例如 MicTest）時顯示「無」
        string none = _zh ? "無" : "none";
        string src = tongue != null ? tongue.lengthSource.ToString() : none;
        string stripText = _strip == null ? none : (strip ? (_zh ? "有" : "YES") : (_zh ? "沒有" : "no"));
        bool blowOn = tongue == null || tongue.useDepth;
        bool stuck = Rearming || Time.time < _stuckShownUntil;
        string mod = ModifierLabel();
        string mark = CurrentMark();

        _sb.Clear();
        if (_zh)
        {
            _sb.Append($"<b>閘門 {(IsBlowing ? "開" : "關")}</b>   BlowLevel {BlowLevel01:F2}\n");
            _sb.Append($"hi {HiDb:F1} dB   lo {LoDb:F1} dB   差 {HiDb - LoDb:F1}\n");
            if (tonalThresholdDb > 0f) _sb.Append($"尖銳度 {TonalRecentMaxDb:F1}（要 > {tonalThresholdDb:F0}）\n");
            _sb.Append($"門檻 {ThresholdDb:F1}（abs {absThresholdDb:F0} / 底噪 {NoiseFloorDb:F1} + {marginDb:F0}）　維持 {HoldThresholdDb:F1}\n");
            _sb.Append($"舌頭來源 {src}   深度長條 {stripText}\n");
            if (logMarkers) _sb.Append($"標記 {(mark.Length > 0 ? $"<color=#FFFF60>{mark}</color>" : "無")}{(_wav != null ? $"   錄音 {_wavSamples / (float)Mathf.Max(1, _wavRate):F0} 秒" : "")}\n");
            if (!blowOn) _sb.Append("<color=#FFB040>吹龍偵測已關（左搖桿按下開啟）</color>\n");
            if (stuck) _sb.Append($"<color=#FFD020>卡住保護：閘門已強制關閉{(Rearming ? $"，等安靜 {rearmQuietSeconds:F1} 秒再開" : "")}</color>\n");
            if (!string.IsNullOrEmpty(_micError)) _sb.Append($"<color=#FF6060>{_micError}</color>\n");
            _sb.Append($"<size=70%>{(ModifierHeld ? "<color=#80FFFF>" : "")}按住 {mod} ＋　X 門檻　Y 隱藏 HUD　左握把 切換來源{(ModifierHeld ? "</color>" : "")}</size>");
        }
        else
        {
            _sb.Append($"<b>GATE {(IsBlowing ? "OPEN" : "closed")}</b>   level {BlowLevel01:F2}\n");
            _sb.Append($"hi {HiDb:F1} dB   lo {LoDb:F1} dB   diff {HiDb - LoDb:F1}\n");
            if (tonalThresholdDb > 0f) _sb.Append($"tonal {TonalRecentMaxDb:F1} (need > {tonalThresholdDb:F0})\n");
            _sb.Append($"thr {ThresholdDb:F1} (abs {absThresholdDb:F0} / floor {NoiseFloorDb:F1} + {marginDb:F0})  hold {HoldThresholdDb:F1}\n");
            _sb.Append($"source {src}   depth strip {stripText}\n");
            if (logMarkers) _sb.Append($"mark {(mark.Length > 0 ? $"<color=#FFFF60>{mark}</color>" : "-")}{(_wav != null ? $"   rec {_wavSamples / (float)Mathf.Max(1, _wavRate):F0}s" : "")}\n");
            if (!blowOn) _sb.Append("<color=#FFB040>Blow input OFF (press left stick)</color>\n");
            if (stuck) _sb.Append($"<color=#FFD020>STUCK GUARD: gate forced closed{(Rearming ? $", waiting {rearmQuietSeconds:F1}s quiet" : "")}</color>\n");
            if (!string.IsNullOrEmpty(_micError)) _sb.Append($"<color=#FF6060>{_micError}</color>\n");
            _sb.Append($"<size=70%>{(ModifierHeld ? "<color=#80FFFF>" : "")}Hold {mod} +  X threshold  Y hide HUD  L-grip source{(ModifierHeld ? "</color>" : "")}</size>");
        }
        _hudText.text = _sb.ToString();
    }

#if UNITY_EDITOR
    const string FontPath = "Assets/Fonts/NotoSansTC SDF.asset";

    // 掛上元件時 font 空的就自動填中文字型（存場景後實機才會帶到）
    void OnValidate()
    {
        if (font != null || Application.isPlaying) return;
        var f = UnityEditor.AssetDatabase.LoadAssetAtPath<TMP_FontAsset>(FontPath);
        if (f == null) return;
        font = f;
        UnityEditor.EditorApplication.delayCall += () =>
        {
            if (this == null || Application.isPlaying) return;
            UnityEditor.EditorUtility.SetDirty(this);
            if (gameObject.scene.IsValid())
                UnityEditor.SceneManagement.EditorSceneManager.MarkSceneDirty(gameObject.scene);
        };
    }
#endif
}
```

---

## 6. 現有音訊做法

### 6.1 專案裡沒有任何音檔

`Assets/` 底下**沒有 .wav／.mp3／.ogg 檔**（0 個）。所有聲音都是程式執行時用 `AudioClip.Create()` 產生的，場景裡每個 AudioClip 欄位都是空的。所以**沒有現成的匯入設定可以參考**（格式、Load Type、單／立體聲）。程式產生的都是**單聲道、44100 Hz**（`HeronSfx.cs:150`）。

### 6.2 各個音源

| 誰 | AudioSource 放在哪 | spatialBlend | 怎麼播 |
|---|---|---|---|
| `HeronSfx`（天敵關音效，含**慘叫**） | 執行時 `AddComponent` 在場景1.0 的 `音效` 物件上（`HeronSfx.cs:58`） | **0（2D）** | `PlayOneShot(clip, vol)`（`:146`）。慘叫：天敵開始吃痛後延遲 `painDelay` 0.35 秒（真實時間）播，至少間隔 1.5 秒，`painVolume` 1；原本從天敵身上 3D 播太小聲，改成 2D（`:125` 註解） |
| `HeronThreat`（準備咬、擋下） | 場景1.0 `HeronRoot` 上的 AudioSource（場景物件） | **1（3D）**，playOnAwake 0，Volume 1 | `audioSource.PlayOneShot(clip)`（`HeronThreat.cs:1627`），clip 由 HeronSfx 填 |
| `HeronThreatVignette`（警告心跳） | 執行時產生 | 1（3D） | loop，`volume = volume * overall` 隨距離變化（`:240–261`） |
| `TonguePull`（黏住喀一聲） | 執行時產生 | 0 | `PlayOneShot` |
| `DataDriveEat`（吃硬碟） | 執行時產生 | 0 | `PlayOneShot`（`eatSound` 場景裡是空的 → 不播） |
| `CaveColdController`（倒數滴答、背景音樂） | 執行時產生兩個 | 0 | `sfxSource.PlayOneShot`；`musicSource` loop |

### 6.3 背景音樂

只有 `CaveColdController` 有背景音樂欄位：`backgroundMusic`（`:51`）、`musicVolume` 0.6（`:52`），進地洞才播（`:345–350`），離開暫停（`:292`）。**場景裡 `backgroundMusic` 沒有指定**，而且地洞目前停用 → **實際上整個遊戲沒有背景音樂**。也沒有統一調整音量的地方（沒有 mixer、沒有設定選單），每個元件各自用 Inspector 的 volume 欄位。

暫停時 `GamePauseMenu` 會 `AudioListener.pause = true`，所有 AudioSource（除非設了 `ignoreListenerPause`）一起暫停。

---

## 7. 我的觀察

### 7.1 語音要掛在哪裡

**建議：不改 GuideRunner，另外寫一個元件訂閱 `GuideRunner.LineChanged`。** 這個事件本來就是留給語音的（`GuideRunner.cs:10`、`:51`「給語音用」），目前**沒有任何訂閱者**。

如果要指出 GuideRunner 裡「開始播一句」的那一行：**`Emit()`，`GuideRunner.cs:411–415`**（實際觸發在 `:413` `LineChanged?.Invoke(...)`）。理由：

1. **所有**會出現在字幕上的台詞都從這裡出去：每步開始（`StartStep` `:270`）、換頁（`NextPage` `:277`）、完成句（`ShowCompleteLine` `:376`）、逾時／條件提示（`RefreshHint` `:408`）、清除（`ClearDisplay` `:402`）。
2. 執行時產生的天敵／沼澤／任務結束台詞也是走 `Play()` → `StartStep()` → `Emit()`，不用改 HeronLevel、SwampVitality。
3. `LineInfo` 已經帶好 `stepIndex`、`pageIndex`、`kind`、`text`（沒有 rich text、沒有前綴）、`step`，可以用來對照語音檔。

接上去時要處理的地方（都是從程式讀出來的，還沒在頭盔上驗證）：

- **`Main` 會重複發**：條件提示結束回主台詞時 `RefreshHint(LineKind.Main)`（`:408`、`Update` `:179`）會再發一次 `Main`。要記住「上一次播的是哪個 runner、哪一份 script、哪一步、哪一頁」，一樣就不要重播。
- **蓋掉不會先發 `Cleared`**：天敵關 `Play()` 直接換下一句，收到新的一句就要先停掉正在播的。
- **`Cleared` = 停止**：`Stop()`、完成後停頓、全部結束都會發。
- **元件被停用**：沼澤／失溫死亡時 `mainGuide.enabled = false`（不會發 `Cleared`），語音元件要自己注意 `OnDisable`。
- **字幕被隱藏但 runner 還在跑**：天敵關開始時 `GuideSubtitle.SetSuppressed(true)` 只把主引導的**字幕**藏起來（`HeronLevel.cs:699`、`:1282`），主 GuideRunner 照常前進、照常發 `LineChanged`。語音要跟著檢查同一個 `Suppressed`，不然天敵關中會聽到主引導的聲音。
- **固定秒數可能比語音短**：天敵台詞 4 秒、`freezeLine` 2 秒、場景1 第 1 步 3 秒。語音太長會被切掉或被蓋掉。
- **同一場景好幾個 GuideRunner** 可能同時說話（主引導＋天敵引導＋沼澤台詞），建議統一用一個 AudioSource 或排優先順序。
- **語音對照用什麼當 key**：資產台詞可以用「資產名＋步驟＋頁＋kind」；執行時產生的台詞每次都是新的 GuideScript、步驟永遠是 0，只能用 `text` 本身（或台詞欄位名稱）當 key。
- **麥克風**：見 5.5，沒有任何保護。

### 7.2 繞過 GuideRunner、直接寫到 UI 的文字

| 文字 | 位置 | 說明 |
|---|---|---|
| 「外星任務結束」（`endText`） | `MissionEndSequence.cs:193` | 最後黑畫面的字，**看起來是劇情文字，可能也要配音** |
| 「You are dead, mission failed.」 | `HeronDeathScreen.cs:91` | 死亡畫面 |
| 「暫停」「被大笨鳥吃掉了……」「掉進深淵了……」 | `GamePauseMenu.cs:37–39`，寫在 `:226` | 暫停／死亡選單標題 |
| 按鈕文字：「繼續遊戲」「重新開始此關」「重新開始」「確認離開」「跳過訓練」「重來」「校準地面」 | `GamePauseMenu.cs:40–44`、`GuidePokeButton.cs:98/177`、`GroundCalibrationButton` | UI 按鈕 |
| 吃／噴射切換按鈕 | `GuideShootToggle.cs:92` | UI 按鈕 |
| 手臂面板：「標靶 {0}」「到窗戶 {0}」「快逃！」「天敵靠近」「被吃掉了」 | `HeronWristPanel.cs:205` | 狀態面板 |
| 「活力 {0}」 | `SwampVitalityWristPanel.cs:106` | 狀態面板 |
| 失溫倒數 | `CaveColdWristPanel.cs:115` | 狀態面板 |
| 關卡目標 HUD | `StageManager.cs:351/543/560` | 場景1 `showHud: 0`，目前不顯示 |
| 操作說明附加行（「請維持這個姿勢」、校準地面提醒） | `GuideRunner.SetExtraInstruction()` | 經過 GuideRunner 但**只發 `DisplayChanged`、不發 `LineChanged`** |
| 第 4.4 節所有偵錯文字 | — | 不配音 |

---

## 建議附上的原始碼檔案（10 個）

1. `Assets/Scripts/Guide/GuideRunner.cs`
2. `Assets/Scripts/Guide/GuideScript.cs`
3. `Assets/Scripts/Guide/GuideSubtitle.cs`（字幕怎麼讀 runner、`SetSuppressed`、rich text 包裝）
4. `Assets/Scripts/Guide/GuideEvents.cs`
5. `Assets/Scripts/HeronLevel.cs`（天敵關台詞、蓋掉／停止、隱藏主字幕）
6. `Assets/Scripts/Swamp/SwampVitality.cs`（排隊、死亡時停用主引導再 JumpTo）
7. `Assets/Scripts/Swamp/MissionEndSequence.cs`
8. `Assets/Scripts/HeronAimHint.cs`
9. `Assets/Scripts/BlowMicDetector.cs`
10. `Assets/Scripts/HeronSfx.cs`（現有播音方式的範例）

台詞資產（YAML，可以一起附）：`Assets/Scripts/Guide/LabGuideScript.asset`、`Assets/Scripts/Guide/Scene1GuideScript.asset`、`Assets/Scripts/Swamp/SwampDeathGuideScript.asset`、`Assets/Scripts/CaveCold/ColdDeathGuideScript.asset`。
