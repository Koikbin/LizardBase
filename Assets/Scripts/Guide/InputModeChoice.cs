using UnityEngine;

// 開場「要用手把還是徒手?」:引導走到 Step Number 這一步時,在胸口前方擺兩個碰觸按鈕(用手把 / 徒手)。
// 手把或手是 Quest 自動偵測的(HandInput.UsingControllers / UsingHands),所以選了之後提示玩家拿起或放下手把,
// 等系統真的偵測到那個模式,才發出 Done Event(引導這一步的完成事件),選擇和實際狀態一定一致。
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

    [Header("提示(顯示在台詞下方)")]
    [TextArea(1, 3)] public string pickUpControllersHint = "請拿起兩支手把";
    [TextArea(1, 3)] public string putDownControllersHint = "請放下手把，把雙手舉到眼前";
    [TextArea(1, 3)] public string detectedControllersLine = "已切換成手把";
    [TextArea(1, 3)] public string detectedHandsLine = "已切換成徒手";

    Mode pending = Mode.None;
    bool active;
    bool done;
    float matchedFor;

    void OnEnable() => GuideEvents.Raised += OnEvent;
    void OnDisable() => GuideEvents.Raised -= OnEvent;

    void Start() => SetButtons(false);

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
        if (matchedFor < 0.5f) return;

        done = true;
        Chosen = pending;
        SetButtons(false);
        runner.SetExtraInstruction(pending == Mode.Controllers ? detectedControllersLine : detectedHandsLine);
        Debug.Log($"[InputModeChoice] 選了 {pending},已偵測到");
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
        pending = m;
        matchedFor = 0f;
        if (runner != null) runner.SetExtraInstruction(m == Mode.Controllers ? pickUpControllersHint : putDownControllersHint);
        Debug.Log($"[InputModeChoice] 玩家選 {m},等待偵測");
    }

    void SetButtons(bool on)
    {
        if (controllersButton != null) controllersButton.gameObject.SetActive(on);
        if (handsButton != null) handsButton.gameObject.SetActive(on);
    }
}
