using System.Collections.Generic;
using System.Text;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

// AI 引導的字幕面板。
// - 指定 Panel Prefab(例如 Assets/HUDPanel/Canvas.prefab):執行時產生一份實例,不改 prefab。
//   也可以改指定場景裡已有的面板(Panel Instance),優先使用。兩個都沒有 → 自己做一塊半透明底板。
// - 面板掛在 TrackingSpace 底下,位置和大小都用「實際公尺」計算,
//   TrackingSpace 的縮放(rig 縮放,實驗室是 0.25)會自動乘上去,不寫死。
// - 位置:預設出現時擺在眼前後固定不動(不跟頭晃);換新台詞時面板不在視線內才重新擺。
//   Follow Head 打勾 = 舊做法:頭轉超過 Follow Angle 度,面板才平滑轉到頭前方。高度跟眼睛,再往上偏 Pitch Offset 度。
// - 台詞用 Assets/Fonts/NotoSansTC SDF.asset,開始時預先載入整份台詞的字並回報缺字。
// - 不改 Render Mode、不用 Overlay shader、不用 OVROverlayCanvas、不改 Layer 設定。
// 執行順序排在 InfoPanel 後面:黏在說明面板上時,讀到的是面板這一幀的位置,不會慢一幀晃動
[DefaultExecutionOrder(100)]
public class GuideSubtitle : MonoBehaviour
{
    [Header("來源")]
    [Tooltip("流程。留空 = 同一個物件上的 GuideRunner,再沒有就找場景裡第一個")]
    public GuideRunner runner;

    [Header("玩家(留空 = 從場景裡的 OVRCameraRig 讀)")]
    public OVRCameraRig rig;
    [Tooltip("頭(CenterEyeAnchor)")]
    public Transform head;
    [Tooltip("TrackingSpace(頭的父物件)。它的縮放 = rig 縮放")]
    public Transform trackingSpace;

    [Header("面板")]
    [Tooltip("執行時產生的面板 prefab(World Space Canvas)。不會修改 prefab 本身")]
    public GameObject panelPrefab;
    [Tooltip("場景裡已有的面板(Canvas 物件)。有指定就優先用它,不產生 prefab")]
    public Transform panelInstance;
    [Tooltip("面板裡放內容的子物件名稱(找不到就直接用面板根物件)")]
    public string contentChildName = "Panel";
    [Tooltip("執行時隱藏面板原本的內容(資源數值、環境數值、生命體徵、WARNING)。框線和光條保留")]
    public bool hideOriginalContent = true;
    [Tooltip("要隱藏的子物件名稱(Panel 底下的直接子物件,同名的全部隱藏)")]
    public List<string> originalContentNames = new List<string>
    {
        "ants", "water", "cristal",                       // 左側圖示(water 圖示和 Water Sample 標籤同名)
        "ANT", "Crystalline Energy",                       // 左側資源標籤
        "Title-Source Collect",                            // [ SOURCE COLLECTIONS ]
        "環竟標題", "環境標題",                             // [ ENVIRONMENT ](prefab 裡的名稱是「環竟標題」)
        "環境數值", "生命體徵數值",                          // 環境數值、生命體徵
        "warning", "warning (1)",                          // WARNING :: / You are under attack.
    };
    [Tooltip("關掉面板實例上的 GraphicRaycaster,避免擋住其他 UI 的點擊")]
    public bool disableRaycaster = true;

    [Header("大小與位置(實際公尺,會自動乘 rig 縮放)")]
    [Tooltip("面板實際寬度(公尺),高度依面板比例")]
    [Min(0.05f)] public float panelWidthMeters = 1.0f;
    [Tooltip("面板離眼睛多遠(公尺)")]
    [Min(0.2f)] public float distanceMeters = 1.6f;
    [Tooltip("上下角度偏移(度),正數往上")]
    [Range(-45f, 45f)] public float pitchOffsetDegrees = 10f;

    [Header("避開牆壁")]
    [Tooltip("面板和眼睛中間有牆時,拉近到牆前、等比例縮小,不會穿進牆裡")]
    public bool avoidWalls = true;
    [Tooltip("離牆幾公尺(實際公尺)")]
    public float wallMarginMeters = 0.1f;
    [Tooltip("面板下緣碰到地面(前面是上坡、土堆)時往上抬,不會穿進地裡")]
    public bool avoidGround = true;
    [Tooltip("面板下緣至少比地面高幾公尺(實際公尺)")]
    public float groundClearanceMeters = 0.03f;
    [Tooltip("最近離眼睛幾公尺")]
    public float minDistanceMeters = 0.35f;

