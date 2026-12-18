using UnityEngine;

// 訓練基地「暫停選單教學」那一步:依玩家選的操作方式(InputModeChoice.Chosen,沒選就看目前偵測到的)
// 在台詞下方顯示怎麼打開暫停選單。這一步的完成事件填 pause_resume(在暫停選單碰「繼續遊戲」)。
public class GuidePauseTutorial : MonoBehaviour
{
    public GuideRunner runner;
    [Tooltip("第幾步(從 1 開始算)")]
    [Min(1)] public int stepNumber = 2;
    [TextArea(1, 3)] public string controllersHint = "按一下左手把的 ≡ 鍵　打開暫停選單\n再碰「繼續遊戲」回來";
    [TextArea(1, 3)] public string handsHint = "看著左手掌心　食指和拇指捏一下　打開暫停選單\n再碰「繼續遊戲」回來";

    bool active;
    string posted;

    void Update()
    {
        bool inStep = runner != null && runner.IsRunning && runner.StepIndex + 1 == stepNumber && runner.IsLastPage && !runner.IsShowingCompleteLine;
        if (inStep)
        {
            string want = UseHands() ? handsHint : controllersHint;
            if (want != posted || runner.ExtraInstruction != want) { posted = want; runner.SetExtraInstruction(want); }
        }
        else if (active && runner != null && runner.ExtraInstruction == posted)
        {
            runner.SetExtraInstruction(string.Empty);
            posted = null;
        }
        active = inStep;
    }

    static bool UseHands()
    {
        if (InputModeChoice.Chosen == InputModeChoice.Mode.Hands) return true;
        if (InputModeChoice.Chosen == InputModeChoice.Mode.Controllers) return false;
        var hi = HandInput.Instance;
        return hi != null && hi.UsingHands;
    }
}
