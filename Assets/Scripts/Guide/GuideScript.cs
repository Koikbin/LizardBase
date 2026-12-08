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