    [Header("跟隨")]
    [Tooltip("不打勾(預設)= 面板出現時擺在眼前,之後固定不動,頭轉來轉去不會晃;換一句新台詞時,如果面板已經不在視線範圍內(超過 Replace Angle)才重新擺到眼前。\n打勾 = 舊做法:頭轉超過 Follow Angle 就平滑跟上")]
    public bool followHead = false;
    [Tooltip("固定模式:換新台詞時,頭和面板的水平角度差超過幾度才重新擺到眼前")]
    [Range(5f, 120f)] public float replaceAngleDegrees = 40f;
    [Tooltip("頭和面板的水平角度差超過幾度,面板才開始跟上")]
    [Range(1f, 90f)] public float followAngleDegrees = 20f;
    [Tooltip("跟上時角度差小於幾度就停下來")]
    [Range(0.5f, 20f)] public float settleAngleDegrees = 2f;
    [Tooltip("轉向的平滑時間(秒),越大越慢")]
    [Min(0.01f)] public float rotateSmoothTime = 0.35f;
    [Tooltip("位置(頭移動)的平滑時間(秒)")]
    [Min(0.01f)] public float positionSmoothTime = 0.25f;
    [Tooltip("頭和面板中心的位置差超過幾公尺就直接跳過去(例如重設視角)")]
    [Min(0.1f)] public float snapDistanceMeters = 0.6f;

    [Header("說明面板(InfoPanel)出現時")]
    [Tooltip("2026-12-22:打勾 = 說明面板顯示中時,字幕黏在面板上方或下方、和面板同方向同距離、一起移動縮放,兩塊不會疊在一起。面板收起後字幕回到眼前")]
    public bool dockAboveInfoPanel = true;
    public enum DockSide { Above, Below }
    [Tooltip("Below = 黏在面板下方說明欄的下面(說明面板會把字幕的高度算進去,和「開始」按鈕、地面保持距離);Above = 黏在面板上緣的上面")]
    public DockSide dockSide = DockSide.Below;
    [Tooltip("黏住時字幕寬度 = 說明面板寬度 × 這個比例")]
    [Range(0.4f, 1.5f)] public float dockWidthRatio = 0.9f;
    [Tooltip("字幕和面板之間的空隙(面板那個距離的實際公尺)")]
    [Min(0f)] public float dockGapMeters = 0.015f;

    [Header("面板高度跟著文字")]
    [Tooltip("2026-12-22:打勾 = 字幕底板的高度縮到剛好包住文字(上下留 Fit Padding),不再固定 900 單位高。框線和光條自動對齊新的上下緣")]
    public bool fitHeightToText = true;
    [Tooltip("文字上下各留多少(面板單位)")]
    [Min(0f)] public float fitPadding = 60f;
    [Tooltip("底板最矮多少(面板單位)")]
    [Min(50f)] public float fitMinHeight = 180f;

    [Header("文字")]
    [Tooltip("台詞字型。留空時在編輯器會自動填 Assets/Fonts/NotoSansTC SDF.asset")]
    public TMP_FontAsset font;
    [Tooltip("字高(面板單位;寬 1600 單位 = 1 公尺時,72 ≈ 4.5 公分)")]
    public float fontSize = 72f;
    [Tooltip("放不下時自動縮小到這個大小")]
    public float minFontSize = 48f;
    [Tooltip("粗體")]
    public bool bold = true;
    [Tooltip("文字框大小(面板單位)")]
    public Vector2 textBoxSize = new Vector2(1400f, 600f);
    [Tooltip("文字框相對面板中心的位置(面板單位)")]
    public Vector2 textBoxOffset = Vector2.zero;
    public Color textColor = Color.white;
    public Color instructionColor = new Color(0.55f, 0.9f, 1f, 1f);
    public Color hintColor = new Color(1f, 0.85f, 0.3f, 1f);
    [Tooltip("操作說明的字級(相對台詞)")]
    [Range(0.4f, 1.2f)] public float instructionScale = 0.8f;
    [Tooltip("面板底色的不透明度(0~1)。原本的 HUD 面板只有 0.23,後面的場景會透出來干擾閱讀")]
    [Range(0f, 1f)] public float backgroundAlpha = 0.92f;
    [Tooltip("沒指定面板時,自建底板的顏色")]
    public Color fallbackBackground = new Color(0f, 0.18f, 0.27f, 0.6f);

    [Tooltip("文字都是空的時隱藏面板")]
    public bool hideWhenEmpty = true;

    // 別的腳本暫時把字幕藏起來(例如天敵關進行時藏主引導);引導照常進行,只是不顯示
    public bool Suppressed { get; private set; }
    public void SetSuppressed(bool on)
    {
        if (Suppressed == on) return;
        Suppressed = on;
        Refresh();
    }

