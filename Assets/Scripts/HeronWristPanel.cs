using TMPro;
using UnityEngine;
using UnityEngine.UI;

// 天敵關的左手臂面板(樣式照 CaveColdWristPanel:半透明小畫布、一直轉向眼睛):
//   上:狀態文字(標靶倒數秒數 / 到窗戶倒數秒數 / 快逃 / 天敵靠近)
//   中:倒數橫條(標靶、窗戶倒數時才有;最後幾秒變黃、變紅)
//   下:血量格(Max Hp 格,剩下的亮紅色;剛扣的那格閃一下)
// 只在天敵關進行中顯示(HeronLevel.InLevel,血量歸零那一下也顯示)。
// 位置:手部追蹤時跟著左手腕(HandInput,手背那一面往手臂方向);沒追蹤到手時用左手把錨點;都沒有就用 LeftHandAnchor。
// 面板在執行時產生,不改任何 prefab。位置、大小都用真實公尺(自己乘上 rig 縮放)。
public class HeronWristPanel : MonoBehaviour
{
    public HeronLevel level;
    [Tooltip("手部追蹤。留空 = 自動找")]
    public HandInput hands;
    [Tooltip("頭(朝向用)。留空 = CenterEyeAnchor")]
    public Transform head;
    [Tooltip("文字字型。留空時在編輯器會自動填 Assets/Fonts/NotoSansTC SDF.asset")]
    public TMP_FontAsset font;

    [Header("位置與大小(真實公尺)")]
    [Tooltip("手部追蹤時,相對左手腕:x 右 / y 手背方向 / z 手指方向。預設在手背上方、往手臂方向")]
    public Vector3 wristOffsetMeters = new Vector3(0f, 0.04f, -0.07f);
    [Tooltip("用手把時,相對左手把錨點:x 右 / y 上 / z 前(和體溫面板一樣)")]
    public Vector3 controllerOffsetMeters = new Vector3(0f, 0.035f, -0.09f);
    [Tooltip("手部追蹤跟丟幾秒後才藏起來(真實秒數),避免一閃一閃")]
    [Min(0f)] public float lostHandHideSeconds = 0.5f;
    [Tooltip("位置跟手的平滑速度(越大越跟手;0 = 直接貼著)")]
    [Min(0f)] public float followSmoothing = 20f;
    public Vector2 sizeMeters = new Vector2(0.09f, 0.055f);
    public Color backgroundColor = new Color(0f, 0f, 0f, 0.55f);

    [Header("文字")]
    public string targetFormat = "標靶 {0}";
    public string windowFormat = "到窗戶 {0}";
    public string chaseText = "快逃！";
    public string approachText = "天敵靠近";
    public string deadText = "被吃掉了";
    public Color textColor = Color.white;
    public Color chaseTextColor = new Color(1f, 0.35f, 0.25f, 1f);
    [Tooltip("文字高度佔面板高度的比例")]
    [Range(0.1f, 0.8f)] public float textHeightRatio = 0.42f;

    [Header("倒數橫條")]
    [Min(0.001f)] public float barHeightMeters = 0.005f;
    [Min(0f)] public float barMarginMeters = 0.004f;
    [Tooltip("剩下幾秒以內變成 Bar Warn Color")]
    [Min(0f)] public float barWarnSeconds = 10f;
    [Tooltip("剩下幾秒以內變成 Bar Danger Color")]
    [Min(0f)] public float barDangerSeconds = 5f;
    public Color barNormalColor = Color.white;
    public Color barWarnColor = new Color(1f, 0.85f, 0.1f, 1f);
    public Color barDangerColor = new Color(1f, 0.2f, 0.15f, 1f);
    public Color barBackColor = new Color(1f, 1f, 1f, 0.15f);

    [Header("血量格")]
    [Tooltip("血量格高度(真實公尺)")]
    [Min(0.001f)] public float hpHeightMeters = 0.012f;
    [Tooltip("格子之間的距離(真實公尺)")]
    [Min(0f)] public float hpGapMeters = 0.003f;
    public Color hpFullColor = new Color(1f, 0.25f, 0.25f, 1f);
    public Color hpEmptyColor = new Color(1f, 1f, 1f, 0.15f);
    [Tooltip("扣血時那一格閃爍幾秒(真實秒數)")]
    [Min(0f)] public float hpLostBlinkSeconds = 1.2f;
    [Tooltip("閃爍每秒幾次")]
    [Min(0.1f)] public float hpBlinkPerSecond = 4f;

    const string FontPath = "Assets/Fonts/NotoSansTC SDF.asset";
    const float UnitsPerMeter = 1000f;   // 畫布 1 單位 = 1 公釐

