using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

// 選單 LizardBase/AI 引導/建立實驗室範例台詞:產生 Assets/Scripts/Guide/LabGuideScript.asset(實作版劇本,實驗室)。
public static class GuideSampleMenu
{
    const string AssetPath = "Assets/Scripts/Guide/LabGuideScript.asset";
    const string CalibHint = "請配合量測，這是為了你的生命安全。";

    [MenuItem("LizardBase/AI 引導/建立實驗室範例台詞")]
    static void Create()
    {
        if (AssetDatabase.LoadAssetAtPath<GuideScript>(AssetPath) != null &&
            !EditorUtility.DisplayDialog("AI 引導", $"{AssetPath} 已經存在,要覆蓋嗎?", "覆蓋", "取消"))
            return;

        var s = ScriptableObject.CreateInstance<GuideScript>();
        s.defaultSpeaker = "AI";
        s.speakerSeparator = "：";
        s.speakerOnHints = false;

        s.steps.Add(Step("1 任務說明(之後顯示硬碟截圖)",
            "我們正要前往 Nova7 星球，我們之前的研究團隊在那遺失了重要的機密資料。在你出發之前，你需要了解在那生存下去的必要技能。"));
        s.steps.Add(Step("2 植入基因",
            "為了讓你能在外星成功生存，我們已經在你身上植入各種蜥蜴的特殊基因。"));

        var ground = Step("地面校準", "", "ground_calibrated", allowContinue: false);
        ground.instruction = "雙手放在地上，按下右手 B";
        s.steps.Add(ground);

        s.steps.Add(Step("3 舌頭捕捉獵物",
            "現在試著讓用舌頭捕捉獵物，他們會是你在外星上很重要的生存資源。"));

        var pull = Step("4 舌頭拉動身體",
            "另外，你強大的舌頭也能夠拉動你的身體，在需要快速移動時很實用。", "tongue_pulled", allowContinue: true);
        pull.instruction = "按下雙手板機，用舌頭吸住地面，想移動時放開";
        s.steps.Add(pull);

        s.steps.Add(Step("5 膨脹技能(之後顯示角蜥圖片)",
            "透過角蜥的基因，你現在有膨脹的技能，當你在外星遭遇未知天敵時，試著張開你的雙臂，膨脹自己的身體，來獲得短暫的防禦能力。"));

        var closed = Step("6 量測:手肘合起",
            "為了配合外星的特殊重力場，我們現在要為你調整身體表皮膨脹係數，來達成最佳的膨脹效果，現在雙手併攏，合起你的手肘，我們來量測你的身體尺寸。",
            "calib_closed_done", allowContinue: false);
        closed.conditionalHints.Add(Hint(CalibHint, "calib_moving"));
        s.steps.Add(closed);

        var open = Step("7 量測:手肘張開", "接著張開你的手臂和手肘到最大。", "calib_open_done", allowContinue: false);
        open.conditionalHints.Add(Hint(CalibHint, "calib_moving", "elbow_not_open"));
        s.steps.Add(open);

        var practice = Step("8 膨脹練習(台詞未定)", "");
        practice.conditionalHints.Add(Hint("記得將你的手肘完全張開，才能激發角蜥基因的膨脹能力。", "elbow_not_open"));
        s.steps.Add(practice);

        s.steps.Add(Step("9 噴射殭屍",
            "我們科學團隊特別在你身上開發噴射殭屍技能，曾被你捕食的獵物殘骸，將變成強大的干擾武器。按下按鈕激發噴射功能，噴出致命的殭屍殘骸。"));
        s.steps.Add(Step("10 出任務(結束後畫面漸黑)",
            "現在你已經知道必備的生存技能，可以出任務了。"));

        AssetDatabase.CreateAsset(s, AssetPath);   // 已存在時會被取代
        AssetDatabase.SaveAssets();
        Selection.activeObject = s;
        EditorGUIUtility.PingObject(s);
        Debug.Log($"[Guide] 已建立 {AssetPath}({s.steps.Count} 步)");
    }

    const string Scene1AssetPath = "Assets/Scripts/Guide/Scene1GuideScript.asset";

    [MenuItem("LizardBase/AI 引導/建立場景1開場台詞")]
    static void CreateScene1()
    {
        if (AssetDatabase.LoadAssetAtPath<GuideScript>(Scene1AssetPath) != null &&
            !EditorUtility.DisplayDialog("AI 引導", $"{Scene1AssetPath} 已經存在,要覆蓋嗎?", "覆蓋", "取消"))
            return;

        var s = ScriptableObject.CreateInstance<GuideScript>();
        s.defaultSpeaker = "AI";
        s.speakerSeparator = "：";
        s.speakerOnHints = false;

        var title = Step("場景標題", "現在你在 Nova7", allowContinue: false);
        title.hideSpeaker = true;
        title.autoAdvanceSeconds = 3f;
        s.steps.Add(title);

        var intro = Step("第一關開場", "你已經到了外星，請努力找回我們的機密資料。");
        intro.autoAdvanceSeconds = 6f;
        s.steps.Add(intro);

        AssetDatabase.CreateAsset(s, Scene1AssetPath);
        AssetDatabase.SaveAssets();
        Selection.activeObject = s;
        EditorGUIUtility.PingObject(s);
        Debug.Log($"[Guide] 已建立 {Scene1AssetPath}({s.steps.Count} 步)");
    }

    static GuideStep Step(string note, string line, string completeEvent = "", bool allowContinue = true)
    {
        return new GuideStep
        {
            note = note,
            line = line,
            completeEvent = completeEvent,
            allowContinue = allowContinue,
            acceptEarly = false,
            autoAdvanceSeconds = 0f,
            conditionalHints = new List<GuideConditionalHint>(),
        };
    }

    static GuideConditionalHint Hint(string line, params string[] events)
    {
        return new GuideConditionalHint { line = line, events = new List<string>(events), displaySeconds = 4f };
    }
}