    [Header("進度條(GuideRunner.SetProgress 0~1 時顯示,例如膨脹量測維持姿勢)")]
    public Vector2 progressBarSize = new Vector2(1000f, 40f);
    [Tooltip("相對於面板中心的位置(面板單位)")]
    public Vector2 progressBarOffset = new Vector2(0f, -250f);
    public Color progressBackColor = new Color(1f, 1f, 1f, 0.25f);
    public Color progressFillColor = new Color(0.55f, 0.9f, 1f, 1f);

    const string FontPath = "Assets/Fonts/NotoSansTC SDF.asset";

    RectTransform panelRoot;
    TextMeshProUGUI text;
    bool built;
    bool visible;
    bool placed;
    float currentYaw, yawVelocity, targetYaw;
    bool following;
    Vector3 anchorPos, anchorVelocity;
    bool warnedNoSpace;
    RectTransform progressRoot, progressFill;
    string lastMain;
    float currentDist;
    bool checkReplace;
    RectTransform contentRect;
    bool docked;
    readonly Vector3[] corners = new Vector3[4];

    void Reset()
    {
#if UNITY_EDITOR
        if (font == null) font = UnityEditor.AssetDatabase.LoadAssetAtPath<TMP_FontAsset>(FontPath);
        if (panelPrefab == null) panelPrefab = UnityEditor.AssetDatabase.LoadAssetAtPath<GameObject>("Assets/HUDPanel/Canvas.prefab");
#endif
    }

    void Awake()
    {
        if (runner == null) runner = GetComponent<GuideRunner>();
        if (runner == null) runner = FindFirstObjectByType<GuideRunner>();
#if UNITY_EDITOR
        if (font == null) font = UnityEditor.AssetDatabase.LoadAssetAtPath<TMP_FontAsset>(FontPath);
#endif
    }

    void OnEnable() { if (runner != null) runner.DisplayChanged += Refresh; }
    void OnDisable() { if (runner != null) runner.DisplayChanged -= Refresh; }

    void Start()
    {
        if (runner == null) Debug.LogError("[Guide] GuideSubtitle 找不到 GuideRunner。", this);
        if (font == null) Debug.LogError($"[Guide] GuideSubtitle 沒有指定字型,中文會變方框。請指定 {FontPath}", this);
        PrewarmFont();
        Build();
        Refresh();
    }

    void OnDestroy()
    {
        Undock();
        // 只銷毀自己產生的面板;場景裡指定的面板不動
        if (panelRoot != null && panelInstance == null) Destroy(panelRoot.gameObject);
    }

    // ---------- 字型 ----------

    void PrewarmFont()
    {
        if (font == null || runner == null || runner.script == null) return;

        var chars = new HashSet<char>();
        var sb = new StringBuilder();
        foreach (char c in runner.script.CollectAllText())
            if (!char.IsControl(c) && chars.Add(c)) sb.Append(c);
        if (sb.Length == 0) return;

        bool ok = font.TryAddCharacters(sb.ToString(), out string missing);
        if (ok || string.IsNullOrEmpty(missing))
            Debug.Log($"[Guide] 字型 {font.name} 預先載入 {sb.Length} 個字,沒有缺字。");
        else
            Debug.LogWarning($"[Guide] 字型 {font.name} 缺字({missing.Length} 個):{missing}"
                             + (font.atlasPopulationMode != AtlasPopulationMode.Dynamic ? "(字型不是 Dynamic,無法在執行時加字)" : ""), this);
    }

    // ---------- 面板 ----------

