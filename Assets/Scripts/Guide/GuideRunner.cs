using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Events;

// 依序執行 GuideScript 的每一步:
//   - 收到完成事件 / 繼續 / 自動前進秒數到了 → 下一步
//   - 超過提示秒數 → 顯示逾時提示
//   - 收到條件提示的事件 → 暫時顯示提示句,幾秒後回到主台詞,不進下一步
// 顯示(字幕)和之後的語音都只聽 LineChanged / DisplayChanged,不需要知道流程細節。
public class GuideRunner : MonoBehaviour
{
    public enum LineKind { Main, Hint, ConditionalHint, Cleared }

    public struct LineInfo
    {
        public int stepIndex;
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
    // 目前步驟可以按「繼續」(而且還沒在等著換步)
    public bool CanContinue => IsRunning && pendingAdvanceAt < 0f && CurrentStep != null && CurrentStep.allowContinue;

    // 顯示用
    public string MainText { get; private set; } = string.Empty;        // 主台詞(含說話者)
    public string InstructionText { get; private set; } = string.Empty; // 操作說明
    public string HintText { get; private set; } = string.Empty;        // 目前的提示(逾時或條件),沒有 = 空
    public bool HintReplacesLine => hintReplacesLine;

    readonly HashSet<string> seenEvents = new HashSet<string>();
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
        StartStep(0);
    }

    public void Stop()
    {
        IsRunning = false;
        StepIndex = -1;
        pendingAdvanceAt = -1f;
        ClearDisplay();
    }

    public void JumpTo(int index)
    {
        if (script == null || index < 0 || index >= script.steps.Count) return;
        IsRunning = true;
        IsFinished = false;
        StartStep(index);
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
            if (Time.time >= pendingAdvanceAt) Advance();
            return;
        }

        float t = TimeInStep;
        if (step.autoAdvanceSeconds > 0f && t >= step.autoAdvanceSeconds)
        {
            Complete("自動前進");
            return;
        }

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
            if (!step.allowContinue)
            {
                if (logEvents) Debug.Log($"[Guide] 收到繼續,但第 {StepIndex + 1} 步不能按繼續跳過,忽略");
                return;
            }
            if (TimeInStep < continueIgnoreSeconds)
            {
                if (logEvents) Debug.Log("[Guide] 收到繼續,但這一步剛開始,忽略(避免連按)");
                return;
            }
            Complete("繼續");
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

    void StartStep(int index)
    {
        StepIndex = index;
        StepStartTime = Time.time;
        pendingAdvanceAt = -1f;
        timedHintShown = false;
        timedHintText = string.Empty;
        condHintText = string.Empty;
        condHintUntil = -1f;

        var step = CurrentStep;
        MainText = script.Format(step, step.line, false);
        InstructionText = step.instruction ?? string.Empty;
        HintText = string.Empty;

        if (logEvents)
        {
            string label = string.IsNullOrEmpty(step.note) ? "" : $"({step.note})";
            Debug.Log($"[Guide] 第 {index + 1}/{script.steps.Count} 步{label} 開始。完成:{(string.IsNullOrWhiteSpace(step.completeEvent) ? "-" : step.completeEvent)}"
                      + $"  繼續:{(step.allowContinue ? "可" : "不可")}  自動:{step.autoAdvanceSeconds:F1}s");
        }

        if (step.acceptEarly)
        {
            foreach (var e in step.CompleteEvents())
            {
                if (!seenEvents.Contains(e)) continue;
                if (logEvents) Debug.Log($"[Guide] {e} 之前已經發生過,這一步算提前完成");
                pendingAdvanceAt = Time.time + earlyCompleteDelay;
                break;
            }
        }

        onStepStarted?.Invoke(index);
        Emit(LineKind.Main, MainText);
    }

    void Complete(string reason)
    {
        if (logEvents) Debug.Log($"[Guide] 第 {StepIndex + 1} 步完成({reason})");
        Advance();
    }

    void Advance()
    {
        pendingAdvanceAt = -1f;
        int next = StepIndex + 1;
        if (script == null || next >= script.steps.Count) Finish();
        else StartStep(next);
    }

    void Finish()
    {
        IsRunning = false;
        IsFinished = true;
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
        LineChanged?.Invoke(new LineInfo { stepIndex = StepIndex, kind = kind, text = text, step = CurrentStep });
        DisplayChanged?.Invoke();
    }
}