    RectTransform root;
    Transform follower;      // 跟著手腕的空物件,縮放 = rig 縮放,所以子物件用真實公尺
    TextMeshProUGUI text;
    RectTransform barBack, barFill;
    Image barFillImage;
    Image[] hpCells;
    string shownText;
    int shownHp = -1;
    int lostCell = -1;
    float lostUntil;
    float lastHandSeen = float.NegativeInfinity;
    bool hasPose;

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
        if (level == null) level = FindFirstObjectByType<HeronLevel>();
        if (hands == null) hands = FindFirstObjectByType<HandInput>();
    }

    void Start()
    {
        if (level == null) { Debug.LogError("[HeronWristPanel] 找不到 HeronLevel。", this); enabled = false; return; }
        if (font == null) Debug.LogError($"[HeronWristPanel] 沒有字型,請指定 {FontPath}", this);
        else font.TryAddCharacters("0123456789" + targetFormat + windowFormat + chaseText + approachText + deadText, out _);
    }

    void OnDestroy()
    {
        if (follower != null) Destroy(follower.gameObject);
    }

    void LateUpdate()
    {
        var phase = level.CurrentPhase;
        bool want = level.InLevel || phase == HeronLevel.Phase.Dead;
        if (!want) { SetShown(false); return; }
        if (root == null && !Build()) return;

        if (!Place()) { SetShown(false); return; }
        SetShown(true);
        Refresh(phase);
    }

    void SetShown(bool on)
    {
        if (follower != null && follower.gameObject.activeSelf != on) follower.gameObject.SetActive(on);
        if (!on) hasPose = false;
    }

    // ---------- 位置 ----------
    bool Place()
    {
        var rig = GuideRigUtil.FindRig();
        if (head == null) head = GuideRigUtil.ResolveHead(null, rig);
        Transform space = rig != null ? rig.trackingSpace : null;
        float scale = space != null ? space.lossyScale.x : 1f;

        Vector3 pos; Quaternion rot; Vector3 offset;
        bool handOk = hands != null && hands.UsingHands && hands.left.valid;
        if (handOk) lastHandSeen = Time.unscaledTime;

        if (handOk)
        {
            pos = hands.left.wrist; rot = hands.left.palmRotation; offset = wristOffsetMeters;
        }
        else if (hands != null && hands.UsingHands)
        {
            // 手部追蹤但這一幀沒追到:短時間內停在原地,太久才藏
            if (!hasPose || Time.unscaledTime - lastHandSeen > lostHandHideSeconds) return false;
            FaceHead();
            return true;
        }
        else
        {
            Transform a = rig != null ? (rig.leftControllerAnchor != null ? rig.leftControllerAnchor : rig.leftHandAnchor) : null;
            if (a == null) return false;
            pos = a.position; rot = a.rotation; offset = controllerOffsetMeters;
        }

        Vector3 target = pos + rot * (offset * scale);
        // 掛在 TrackingSpace 底下、用本地座標平滑:玩家移動(爬行、被舌頭拉)時面板跟著走,不會拖在後面
        if (space != null && follower.parent != space) { follower.SetParent(space, false); hasPose = false; }
        Vector3 local = space != null ? space.InverseTransformPoint(target) : target;
        if (!hasPose || followSmoothing <= 0f) follower.localPosition = local;
        else follower.localPosition = Vector3.Lerp(follower.localPosition, local, 1f - Mathf.Exp(-followSmoothing * Time.unscaledDeltaTime));
        follower.localScale = space != null ? Vector3.one : Vector3.one * scale;
        hasPose = true;
        FaceHead();
        return true;
    }

    void FaceHead()
    {
        if (head == null) return;
        Vector3 dir = follower.position - head.position;   // 畫布的 +Z 朝外(離開眼睛)
        if (dir.sqrMagnitude > 1e-10f) follower.rotation = Quaternion.LookRotation(dir, head.up);
    }

    // ---------- 內容 ----------
    void Refresh(HeronLevel.Phase phase)
    {
        string t; Color tc = textColor;
        float left = 0f, total = 0f;
        switch (phase)
        {
            case HeronLevel.Phase.ATarget:
                left = level.TargetSecondsLeft; total = level.TargetSecondsTotal;
                t = string.Format(targetFormat, Mathf.CeilToInt(left - 0.0001f));
                break;
            case HeronLevel.Phase.AWindow:
                left = level.WindowSecondsLeft; total = level.windowSeconds;
                t = string.Format(windowFormat, Mathf.CeilToInt(left - 0.0001f));
                break;
            case HeronLevel.Phase.BChase:
                t = chaseText; tc = chaseTextColor;
                break;
            case HeronLevel.Phase.Dead:
                t = deadText; tc = chaseTextColor;
                break;
            default:
                t = approachText;
                break;
        }
        if (t != shownText) { shownText = t; text.text = t; }
        text.color = tc;

        bool timer = total > 0f;
        if (barBack.gameObject.activeSelf != timer) barBack.gameObject.SetActive(timer);
        if (timer)
        {
            barFill.anchorMax = new Vector2(Mathf.Clamp01(left / total), 1f);
            barFillImage.color = left <= barDangerSeconds ? barDangerColor : left <= barWarnSeconds ? barWarnColor : barNormalColor;
        }

        int hp = level.Hp;
        if (shownHp >= 0 && hp < shownHp) { lostCell = hp; lostUntil = Time.unscaledTime + hpLostBlinkSeconds; }
        shownHp = hp;
        for (int i = 0; i < hpCells.Length; i++)
        {
            Color c = i < hp ? hpFullColor : hpEmptyColor;
            if (i == lostCell && Time.unscaledTime < lostUntil)
            {
                float k = 0.5f + 0.5f * Mathf.Cos(Time.unscaledTime * hpBlinkPerSecond * Mathf.PI * 2f);
                c = Color.Lerp(hpEmptyColor, hpFullColor, k);
            }
            hpCells[i].color = c;
        }
    }

    bool Build()
    {
        follower = new GameObject("天敵關手臂面板(執行時產生)").transform;

        var go = new GameObject("天敵關面板", typeof(RectTransform));
        go.layer = 5;
        root = (RectTransform)go.transform;
        root.SetParent(follower, false);
        var canvas = go.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.WorldSpace;
        root.sizeDelta = sizeMeters * UnitsPerMeter;
        root.localScale = Vector3.one / UnitsPerMeter;
        var bg = go.AddComponent<Image>();
        bg.color = backgroundColor;
        bg.raycastTarget = false;

        float m = barMarginMeters * UnitsPerMeter;
        float hpH = hpHeightMeters * UnitsPerMeter;
        float barH = barHeightMeters * UnitsPerMeter;
        float gap = hpGapMeters * UnitsPerMeter;

        // 血量格:最下面一排
        int n = Mathf.Max(1, level.MaxHp);
        hpCells = new Image[n];
        float width = sizeMeters.x * UnitsPerMeter - 2f * m;
        float cellW = (width - gap * (n - 1)) / n;
        for (int i = 0; i < n; i++)
        {
            var cell = NewRect("血量" + (i + 1), root);
            cell.anchorMin = cell.anchorMax = new Vector2(0f, 0f);
            cell.pivot = new Vector2(0f, 0f);
            cell.anchoredPosition = new Vector2(m + i * (cellW + gap), m);
            cell.sizeDelta = new Vector2(cellW, hpH);
            hpCells[i] = cell.gameObject.AddComponent<Image>();
            hpCells[i].raycastTarget = false;
        }

        // 倒數橫條:血量格上面
        barBack = NewRect("倒數橫條", root);
        barBack.anchorMin = new Vector2(0f, 0f);
        barBack.anchorMax = new Vector2(1f, 0f);
        barBack.pivot = new Vector2(0.5f, 0f);
        barBack.offsetMin = new Vector2(m, m + hpH + m);
        barBack.offsetMax = new Vector2(-m, m + hpH + m + barH);
        var back = barBack.gameObject.AddComponent<Image>();
        back.color = barBackColor;
        back.raycastTarget = false;
        barFill = NewRect("剩餘", barBack);
        barFill.anchorMin = Vector2.zero;
        barFill.anchorMax = Vector2.one;
        barFill.offsetMin = barFill.offsetMax = Vector2.zero;
        barFillImage = barFill.gameObject.AddComponent<Image>();
        barFillImage.raycastTarget = false;

        // 文字:上面剩下的空間
        var trt = NewRect("狀態", root);
        trt.anchorMin = Vector2.zero;
        trt.anchorMax = Vector2.one;
        trt.offsetMin = new Vector2(m, m + hpH + m + barH + m);
        trt.offsetMax = new Vector2(-m, -m);
        text = trt.gameObject.AddComponent<TextMeshProUGUI>();
        if (font != null) text.font = font;
        text.alignment = TextAlignmentOptions.Center;
        text.fontStyle = FontStyles.Bold;
        text.enableAutoSizing = true;
        text.fontSizeMin = 6f;
        text.fontSizeMax = sizeMeters.y * UnitsPerMeter * textHeightRatio;
        text.textWrappingMode = TextWrappingModes.NoWrap;
        text.raycastTarget = false;
        shownText = null;
        shownHp = -1;
        return true;
    }

    static RectTransform NewRect(string name, Transform parent)
    {
        var g = new GameObject(name, typeof(RectTransform));
        g.layer = 5;
        var rt = (RectTransform)g.transform;
        rt.SetParent(parent, false);
        return rt;
    }
}