    void Build()
    {
        if (built) return;
        built = true;

        if (panelInstance != null) panelRoot = panelInstance as RectTransform ?? panelInstance.GetComponent<RectTransform>();
        else if (panelPrefab != null)
        {
            var go = Instantiate(panelPrefab);
            go.name = panelPrefab.name + " (AI 引導)";
            panelRoot = go.GetComponent<RectTransform>();
        }
        if (panelRoot == null) panelRoot = BuildFallbackPanel();

        if (disableRaycaster)
            foreach (var r in panelRoot.GetComponentsInChildren<GraphicRaycaster>(true)) r.enabled = false;

        Transform content = panelRoot;
        if (!string.IsNullOrEmpty(contentChildName))
        {
            var c = panelRoot.Find(contentChildName);
            if (c != null) content = c;
        }

        contentRect = content as RectTransform;
        var bgImage = content.GetComponent<Image>();
        if (bgImage != null) { var c = bgImage.color; c.a = Mathf.Max(c.a, backgroundAlpha); bgImage.color = c; }

        if (hideOriginalContent && originalContentNames != null)
        {
            var hideSet = new HashSet<string>(originalContentNames);
            int hidden = 0;
            for (int i = 0; i < content.childCount; i++)
            {
                var child = content.GetChild(i);
                if (!hideSet.Contains(child.name)) continue;
                child.gameObject.SetActive(false);
                hidden++;
            }
            Debug.Log($"[Guide] 面板隱藏了 {hidden} 個原本的內容物件");
        }

        ReanchorDecorations(content);   // 要在加文字、進度條之前

        var textGo = new GameObject("GuideText", typeof(RectTransform));
        textGo.layer = content.gameObject.layer;
        var rt = (RectTransform)textGo.transform;
        rt.SetParent(content, false);
        rt.anchorMin = rt.anchorMax = rt.pivot = new Vector2(0.5f, 0.5f);
        rt.sizeDelta = textBoxSize;
        rt.anchoredPosition = textBoxOffset;
        rt.localScale = Vector3.one;
        rt.SetAsLastSibling();

        text = textGo.AddComponent<TextMeshProUGUI>();
        if (font != null) text.font = font;
        text.fontSize = fontSize;
        text.enableAutoSizing = true;
        text.fontSizeMax = fontSize;
        text.fontSizeMin = Mathf.Min(minFontSize, fontSize);
        text.fontStyle = bold ? FontStyles.Bold : FontStyles.Normal;
        text.alignment = TextAlignmentOptions.Center;
        text.textWrappingMode = TextWrappingModes.Normal;
        text.richText = true;
        text.raycastTarget = false;
        text.color = textColor;
        text.text = string.Empty;

        BuildProgressBar(content);
        SetVisible(false);
    }

    void BuildProgressBar(Transform content)
    {
        var back = new GameObject("GuideProgress", typeof(RectTransform));
        back.layer = content.gameObject.layer;
        progressRoot = (RectTransform)back.transform;
        progressRoot.SetParent(content, false);
        progressRoot.anchorMin = progressRoot.anchorMax = progressRoot.pivot = new Vector2(0.5f, 0.5f);
        progressRoot.sizeDelta = progressBarSize;
        progressRoot.anchoredPosition = progressBarOffset;
        progressRoot.localScale = Vector3.one;
        progressRoot.SetAsLastSibling();
        var bg = back.AddComponent<Image>();
        bg.color = progressBackColor;
        bg.raycastTarget = false;

        var fill = new GameObject("Fill", typeof(RectTransform));
        fill.layer = back.layer;
        progressFill = (RectTransform)fill.transform;
        progressFill.SetParent(progressRoot, false);
        progressFill.anchorMin = Vector2.zero;
        progressFill.anchorMax = new Vector2(0f, 1f);
        progressFill.offsetMin = progressFill.offsetMax = Vector2.zero;
        var img = fill.AddComponent<Image>();
        img.color = progressFillColor;
        img.raycastTarget = false;

        back.SetActive(false);
    }

    void UpdateProgressBar()
    {
        if (progressRoot == null || runner == null) return;
        float p = runner.Progress;
        bool show = p >= 0f;
        if (progressRoot.gameObject.activeSelf != show) progressRoot.gameObject.SetActive(show);
        if (show != fitProgress) { fitProgress = show; FitHeight(); }   // 進度條出現/收起:底板高度跟著變
        if (show) progressFill.anchorMax = new Vector2(Mathf.Clamp01(p), 1f);
    }

    RectTransform BuildFallbackPanel()
    {
        var go = new GameObject("AI 引導字幕(自建)", typeof(RectTransform));
        go.layer = 5;   // UI,和 HUD prefab 一樣
        var canvas = go.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.WorldSpace;
        var root = (RectTransform)go.transform;
        root.sizeDelta = new Vector2(1600f, 900f);

        var bg = new GameObject("Panel", typeof(RectTransform));
        bg.layer = 5;
        var brt = (RectTransform)bg.transform;
        brt.SetParent(root, false);
        brt.anchorMin = Vector2.zero;
        brt.anchorMax = Vector2.one;
        brt.offsetMin = brt.offsetMax = Vector2.zero;
        var img = bg.AddComponent<Image>();
        img.color = fallbackBackground;
        img.raycastTarget = false;
        return root;
    }

    // ---------- 顯示 ----------

    void Refresh()
    {
        if (!built || text == null || runner == null) return;

        string main = runner.MainText;
        string instr = runner.InstructionText;
        string hint = runner.HintText;

        var sb = new StringBuilder();
        bool hasHint = !string.IsNullOrEmpty(hint);
        if (hasHint && runner.HintReplacesLine)
            AppendColored(sb, hint, hintColor, 1f);
        else
        {
            if (!string.IsNullOrEmpty(main)) AppendColored(sb, main, textColor, 1f);
            if (hasHint) AppendColored(sb, hint, hintColor, 1f);
        }
        if (!string.IsNullOrEmpty(instr)) AppendColored(sb, instr, instructionColor, instructionScale);

        string newText = sb.ToString();
        if (newText != text.text && !string.IsNullOrEmpty(main) && main != lastMain) { lastMain = main; checkReplace = true; }
        text.text = newText;
        FitHeight();
        SetVisible(!Suppressed && runner.IsRunning && (!hideWhenEmpty || sb.Length > 0));
    }

