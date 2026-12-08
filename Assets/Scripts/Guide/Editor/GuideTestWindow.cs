using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

// 選單 LizardBase/AI 引導/測試視窗:用滑鼠點按鈕發出引導事件,不用切到 Game 視窗按數字鍵
// (Meta XR Simulator 視窗在前景時,Unity 收不到鍵盤)。
// 按鈕清單直接讀場景裡 GuideDebugKeys 的對應表;找不到時改用台詞資料裡出現過的事件。
public class GuideTestWindow : EditorWindow
{
    Vector2 scroll;

    [MenuItem("LizardBase/AI 引導/測試視窗")]
    static void Open()
    {
        var w = GetWindow<GuideTestWindow>("AI 引導測試");
        w.minSize = new Vector2(280f, 300f);
    }

    // Play 時每秒更新約 10 次,讓步驟和台詞跟著變
    void OnInspectorUpdate()
    {
        if (EditorApplication.isPlaying) Repaint();
    }

    void OnGUI()
    {
        bool playing = EditorApplication.isPlaying;
        var runner = FindFirstObjectByType<GuideRunner>();
        var keys = FindFirstObjectByType<GuideDebugKeys>();

        scroll = EditorGUILayout.BeginScrollView(scroll);

        if (!playing)
            EditorGUILayout.HelpBox("進入 Play 後才能按按鈕發出事件。", MessageType.Info);

        DrawStatus(runner, playing);
        EditorGUILayout.Space(8f);
        DrawButtons(runner, keys, playing);

        EditorGUILayout.EndScrollView();
    }

    // ---------- 目前狀態 ----------

    static void DrawStatus(GuideRunner runner, bool playing)
    {
        EditorGUILayout.LabelField("目前狀態", EditorStyles.boldLabel);

        if (runner == null)
        {
            EditorGUILayout.HelpBox("場景裡找不到 GuideRunner(AIGuide)。", MessageType.Warning);
            return;
        }
        if (runner.script == null)
        {
            EditorGUILayout.HelpBox("GuideRunner 沒有指定台詞資料。", MessageType.Warning);
            return;
        }
        if (!playing)
        {
            EditorGUILayout.LabelField("台詞資料", $"{runner.script.name}({runner.script.steps.Count} 步)");
            return;
        }

        int total = runner.script.steps.Count;
        var step = runner.CurrentStep;

        if (runner.IsFinished) { EditorGUILayout.LabelField("步驟", "全部結束"); return; }
        if (!runner.IsRunning || step == null) { EditorGUILayout.LabelField("步驟", "還沒開始(等待開始延遲)"); return; }

        string note = string.IsNullOrEmpty(step.note) ? "" : $"  {step.note}";
        EditorGUILayout.LabelField("步驟", $"第 {runner.StepIndex + 1} / {total} 步{note}");
        if (runner.PageCount > 1)
            EditorGUILayout.LabelField("頁", $"第 {runner.PageIndex + 1} / {runner.PageCount} 頁" + (runner.IsLastPage ? "(最後一頁,開始等完成條件)" : "(說明頁,按繼續換頁)"));
        EditorGUILayout.LabelField("已經過", $"{runner.TimeInStep:F1} 秒" + (runner.PageCount > 1 ? $"(這一頁 {runner.TimeInPage:F1} 秒)" : ""));

        if (runner.IsShowingCompleteLine)
            EditorGUILayout.LabelField("狀態", $"顯示完成句中({step.completeLineSeconds:F1} 秒後進下一步)");
        EditorGUILayout.LabelField("主台詞");
        EditorGUILayout.LabelField(string.IsNullOrEmpty(runner.MainText) ? "(空)" : runner.MainText, EditorStyles.wordWrappedLabel);
        if (!string.IsNullOrEmpty(runner.InstructionText))
        {
            EditorGUILayout.LabelField("操作說明");
            EditorGUILayout.LabelField(runner.InstructionText, EditorStyles.wordWrappedLabel);
        }
        if (!string.IsNullOrEmpty(runner.HintText))
        {
            EditorGUILayout.LabelField("目前提示");
            EditorGUILayout.LabelField(runner.HintText, EditorStyles.wordWrappedLabel);
        }

        EditorGUILayout.LabelField("完成條件", string.IsNullOrWhiteSpace(step.completeEvent) ? "(只靠繼續/自動前進)" : step.completeEvent);
        bool contAllowed = step.allowContinue || !runner.IsLastPage;
        string cont = contAllowed ? (runner.CanContinue ? (runner.IsLastPage ? "可以" : "可以(換下一頁)") : "可以(等待換步中)") : "不可以";
        EditorGUILayout.LabelField("可以繼續", cont);
        if (step.autoAdvanceSeconds > 0f)
            EditorGUILayout.LabelField("自動前進", $"{step.autoAdvanceSeconds:F1} 秒");
    }

