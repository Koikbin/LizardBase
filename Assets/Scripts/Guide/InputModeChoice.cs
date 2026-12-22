using UnityEngine;

// 開場「要用手把還是徒手?」:引導走到 Step Number 這一步時,在胸口前方擺兩個碰觸按鈕(用手把 / 徒手)。
// 手把或手是 Quest 自動偵測的(HandInput.UsingControllers / UsingHands),所以選了之後提示玩家拿起或放下手把,
// 系統偵測到那個模式就發出 Done Event(引導這一步的完成事件);等了 Wait Timeout Seconds 還沒偵測到也照樣繼續,
// 不會卡在這一步(遊戲全程自動偵測,之後拿起或放下手把都會自動切換)。
// 選了之後還可以改選另一個(按鈕不收起來,直到偵測到為止)。
// 選擇記在 InputModeChoice.Chosen,換場景也留著(之後的關卡可以讀)。
public class InputModeChoice : MonoBehaviour
{
    public enum Mode { None, Controllers, Hands }
    public static Mode Chosen { get; private set; } = Mode.None;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics() { Chosen = Mode.None; }

    [Header("引導")]
    public GuideRunner runner;
    [Tooltip("第幾步顯示選擇(從 1 開始算,和 GuideTestWindow 顯示的一樣)")]
    [Min(1)] public int stepNumber = 3;
    [Tooltip("偵測到選擇的模式後發出的事件(填在這一步的完成事件)")]
    public string doneEvent = "input_chosen";

    [Header("按鈕")]
    public GuidePokeButton controllersButton;
    public GuidePokeButton handsButton;
    public string controllersEvent = "choose_controllers";
    public string handsEvent = "choose_hands";

    [Tooltip("選了之後最多等幾秒,還沒偵測到也繼續")]
    [Min(0f)] public float waitTimeoutSeconds = 4f;
    [Tooltip("選了之後按鈕上的字改成這個(玩家這時正看著按鈕,不一定會看到上面的字幕)")]
    public string controllersWaitLabel = "請拿起手把";
    public string handsWaitLabel = "請放下手把";

    [Header("提示(顯示在台詞下方)")]
    [TextArea(1, 3)] public string pickUpControllersHint = "請拿起兩支手把";
    [TextArea(1, 3)] public string putDownControllersHint = "請放下手把，把雙手舉到眼前";
    [TextArea(1, 3)] public string detectedControllersLine = "已切換成手把";
    [TextArea(1, 3)] public string detectedHandsLine = "已切換成徒手";
    [TextArea(1, 3)] public string timeoutLine = "拿起或放下手把　會自動切換";

    Mode pending = Mode.None;
    bool active;
    bool done;
    float matchedFor;
    float pickedAt;
    string controllersLabel, handsLabel;

    void OnEnable() => GuideEvents.Raised += OnEvent;
    void OnDisable() => GuideEvents.Raised -= OnEvent;

    void Start()
    {
        if (controllersButton != null) controllersLabel = controllersButton.label;
        if (handsButton != null) handsLabel = handsButton.label;
        SetButtons(false);
    }

    void Update()
    {
        bool inStep = runner != null && runner.IsRunning && runner.StepIndex + 1 == stepNumber && runner.IsLastPage && !runner.IsShowingCompleteLine;
        if (inStep != active)
        {
            active = inStep;
            SetButtons(active && !done);
            if (!active)
            {
                pending = Mode.None;
                if (runner != null) runner.SetExtraInstruction(string.Empty);   // 提示會留到下一步,離開時清掉
            }
        }
        if (!active || done || pending == Mode.None) return;

        var hi = HandInput.Instance;
        bool match = hi == null ||
                     (Application.isEditor && !hi.UsingControllers && !hi.UsingHands) ||   // Editor 沒接頭盔時兩個都偵測不到,直接通過

                     (pending == Mode.Controllers && hi.UsingControllers) ||
                     (pending == Mode.Hands && hi.UsingHands);
        // 偵測要穩定一下,避免剛拿起手把那一瞬間手和手把切來切去
        matchedFor = match ? matchedFor + Time.deltaTime : 0f;
        bool detected = matchedFor >= 0.5f;
        if (!detected && Time.time - pickedAt < waitTimeoutSeconds) return;

        done = true;
        Chosen = pending;
        SetButtons(false);
        runner.SetExtraInstruction(!detected ? timeoutLine : pending == Mode.Controllers ? detectedControllersLine : detectedHandsLine);
        Debug.Log($"[InputModeChoice] 選了 {pending}," + (detected ? "已偵測到" : $"等了 {waitTimeoutSeconds:F0} 秒沒偵測到,照樣繼續"));
        GuideEvents.Raise(doneEvent);
    }

    void OnEvent(string ev)
    {
        if (!active || done) return;
        if (ev == controllersEvent) Pick(Mode.Controllers);
        else if (ev == handsEvent) Pick(Mode.Hands);
    }

    void Pick(Mode m)
    {
        if (pending != m) pickedAt = Time.time;   // 重複按同一個不重新計時
        pending = m;
        matchedFor = 0f;
        if (controllersButton != null) controllersButton.SetLabel(m == Mode.Controllers ? controllersWaitLabel : controllersLabel);
        if (handsButton != null) handsButton.SetLabel(m == Mode.Hands ? handsWaitLabel : handsLabel);
        if (runner != null) runner.SetExtraInstruction(m == Mode.Controllers ? pickUpControllersHint : putDownControllersHint);
        Debug.Log($"[InputModeChoice] 玩家選 {m},等待偵測");
    }

    void SetButtons(bool on)
    {
        if (controllersButton != null) controllersButton.gameObject.SetActive(on);
        if (handsButton != null) handsButton.gameObject.SetActive(on);
    }
}