    // ---------- 高度、寬度跟著文字 ----------

    float fullHeight;          // 面板原本的高度(單位),也是縮高度的上限
    float fullWidth;           // 面板原本的寬度(單位);面板實際公尺寬度以它為準,加寬時面板跟著變寬
    bool fitProgress;          // 目前有沒有替進度條留位置
    readonly List<RectTransform> textWidthBars = new List<RectTransform>();   // 上下兩條光條(「」形),寬度對齊文字

    // 縮高度、加寬前,把固定在原本位置的子物件(光條)改成對齊上緣/中間/下緣、左右邊,尺寸變了還在框線上
    void ReanchorDecorations(Transform content)
    {
        if (!fitHeightToText || panelRoot == null) return;
        fullHeight = panelRoot.rect.height > 1f ? panelRoot.rect.height : 900f;
        fullWidth = panelRoot.rect.width > 1f ? panelRoot.rect.width : 1600f;
        textWidthBars.Clear();
        for (int i = 0; i < content.childCount; i++)
        {
            if (!(content.GetChild(i) is RectTransform r) || !r.gameObject.activeSelf) continue;
            var p = r.anchoredPosition;
            Vector2 aMin = r.anchorMin, aMax = r.anchorMax;
            float newY = aMin.y;
            if (Mathf.Approximately(aMin.y, aMax.y))   // 上下拉伸的(框線、底圖)本來就會跟著
            {
                // 換算成「離下緣多少」,再看靠上、靠中間還是靠下
                float yFromBottom = aMin.y * fullHeight + p.y;
                float t = yFromBottom / fullHeight;
                newY = t > 0.75f ? 1f : t < 0.25f ? 0f : 0.5f;
                p.y = yFromBottom - newY * fullHeight;
                aMin.y = aMax.y = newY;
            }
            if (Mathf.Approximately(aMin.x, aMax.x))   // 左右:靠邊的跟著邊,中間的留在中間
            {
                float xFromLeft = aMin.x * fullWidth + p.x;
                float t = xFromLeft / fullWidth;
                float newX = t > 0.8f ? 1f : t < 0.2f ? 0f : 0.5f;
                p.x = xFromLeft - newX * fullWidth;
                aMin.x = aMax.x = newX;
                // 在上緣或下緣、水平置中的光條 = 文字上下的「」形光條
                if (newX == 0.5f && newY != 0.5f && Mathf.Abs(p.x) < 30f && r.name.StartsWith("LightBar")) textWidthBars.Add(r);
            }
            r.anchorMin = aMin; r.anchorMax = aMax;
            r.anchoredPosition = p;
        }
    }

    [Header("換行(避免最後一行只剩兩三個字)")]
    [Tooltip("2026-12-22:打勾 = 換行後某段最後一行少於 Min Last Line Chars 個字時,先把文字框(和面板)加寬到最多 Max Text Box Width;還是不行就改窄,讓每行字數平均")]
    public bool avoidShortLastLine = true;
    [Min(1)] public int minLastLineChars = 4;
    [Tooltip("文字框最寬多少(面板單位,原本 Text Box Size.x)")]
    public float maxTextBoxWidth = 1900f;
    [Tooltip("上下「」光條比文字寬多少(面板單位,左右合計)")]
    public float textBarExtra = 60f;
    [Tooltip("上下「」光條最短多少(面板單位)")]
    public float textBarMinWidth = 200f;