    // ---------- 事件按鈕 ----------

    void DrawButtons(GuideRunner runner, GuideDebugKeys keys, bool playing)
    {
        EditorGUILayout.LabelField("發出事件", EditorStyles.boldLabel);

        var items = CollectEvents(runner, keys, out string source);
        EditorGUILayout.LabelField(source, EditorStyles.miniLabel);
        EditorGUILayout.LabelField("綠色 = 這一步的完成條件,黃色 = 這一步的條件提示", EditorStyles.miniLabel);

        var step = playing && runner != null && runner.IsRunning ? runner.CurrentStep : null;
        Color oldBg = GUI.backgroundColor;

        using (new EditorGUI.DisabledScope(!playing))
        {
            foreach (var (label, eventName) in items)
            {
                GUI.backgroundColor = ButtonColor(step, eventName, oldBg);
                if (GUILayout.Button(label, GUILayout.Height(24f)))
                {
                    Debug.Log($"[Guide] 測試視窗 → 事件 {eventName}");
                    GuideEvents.Raise(eventName);
                }
            }
        }
        GUI.backgroundColor = oldBg;
    }

    static Color ButtonColor(GuideStep step, string eventName, Color normal)
    {
        if (step == null) return normal;
        if (step.IsCompleteEvent(eventName) || (eventName == GuideEvents.Continue && step.allowContinue))
            return new Color(0.5f, 1f, 0.5f);
        if (step.conditionalHints != null)
            foreach (var h in step.conditionalHints)
                if (h != null && h.Matches(eventName)) return new Color(1f, 0.9f, 0.4f);
        return normal;
    }

    // 優先讀 GuideDebugKeys 的對應表(順序照數字鍵 0~9);沒有就從台詞資料收集
    static List<(string label, string eventName)> CollectEvents(GuideRunner runner, GuideDebugKeys keys, out string source)
    {
        var list = new List<(string, string)>();
        var seen = new HashSet<string>();

        if (keys != null && keys.bindings != null && keys.bindings.Count > 0)
        {
            var sorted = new List<GuideDebugKeys.Binding>(keys.bindings);
            sorted.RemoveAll(b => b == null || string.IsNullOrWhiteSpace(b.eventName));
            sorted.Sort((a, b) => ((int)a.key).CompareTo((int)b.key));
            foreach (var b in sorted)
            {
                string e = b.eventName.Trim();
                if (seen.Add(e)) list.Add(($"[{(int)b.key}]  {e}", e));
            }
            source = "按鈕清單來自 GuideDebugKeys 的設定";
            return list;
        }

        list.Add((GuideEvents.Continue, GuideEvents.Continue));
        seen.Add(GuideEvents.Continue);
        if (runner != null && runner.script != null)
        {
            foreach (var s in runner.script.steps)
            {
                if (s == null) continue;
                foreach (var e in s.CompleteEvents()) if (seen.Add(e)) list.Add((e, e));
                if (s.conditionalHints == null) continue;
                foreach (var h in s.conditionalHints)
                {
                    if (h?.events == null) continue;
                    foreach (var e in h.events)
                        if (!string.IsNullOrWhiteSpace(e) && seen.Add(e.Trim())) list.Add((e.Trim(), e.Trim()));
                }
            }
        }
        source = "找不到 GuideDebugKeys,按鈕清單來自台詞資料";
        return list;
    }
}
