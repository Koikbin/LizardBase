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
    [Tooltip("自動前進、完成句要等配音講完(VoiceGuide 會設定 VoiceHoldUntil)。沒有語音的台詞不受影響")]
    public bool waitForVoice = true;
    // VoiceGuide 播這個 runner 的語音時設成語音結束的時間;沒在播 = -1
    public float VoiceHoldUntil { get; set; } = -1f;
    bool WaitingForVoice => waitForVoice && Time.time < VoiceHoldUntil;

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
        VoiceHoldUntil = -1f;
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
            if (Time.time < pendingAdvanceAt || (IsShowingCompleteLine && !pausingAfter && WaitingForVoice)) return;
            if (IsShowingCompleteLine)
            {
                if (!pausingAfter && step.pauseAfterSeconds > 0f) BeginPauseAfter(step);
                else Advance();
            }
            else Complete("提前完成");   // acceptEarly 等完 earlyCompleteDelay,有完成句的話接著顯示
            return;
        }

        float t = TimeInPage;
        if (step.autoAdvanceSeconds > 0f && t >= step.autoAdvanceSeconds && !WaitingForVoice)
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
        VoiceHoldUntil = -1f;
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
    public string ExtraInstruction => extraInstruction;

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
        VoiceHoldUntil = -1f;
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