    void FitHeight()
    {
        if (!fitHeightToText || text == null || panelRoot == null || fullHeight <= 0f) return;
        var rt = text.rectTransform;
        // 先用原本字級排版;放不下才讓自動縮字接手
        text.enableAutoSizing = false;
        text.fontSize = fontSize;
        float w = avoidShortLastLine && !string.IsNullOrEmpty(text.text) ? ChooseWidth() : textBoxSize.x;
        float need = text.GetPreferredValues(text.text, w, 0f).y;
        text.enableAutoSizing = need > textBoxSize.y;
        float textH = Mathf.Min(need, textBoxSize.y) + 8f;

        float progH = fitProgress ? progressBarSize.y + 40f : 0f;
        float h = Mathf.Clamp(textH + progH + fitPadding * 2f, fitMinHeight, fullHeight);
        float panelW = Mathf.Max(fullWidth, w + (fullWidth - textBoxSize.x));
        panelRoot.SetSizeWithCurrentAnchors(RectTransform.Axis.Vertical, h);
        panelRoot.SetSizeWithCurrentAnchors(RectTransform.Axis.Horizontal, panelW);

        rt.sizeDelta = new Vector2(w, Mathf.Min(textH, h - progH));
        rt.anchoredPosition = new Vector2(textBoxOffset.x, progH * 0.5f);
        if (progressRoot != null)
            progressRoot.anchoredPosition = new Vector2(progressBarOffset.x, -h * 0.5f + fitPadding + progressBarSize.y * 0.5f);

        // 上下「」光條的寬度 = 文字實際寬度
        text.ForceMeshUpdate(true);
        float tw = string.IsNullOrEmpty(text.text) ? 0f : text.textBounds.size.x;
        foreach (var bar in textWidthBars)
            if (bar != null) bar.sizeDelta = new Vector2(Mathf.Clamp(tw + textBarExtra, textBarMinWidth, panelW - 80f), bar.sizeDelta.y);
    }

    // 找文字框寬度:先加寬,再改窄,第一個「沒有哪段最後一行太短」的寬度
    float ChooseWidth()
    {
        float baseW = textBoxSize.x;
        if (!HasShortLastLine(baseW)) return baseW;
        for (float w = baseW + 40f; w <= Mathf.Max(baseW, maxTextBoxWidth) + 0.1f; w += 40f)
            if (!HasShortLastLine(w)) return w;
        for (float w = baseW - 40f; w >= baseW * 0.6f; w -= 40f)
            if (!HasShortLastLine(w)) return w;
        return baseW;
    }

    bool HasShortLastLine(float w)
    {
        text.rectTransform.sizeDelta = new Vector2(w, 4000f);
        text.ForceMeshUpdate(true);
        var ti = text.textInfo;
        for (int i = 1; i < ti.lineCount; i++)
        {
            // 上一行是自己換行的(\n) → 這行是新段落的第一行,不算
            var prev = ti.lineInfo[i - 1];
            if (prev.lastCharacterIndex >= 0 && prev.lastCharacterIndex < ti.characterCount
                && ti.characterInfo[prev.lastCharacterIndex].character == '\n') continue;
            var li = ti.lineInfo[i];
            bool paragraphEnd = i == ti.lineCount - 1
                || (li.lastCharacterIndex >= 0 && li.lastCharacterIndex < ti.characterCount && ti.characterInfo[li.lastCharacterIndex].character == '\n');
            if (paragraphEnd && li.visibleCharacterCount < minLastLineChars) return true;
        }
        return false;
    }

    static void AppendColored(StringBuilder sb, string s, Color c, float scale)
    {
        if (sb.Length > 0) sb.Append('\n');
        sb.Append("<color=#").Append(ColorUtility.ToHtmlStringRGBA(c)).Append('>');
        if (!Mathf.Approximately(scale, 1f)) sb.Append("<size=").Append(Mathf.RoundToInt(scale * 100f)).Append("%>");
        // 台詞裡的 < 不當成標籤
        sb.Append(s.Replace("<", "<noparse><</noparse>"));
        if (!Mathf.Approximately(scale, 1f)) sb.Append("</size>");
        sb.Append("</color>");
    }

    void SetVisible(bool v)
    {
        if (panelRoot == null) return;
        if (v && !visible) placed = false;   // 重新出現時直接放到頭前方
        if (!v && docked) { docked = false; Undock(); }   // 字幕藏起來:說明面板不用再替它留位置
        visible = v;
        if (panelRoot.gameObject.activeSelf != v) panelRoot.gameObject.SetActive(v);
    }

    // ---------- 跟隨 ----------

