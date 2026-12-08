using TMPro;
using UnityEngine;

// 噴射啟動按鈕(陽春測試版):碰一下 GuidePokeButton → 切換 AntShootMode.editorHoldShoot(開 = 噴射模式,再碰一下 = 回到吃螞蟻)。
// 不改 AntShootMode:editorHoldShoot 是公開欄位,打勾等於一直按著右手 A(頭盔上也有效)。右手 A 照常可用。
// - 按鈕顯示目前模式:噴射模式換顏色,文字改成「噴射中」
// - 引導到第 Appear At Step 步(從 1 算,實驗室「噴射殭屍」是第 10 步)才出現,之後一直保留
// - 引導全部結束(實驗室結束)時自動切回吃螞蟻模式
// 按鈕本身(位置、大小、Sprite、判定)在 Button 物件的 GuidePokeButton 上設定;Event Name 要和這裡的 Toggle Event 一樣。
public class GuideShootToggle : MonoBehaviour
{
    [Tooltip("噴射按鈕(子物件上的 GuidePokeButton)。出現前整個物件是關閉的")]
    public GuidePokeButton button;
    [Tooltip("留空 = 找場景裡第一個")]
    public AntShootMode shootMode;
    [Tooltip("留空 = 找場景裡第一個")]
    public GuideRunner runner;
    [Tooltip("按鈕發出的事件名稱(要和 GuidePokeButton 的 Event Name 一樣)")]
    public string toggleEvent = "shoot_toggle";
    [Tooltip("第幾步(從 1 算)開始出現,之後一直保留")]
    [Min(1)] public int appearAtStep = 10;

    [Header("外觀")]
    public string eatLabel = "啟用噴射殘骸";
    public string shootLabel = "噴射殘骸啟用中";
    public Color eatColor = new Color(0.85f, 0.45f, 0.1f, 0.9f);
    public Color shootColor = new Color(1f, 0.2f, 0.2f, 0.95f);

    bool appeared;
    bool shownShoot;
    bool labelInit;

    void Awake()
    {
        if (shootMode == null) shootMode = FindFirstObjectByType<AntShootMode>();
        if (runner == null) runner = FindFirstObjectByType<GuideRunner>();
        if (button != null) button.gameObject.SetActive(false);
    }

    void OnEnable()
    {
        GuideEvents.Raised += OnEvent;
        if (runner != null) runner.onFinished.AddListener(OnGuideFinished);
    }

    void OnDisable()
    {
        GuideEvents.Raised -= OnEvent;
        if (runner != null) runner.onFinished.RemoveListener(OnGuideFinished);
        SetShoot(false);
    }

    void Update()
    {
        if (!appeared && (runner == null || runner.IsFinished || (runner.IsRunning && runner.StepIndex + 1 >= appearAtStep)))
        {
            appeared = true;
            if (button != null) button.gameObject.SetActive(true);
            Debug.Log("[Guide] 噴射按鈕出現");
        }
        RefreshLook();
    }

    void OnEvent(string e)
    {
        if (e != toggleEvent || !appeared || shootMode == null) return;
        SetShoot(!shootMode.editorHoldShoot);
        Debug.Log("[Guide] 噴射按鈕:" + (shootMode.editorHoldShoot ? "噴射模式" : "回到吃螞蟻"));
    }

    void OnGuideFinished()
    {
        SetShoot(false);
    }

    void SetShoot(bool on)
    {
        if (shootMode != null) shootMode.editorHoldShoot = on;
        RefreshLook();
    }

    // 按鈕顯示「實際的」模式(按住右手 A 也算噴射)
    void RefreshLook()
    {
        if (button == null || shootMode == null) return;
        bool shoot = shootMode.ShootMode || shootMode.editorHoldShoot;
        if (labelInit && shoot == shownShoot) return;
        var label = button.GetComponentInChildren<TextMeshProUGUI>(true);   // GuidePokeButton 在 Awake 建的文字
        if (label == null) return;
        labelInit = true;
        shownShoot = shoot;
        label.text = shoot ? shootLabel : eatLabel;
        button.normalColor = shoot ? shootColor : eatColor;   // GuidePokeButton 每幀用 normalColor 上色
    }
}