    void LateUpdate()
    {
        if (!visible || panelRoot == null) return;
        UpdateProgressBar();

        if (rig == null) rig = GuideRigUtil.FindRig();
        var space = GuideRigUtil.ResolveTrackingSpace(trackingSpace, rig);
        var h = GuideRigUtil.ResolveHead(head, rig);
        if (h == null) return;

        if (space == null && !warnedNoSpace)
        {
            warnedNoSpace = true;
            Debug.LogWarning("[Guide] 找不到 TrackingSpace,字幕用世界座標、不乘 rig 縮放。", this);
        }
        if (panelRoot.parent != space)
        {
            panelRoot.SetParent(space, false);
            GuideRigUtil.WarnIfNonUniform(space, this, "字幕");
            if (space != null) Debug.Log($"[Guide] 字幕掛到 {space.name} 底下,rig 縮放 = {space.lossyScale.x:F4}");
            placed = false;
        }

        // 面板的設計寬度(單位),1600 單位 → panelWidthMeters 公尺
        // 以原本寬度換算公尺:文字加寬時面板跟著變寬,字的大小不變
        float unitsWide = fullWidth > 1f ? fullWidth : panelRoot.rect.width > 1f ? panelRoot.rect.width : 1600f;
        panelRoot.localScale = Vector3.one * (panelWidthMeters / unitsWide);

        if (dockAboveInfoPanel && TryDockAboveInfoPanel(h.position, unitsWide)) return;
        if (docked) { docked = false; placed = false; currentDist = 0f; Undock(); }   // 面板收起:字幕回到眼前

        Vector3 headPos = GuideRigUtil.ToLocal(space, h.position);   // 實際公尺(TrackingSpace 本地)
        float headYaw = GuideRigUtil.LocalYaw(h, space);
        float dt = Time.deltaTime;

        if (!placed)
        {
            placed = true;
            currentYaw = targetYaw = headYaw;
            yawVelocity = 0f;
            following = false;
            anchorPos = headPos;
            anchorVelocity = Vector3.zero;
        }
        else if (!followHead)
        {
            // 固定模式:不跟頭轉、不跟頭平移。只有換新台詞且面板不在視線內,或頭離太遠(傳送、重設視角)才重新擺
            float diff = Mathf.Abs(Mathf.DeltaAngle(currentYaw, headYaw));
            if (checkReplace && diff > replaceAngleDegrees) currentYaw = headYaw;
            if ((headPos - anchorPos).magnitude > snapDistanceMeters) { anchorPos = headPos; currentYaw = headYaw; }
        }
        else
        {
            float diff = Mathf.Abs(Mathf.DeltaAngle(currentYaw, headYaw));
            if (!following && diff > followAngleDegrees) following = true;
            if (following)
            {
                targetYaw = headYaw;
                if (diff < settleAngleDegrees) following = false;
            }
            currentYaw = Mathf.SmoothDampAngle(currentYaw, targetYaw, ref yawVelocity, rotateSmoothTime, Mathf.Infinity, dt);

            if ((headPos - anchorPos).magnitude > snapDistanceMeters) { anchorPos = headPos; anchorVelocity = Vector3.zero; }
            else anchorPos = Vector3.SmoothDamp(anchorPos, headPos, ref anchorVelocity, positionSmoothTime, Mathf.Infinity, dt);
        }

        checkReplace = false;
        Quaternion rot = Quaternion.Euler(-pitchOffsetDegrees, currentYaw, 0f);
        // 前面有牆:拉近到牆前、等比例縮小(看起來一樣大),離開牆邊再慢慢回到原本距離
        float wantDist = distanceMeters;
        if (avoidWalls && space != null)
        {
            float s = Mathf.Max(1e-4f, space.lossyScale.x);
            Vector3 dirW = space.TransformDirection(rot * Vector3.forward);
            Vector3 fromW = space.TransformPoint(anchorPos);
            float clear = GuideRigUtil.ClearDistance(fromW, dirW, (distanceMeters + wallMarginMeters) * s) / s;
            wantDist = Mathf.Clamp(clear - wallMarginMeters, minDistanceMeters, distanceMeters);
        }
        // 前面是比眼睛還高的土堆/上坡:往上抬也不夠,就拉近到土堆前面(和牆一樣)
        if (avoidGround && space != null)
        {
            float step = Mathf.Max(0.05f, (distanceMeters - minDistanceMeters) / 8f);
            for (float d = wantDist; d > minDistanceMeters; d -= step)
            {
                if (GroundOk(rot, d, unitsWide, space)) break;
                wantDist = Mathf.Max(minDistanceMeters, d - step);
            }
        }
        // 變近要馬上(不然會先穿進牆),變遠慢慢來
        currentDist = currentDist <= 0f || wantDist < currentDist ? wantDist : Mathf.MoveTowards(currentDist, wantDist, dt * 0.8f);
        float f = currentDist / distanceMeters;
        panelRoot.localScale = Vector3.one * (panelWidthMeters / unitsWide * f);
        Vector3 local = PanelLocal(rot, currentDist, unitsWide, space);
        panelRoot.localPosition = local;
        panelRoot.localRotation = rot;   // Canvas 的正面朝 -Z,所以 +Z 朝外 = 面向玩家
    }

    // 面板放在 dist 時的位置(地面凹凸:下緣碰到地面就往上抬,最多抬到眼睛高度)
    Vector3 PanelLocal(Quaternion rot, float dist, float unitsWide, Transform space)
    {
        Vector3 local = anchorPos + rot * Vector3.forward * dist;
        if (!avoidGround || space == null) return local;
        float s = Mathf.Max(1e-4f, space.lossyScale.x);
        float f = dist / distanceMeters;
        float halfH = PanelHalfHeight(unitsWide, f);
        Vector3 bottomW = space.TransformPoint(local - rot * Vector3.up * halfH);
        float eyeY = space.TransformPoint(anchorPos).y;
        Vector3 lifted = GuideRigUtil.KeepAboveGround(bottomW, eyeY, groundClearanceMeters * s, panelWidthMeters * f * 0.4f * s);
        if (lifted.y > bottomW.y) local += space.InverseTransformVector(Vector3.up * (lifted.y - bottomW.y));
        return local;
    }

    float PanelHalfHeight(float unitsWide, float f) =>
        (panelRoot.rect.height > 1f ? panelRoot.rect.height : 900f) * 0.5f * (panelWidthMeters / unitsWide * f);

    // 放在 dist 時,面板下緣(左、中、右)都在地面上方(從上往下找地面)
    bool GroundOk(Quaternion rot, float dist, float unitsWide, Transform space)
    {
        float s = Mathf.Max(1e-4f, space.lossyScale.x);
        float f = dist / distanceMeters;
        Vector3 local = PanelLocal(rot, dist, unitsWide, space);
        Vector3 bottom = local - rot * Vector3.up * PanelHalfHeight(unitsWide, f);
        float halfW = panelWidthMeters * f * 0.45f;
        for (int i = -1; i <= 1; i++)
        {
            Vector3 w = space.TransformPoint(bottom + rot * Vector3.right * (halfW * i));
            if (Physics.Raycast(w + Vector3.up * (0.6f * s), Vector3.down, out RaycastHit h, 0.6f * s, ~(1 << 2), QueryTriggerInteraction.Ignore)
                && !GuideRigUtil.IsPlayer(h.collider)) return false;
        }
        return true;
    }

    InfoPanel dockedTo;

    void Undock()
    {
        if (dockedTo != null) dockedTo.SetExtraBelow(0f);
        dockedTo = null;
    }

    // 說明面板顯示中:字幕黏在面板上方或下方,同方向、同距離、寬度跟面板成比例(面板跟頭轉、靠牆縮小時字幕一起)
    bool TryDockAboveInfoPanel(Vector3 eye, float unitsWide)
    {
        var info = InfoPanel.NearestShown(eye);
        if (info != dockedTo) Undock();
        if (info == null || !info.TryGetTopEdge(out Vector3 top, out Quaternion rot, out float widthWorld)) return false;
        var box = contentRect != null ? contentRect : panelRoot;

        panelRoot.rotation = rot;
        panelRoot.localScale = Vector3.one * (panelWidthMeters / unitsWide);
        box.GetWorldCorners(corners);                 // 0 左下、1 左上、2 右上、3 右下
        float curW = Vector3.Distance(corners[0], corners[3]);
        if (curW < 1e-6f) return false;
        // 量到的是加寬後的寬度,換回原本寬度再對齊(加寬的字幕比面板寬一些,字的大小不變)
        float baseRatio = fullWidth > 1f && box.rect.width > 1f ? box.rect.width / fullWidth : 1f;
        panelRoot.localScale *= widthWorld * dockWidthRatio / curW * baseRatio;

        // 面板寬度 = info.widthMeters 實際公尺 → 世界單位比例,用來換算空隙
        float metersToWorld = widthWorld / Mathf.Max(0.01f, info.widthMeters);
        float gapWorld = dockGapMeters * metersToWorld;
        box.GetWorldCorners(corners);
        float heightWorld = Vector3.Distance(corners[0], corners[1]);
        Vector3 up = rot * Vector3.up;
        dockedTo = info;

        if (dockSide == DockSide.Below)
        {
            // 先告訴面板下面多了多高,面板會往上抬(避開按鈕、地面),再讀抬完的下緣
            info.SetExtraBelow((heightWorld + gapWorld) / metersToWorld);
            if (!info.TryGetBottomEdge(out Vector3 bottom, out rot, out _)) return false;
            panelRoot.rotation = rot;
            box.GetWorldCorners(corners);
            Vector3 topMid = (corners[1] + corners[2]) * 0.5f;
            panelRoot.position += bottom - up * gapWorld - topMid;
        }
        else
        {
            info.SetExtraBelow(0f);
            Vector3 bottomMid = (corners[0] + corners[3]) * 0.5f;
            panelRoot.position += top + up * gapWorld - bottomMid;
        }

        if (!docked) { docked = true; Debug.Log($"[Guide] 字幕黏到說明面板 {info.name} {(dockSide == DockSide.Below ? "下方" : "上方")}"); }
        return true;
    }

}
