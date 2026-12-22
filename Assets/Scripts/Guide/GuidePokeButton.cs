using System.Collections;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

// 通用的「伸手去碰」按鈕:左右手把任何一支碰到按鈕並停留 Dwell Seconds 秒,就發出 GuideEvents.Raise(Event Name)。
// 用手把錨點和按鈕的距離判斷,不用物理碰撞、不用 Interaction SDK。
// 繼續按鈕:Event Name = continue,指定 Runner → 只在當前步驟允許繼續時顯示(台詞出現後延遲 Appear Delay 秒)。
// 之後噴射螞蟻的按鈕也用這個元件(Runner 留空 = 一直顯示,Placement 選 Manual 自己擺位置)。
//
// 外觀:Sprite 留空 = 陽春方塊 + 文字;指定 Sprite = 用設計師的圖。按下時變色並往裡陷。
public class GuidePokeButton : MonoBehaviour
{
    public enum Placement
    {
        BodyRelative,   // 身體前方、胸口高度,跟身體水平方向(不跟頭轉),位置用實際公尺 × rig 縮放
        Manual,         // 不移動,用這個物件在場景裡的位置(大小仍用實際公尺 × 父物件縮放)
    }

    [Header("事件")]
    [Tooltip("碰到時發出的事件名稱")]
    public string eventName = GuideEvents.Continue;

    [Header("什麼時候顯示")]
    [Tooltip("指定 = 只在這個 GuideRunner 當前步驟允許繼續時顯示;留空 = 一直顯示")]
    public GuideRunner runner;
    [Tooltip("步驟開始(台詞出現)後延遲幾秒才顯示,避免誤觸")]
    [Min(0f)] public float appearDelay = 1f;

    [Header("玩家(留空 = 從場景裡的 OVRCameraRig 讀)")]
    public OVRCameraRig rig;
    public Transform head;
    public Transform trackingSpace;
    public Transform leftHand;
    public Transform rightHand;
    [Tooltip("身體方向參考(例如 Player/LizardBody)。留空 = 按鈕出現當下的頭水平方向,之後不跟頭轉")]
    public Transform bodyReference;

    [Header("位置(實際公尺,自動乘 rig 縮放)")]
    public Placement placement = Placement.BodyRelative;
    [Tooltip("往前幾公尺(從頭的水平位置算)")]
    public float forwardMeters = 0.4f;
    [Tooltip("比眼睛低幾公尺(胸口高度)")]
    public float belowEyeMeters = 0.3f;
    [Tooltip("左右偏移(公尺),正數往右")]
    public float sideMeters = 0f;
    [Tooltip("按鈕不會埋進地裡:下緣至少離地面幾公尺(實際公尺)")]
    public float groundClearanceMeters = 0.05f;
    [Tooltip("按鈕下緣至少比地面高幾公尺(實際公尺)。坐著玩時地面 = 手放在桌上/腿上的高度,按鈕太低手會先碰到地面(被當成爬行、手把震動)碰不到按鈕")]
    public float handAboveGroundMeters = 0.15f;
    [Tooltip("前面有牆時,按鈕擺在牆前面幾公尺(實際公尺)")]
    public float wallMarginMeters = 0.06f;
    [Tooltip("頭離按鈕出現時的位置超過幾公尺,或身體轉超過 Recenter Angle,就重新擺位置")]
    public float recenterDistanceMeters = 0.35f;
    public float recenterAngleDegrees = 45f;

    [Header("大小與判定(實際公尺)")]
    public Vector2 sizeMeters = new Vector2(0.14f, 0.07f);
    [Tooltip("手把錨點離按鈕中心多近算碰到")]
    public float touchRadiusMeters = 0.07f;
    [Tooltip("手把錨點往手把前方偏移多少當作「指尖」(錨點在握把附近)")]
    public float tipForwardMeters = 0.05f;
    [Tooltip("打勾 = 用手(手部追蹤)時改用 HandInput 的食指指尖判斷;拿手把時照舊用錨點")]
    public bool useHandTrackingFingertip = true;
    [Tooltip("碰到後停留幾秒才算按下")]
    [Min(0f)] public float dwellSeconds = 0.2f;
    [Tooltip("除了中心圓球,按鈕整個面(含圖示)前後這個盒子裡也算碰到:邊緣多放寬幾公尺")]
    public float touchBoxMarginMeters = 0.03f;
    [Tooltip("盒子往玩家這側多厚 / 往按鈕後面多深(手伸過頭穿到後面也算)")]
    public float touchBoxFrontMeters = 0.05f, touchBoxBackMeters = 0.12f;
    [Tooltip("拿手把時,蜥蜴手模型指尖在手把錨點座標裡的位置(實際公尺)。看得到的蜥蜴手碰到也算")]
    public Vector3 lizardFingertipOffset = new Vector3(0f, -0.04f, 0.09f);
    [Tooltip("手一下子穿過按鈕面(沒停留)也算按下")]
    public bool pressOnPassThrough = true;
    [Tooltip("左手能按。按鈕掛在左手臂上(GuideAttachToArm)時要關掉")]
    public bool acceptLeftHand = true;
    [Tooltip("右手能按。按鈕掛在右手臂上時要關掉")]
    public bool acceptRightHand = true;
    [Tooltip("除錯:按鈕顯示時每隔幾秒記錄左右手有沒有追蹤到、指尖離按鈕多遠(實際公尺)。0 = 不記錄")]
    [Min(0f)] public float logHandsEverySeconds = 0f;

    [Header("外觀")]
    [Tooltip("按鈕底圖。留空 = 陽春方塊")]
    public Sprite sprite;
    public string label = "繼續";
    [Tooltip("文字字型。留空時在編輯器會自動填 Assets/Fonts/NotoSansTC SDF.asset")]
    public TMP_FontAsset font;
    public Color normalColor = new Color(0.1f, 0.55f, 0.75f, 0.9f);
    public Color hoverColor = new Color(0.2f, 0.8f, 1f, 0.95f);
    public Color pressedColor = new Color(0.3f, 1f, 0.5f, 1f);
    public Color labelColor = Color.white;
    [Tooltip("按下時往裡陷幾公尺")]
    public float pressDepthMeters = 0.015f;
    [Tooltip("按下效果持續幾秒")]
    public float pressedFeedbackSeconds = 0.25f;

    [Header("立體圖示(任務選單的傳送門)")]
    [Tooltip("指定 = 文字按鈕上方多放一個縮小的模型(例如傳送門),整組(模型 + 文字)的中心是碰觸判定的中心。留空 = 只有文字按鈕")]
    public GameObject iconPrefab;
    [Tooltip("模型等比例縮放到塞得進這個寬 x 高(實際公尺)")]
    public Vector2 iconSizeMeters = new Vector2(0.17f, 0.14f);
    [Tooltip("模型下緣和文字按鈕之間的空隙(實際公尺)")]
    public float iconGapMeters = 0.01f;
    [Tooltip("模型繞垂直軸轉幾度才會正面朝玩家")]
    public float iconYaw = 180f;
    [Tooltip("手碰到時模型放大幾倍")]
    public float iconHoverScale = 1.1f;
    [Tooltip("勾選 = 模型上有貼圖的材質(門裡的圖片)改成不受光照,顯示圖片原本的顏色;不勾 = 照場景光照(暗的地方會變暗)")]
    public bool iconImagesUnlit = true;

    [Header("新手提示")]
    [Tooltip("按鈕上方顯示上下跳動的「伸手碰這裡 ▼」,按鈕一閃一閃。玩家總共按過 Hint Until Presses 次按鈕後就不再顯示(整個 App 共用)")]
    public bool showTouchHint = true;
    public string touchHintText = "伸手碰這裡";
    [Min(0)] public int hintUntilPresses = 2;
    [Tooltip("大於 0 = 不看全部按鈕的次數,改成這顆按鈕自己被按過幾次以前都顯示提示(例如每關的說明面板「開始」各提醒一次)")]
    [Min(0)] public int hintUntilOwnPresses = 0;
    public Color touchHintColor = new Color(1f, 0.85f, 0.3f, 1f);
    [Tooltip("有指定 Runner 時,新手提示期間在字幕下方多顯示這一行(字幕在上面,玩家不一定會低頭看到按鈕)。留空 = 不顯示")]
    public string touchHintInstruction = "低頭看胸前的按鈕　伸手碰一下";

    // 這次開 App 以來,所有按鈕總共被按了幾次(超過就不再顯示新手提示)
    public static int TotalPresses { get; private set; }
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetPresses() => TotalPresses = 0;

    [Header("震動")]
    [Range(0f, 1f)] public float hapticAmplitude = 0.6f;
    public float hapticSeconds = 0.08f;

    [Header("時間")]
    [Tooltip("打勾 = 停留判定、按下效果用真實時間(暫停選單的按鈕要勾,遊戲暫停 timeScale = 0 時才按得下去)")]
    public bool useUnscaledTime = false;

    float Now => useUnscaledTime ? Time.unscaledTime : Time.time;
    float Dt => useUnscaledTime ? Time.unscaledDeltaTime : Time.deltaTime;

    // 換文字(例如「噴射」→「噴射中」、「重新開始」→「再碰一次確認」)
    public void SetLabel(string text)
    {
        label = text;
        if (labelText != null) labelText.text = text;
    }

    const string FontPath = "Assets/Fonts/NotoSansTC SDF.asset";
    const float MillimetersPerMeter = 1000f;   // 畫布 1 單位 = 1 公釐

    RectTransform visualRoot;   // 世界空間畫布
    RectTransform faceRect;     // 會往裡陷的部分
    Image face;
    TextMeshProUGUI labelText;
    Transform iconRoot;         // 立體圖示的中心(碰到時放大)
    RectTransform hintRect;
    TextMeshProUGUI hintText;
    bool shown;
    float showAllowedAt = -1f;
    int lastStepIndex = -2;
    int lastPageIndex = -1;
    bool placedOnce;
    Vector3 placedHeadPos;
    float placedYaw;
    float leftDwell, rightDwell;
    bool armed;               // 手要先離開按鈕範圍,才能再按(避免一出現就被手壓著觸發)
    float pressedUntil = -1f;
    bool hovering;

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
        // 頭盔上沒有編輯器自動填字型:沒指定字型時借場景裡字幕/說明面板的中文字型(不然中文字會顯示不出來)
        if (font == null) font = FindSceneFont();
        // 暫停選單的按鈕擠在一起,「伸手碰這裡」提示會蓋到別的按鈕:不顯示
        if (!string.IsNullOrEmpty(eventName) && eventName.StartsWith("pause_")) showTouchHint = false;
        BuildVisual();
        SetShown(false);
    }

    static TMP_FontAsset FindSceneFont()
    {
        foreach (var sub in FindObjectsByType<GuideSubtitle>(FindObjectsInactive.Include, FindObjectsSortMode.None))
            if (sub.font != null) return sub.font;
        foreach (var p in FindObjectsByType<InfoPanel>(FindObjectsInactive.Include, FindObjectsSortMode.None))
            if (p.font != null) return p.font;
        foreach (var b in FindObjectsByType<GuidePokeButton>(FindObjectsInactive.Include, FindObjectsSortMode.None))
            if (b.font != null) return b.font;
        return null;
    }

    void Start()
    {
        if (font != null && !string.IsNullOrEmpty(label) && !font.TryAddCharacters(label, out string missing) && !string.IsNullOrEmpty(missing))
            Debug.LogWarning($"[Guide] 按鈕字型缺字:{missing}", this);
    }

    // ---------- 外觀 ----------

    void BuildVisual()
    {
        var go = new GameObject("按鈕外觀", typeof(RectTransform));
        go.layer = 5;
        visualRoot = (RectTransform)go.transform;
        visualRoot.SetParent(transform, false);
        var canvas = go.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.WorldSpace;
        visualRoot.sizeDelta = sizeMeters * MillimetersPerMeter;
        visualRoot.localScale = Vector3.one / MillimetersPerMeter;

        var faceGo = new GameObject("底圖", typeof(RectTransform));
        faceGo.layer = 5;
        faceRect = (RectTransform)faceGo.transform;
        faceRect.SetParent(visualRoot, false);
        faceRect.anchorMin = Vector2.zero;
        faceRect.anchorMax = Vector2.one;
        faceRect.offsetMin = faceRect.offsetMax = Vector2.zero;
        face = faceGo.AddComponent<Image>();
        face.sprite = sprite;
        face.type = sprite != null && sprite.border != Vector4.zero ? Image.Type.Sliced : Image.Type.Simple;
        face.raycastTarget = false;
        face.color = normalColor;

        var textGo = new GameObject("文字", typeof(RectTransform));
        textGo.layer = 5;
        var trt = (RectTransform)textGo.transform;
        trt.SetParent(faceRect, false);
        trt.anchorMin = Vector2.zero;
        trt.anchorMax = Vector2.one;
        trt.offsetMin = trt.offsetMax = Vector2.zero;
        labelText = textGo.AddComponent<TextMeshProUGUI>();
        if (font != null) labelText.font = font;
        labelText.text = label;
        labelText.color = labelColor;
        labelText.alignment = TextAlignmentOptions.Center;
        labelText.enableAutoSizing = true;
        labelText.fontSizeMin = 8f;
        labelText.fontSizeMax = sizeMeters.y * MillimetersPerMeter * 0.55f;
        labelText.textWrappingMode = TextWrappingModes.NoWrap;
        labelText.raycastTarget = false;

        // 新手提示:按鈕上方「伸手碰這裡 ▼」
        var hintGo = new GameObject("新手提示", typeof(RectTransform));
        hintGo.layer = 5;
        hintRect = (RectTransform)hintGo.transform;
        hintRect.SetParent(visualRoot, false);
        hintRect.anchorMin = hintRect.anchorMax = new Vector2(0.5f, 1f);
        hintRect.pivot = new Vector2(0.5f, 0f);
        hintRect.sizeDelta = new Vector2(Mathf.Max(sizeMeters.x, 0.16f) * MillimetersPerMeter, 70f);
        hintText = hintGo.AddComponent<TextMeshProUGUI>();
        if (font != null) hintText.font = font;
        hintText.text = AllowTouchHint ? touchHintText + "\n▼" : "▼";
        hintText.color = touchHintColor;
        hintText.alignment = TextAlignmentOptions.Bottom;
        hintText.fontSize = 24f;
        hintText.lineSpacing = -20f;
        hintText.fontStyle = FontStyles.Bold;
        hintText.textWrappingMode = TextWrappingModes.NoWrap;
        hintText.raycastTarget = false;

        if (iconPrefab != null) BuildIcon();
    }

    // 圖示加上空隙的高度(實際公尺);沒有圖示 = 0
    float IconBlockHeight => iconPrefab != null ? iconSizeMeters.y + iconGapMeters : 0f;
    float TotalHeight => sizeMeters.y + IconBlockHeight;
    float TotalWidth => iconPrefab != null ? Mathf.Max(sizeMeters.x, iconSizeMeters.x) : sizeMeters.x;

    // 文字按鈕往下移、模型放在上面,整組以這個物件為中心
    void BuildIcon()
    {
        visualRoot.localPosition = Vector3.down * (IconBlockHeight * 0.5f);
        labelText.margin = new Vector4(12f, 0f, 12f, 0f);   // 長的名稱(拿取 USB)不要頂到框邊(公釐)

        iconRoot = new GameObject("立體圖示").transform;
        iconRoot.SetParent(visualRoot, false);
        iconRoot.localPosition = Vector3.up * ((sizeMeters.y * 0.5f + iconGapMeters + iconSizeMeters.y * 0.5f) * MillimetersPerMeter);

        var fit = new GameObject("縮放").transform;
        fit.SetParent(iconRoot, false);
        fit.localRotation = Quaternion.Euler(0f, iconYaw, 0f);
        Instantiate(iconPrefab, fit, false);

        // 用 fit 座標量模型的範圍,再縮放、置中
        var renderers = fit.GetComponentsInChildren<Renderer>(true);
        bool any = false;
        Bounds b = default;
        foreach (var r in renderers)
        {
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            if (iconImagesUnlit) r.sharedMaterials = UnlitImageMaterials(r.sharedMaterials);
            Matrix4x4 m = fit.worldToLocalMatrix * r.transform.localToWorldMatrix;
            Bounds lb = r.localBounds;
            for (int i = 0; i < 8; i++)
            {
                Vector3 corner = lb.center + Vector3.Scale(lb.extents, new Vector3((i & 1) == 0 ? -1f : 1f, (i & 2) == 0 ? -1f : 1f, (i & 4) == 0 ? -1f : 1f));
                Vector3 c = m.MultiplyPoint3x4(corner);
                if (!any) { b = new Bounds(c, Vector3.zero); any = true; }
                else b.Encapsulate(c);
            }
        }
        if (!any || b.size.x < 1e-6f || b.size.y < 1e-6f)
        {
            Debug.LogWarning($"[Guide] 按鈕「{label}」的立體圖示沒有可見的模型", this);
            return;
        }
        float scale = Mathf.Min(iconSizeMeters.x / b.size.x, iconSizeMeters.y / b.size.y) * MillimetersPerMeter;
        fit.localScale = Vector3.one * scale;
        fit.localPosition = -(fit.localRotation * (b.center * scale));
        foreach (var t in iconRoot.GetComponentsInChildren<Transform>(true)) t.gameObject.layer = visualRoot.gameObject.layer;
    }

    // 圖片材質(URP/Lit + 貼圖)換成 URP/Unlit 的複本:場景很暗時圖片才不會跟著變暗。
    // 沒有貼圖的(門框、水晶)不動,保留原本的光影。同一個材質只複製一次,三個按鈕共用。
    static readonly Dictionary<Material, Material> unlitCopies = new Dictionary<Material, Material>();
    static Shader unlitShader;

    static Material[] UnlitImageMaterials(Material[] mats)
    {
        if (unlitShader == null) unlitShader = Shader.Find("Universal Render Pipeline/Unlit");
        if (unlitShader == null) return mats;
        var result = (Material[])mats.Clone();
        for (int i = 0; i < result.Length; i++)
        {
            var src = result[i];
            if (src == null || src.shader == unlitShader || !src.HasProperty("_BaseMap") || src.GetTexture("_BaseMap") == null) continue;
            if (!unlitCopies.TryGetValue(src, out var copy) || copy == null)
            {
                copy = new Material(unlitShader) { name = src.name + " (原色)" };
                copy.SetTexture("_BaseMap", src.GetTexture("_BaseMap"));
                copy.SetTextureScale("_BaseMap", src.GetTextureScale("_BaseMap"));
                copy.SetTextureOffset("_BaseMap", src.GetTextureOffset("_BaseMap"));
                if (src.HasProperty("_BaseColor")) copy.SetColor("_BaseColor", src.GetColor("_BaseColor"));
                unlitCopies[src] = copy;
            }
            result[i] = copy;
        }
        return result;
    }

    void SetShown(bool v)
    {
        if (shown == v && visualRoot != null && visualRoot.gameObject.activeSelf == v) return;
        shown = v;
        if (visualRoot != null) visualRoot.gameObject.SetActive(v);
        leftDwell = rightDwell = 0f;
        System.Array.Clear(hasPrev, 0, hasPrev.Length); hasPrevCenter = false;
        hovering = false;
        if (v) { armed = false; placedOnce = false; }
    }

    // ---------- 每幀 ----------

    void Update()
    {
        UpdateVisibility();
        UpdateHintInstruction();
        if (!shown) return;

        if (rig == null) rig = GuideRigUtil.FindRig();
        var space = GuideRigUtil.ResolveTrackingSpace(trackingSpace, rig);
        var h = GuideRigUtil.ResolveHead(head, rig);

        if (placement == Placement.BodyRelative && h != null) UpdatePlacement(space, h);

        UpdateTouch(space);
        UpdateFeedback();
    }

    bool ownsInstruction;

    int ownPresses;
    // 2026-12-21 使用者要求拿掉「伸手碰這裡 ▼」字樣(和字幕下方的「低頭看胸前的按鈕 伸手碰一下」):全部按鈕一起關。
    // 場景裡的 Show Touch Hint 勾選照舊保留,要恢復就把這個改回 true
    public static bool AllowTouchHint = false;
    // 2026-12-21 使用者:文字拿掉,但上下跳動的箭頭 ▼ 要保留。只有箭頭時每顆按鈕都一直顯示(手碰到、按下時藏起來),不閃按鈕、不加字幕說明
    public static bool AllowTouchArrow = true;
    bool ArrowOnly => !HintActive && AllowTouchArrow && showTouchHint;
    bool HintActive => AllowTouchHint && showTouchHint && (hintUntilOwnPresses > 0 ? ownPresses < hintUntilOwnPresses : TotalPresses < hintUntilPresses);

    // 新手提示期間,在字幕下方說明按鈕在哪(只在字幕下方沒有別的額外說明時才放,收的時候只收自己放的)
    void UpdateHintInstruction()
    {
        if (runner == null || string.IsNullOrEmpty(touchHintInstruction)) return;
        bool want = shown && HintActive && runner.IsRunning;
        if (want && !ownsInstruction && string.IsNullOrEmpty(runner.ExtraInstruction))
        {
            runner.SetExtraInstruction(touchHintInstruction);
            ownsInstruction = true;
        }
        else if (!want && ownsInstruction)
        {
            if (runner.ExtraInstruction == touchHintInstruction) runner.SetExtraInstruction("");
            ownsInstruction = false;
        }
    }

    void UpdateVisibility()
    {
        bool want;
        if (runner == null) want = true;
        else
        {
            // 換步或換頁都重新等 appearDelay(換頁時按鈕會先藏起來再出現,手要離開再碰才會按到下一頁)
            if (runner.StepIndex != lastStepIndex || runner.PageIndex != lastPageIndex)
            {
                lastStepIndex = runner.StepIndex;
                lastPageIndex = runner.PageIndex;
                showAllowedAt = runner.PageStartTime + appearDelay;
            }
            want = runner.CanContinue && Time.time >= showAllowedAt;
        }
        // 剛按下時先讓按下效果播完再藏起來(按下後流程馬上換步,不然看不到變色)
        if (!want && shown && pressedUntil >= Now) return;
        if (want != shown) SetShown(want);
    }

    void UpdatePlacement(Transform space, Transform h)
    {
        if (transform.parent != space)
        {
            transform.SetParent(space, false);
            GuideRigUtil.WarnIfNonUniform(space, this, "按鈕");
            placedOnce = false;
        }

        Vector3 headPos = GuideRigUtil.ToLocal(space, h.position);   // 實際公尺
        float bodyYaw = bodyReference != null ? GuideRigUtil.LocalYaw(bodyReference, space) : GuideRigUtil.LocalYaw(h, space);

        bool recenter = !placedOnce;
        if (placedOnce && pressedUntil < Now)
        {
            Vector3 d = headPos - placedHeadPos; d.y = 0f;
            if (d.magnitude > recenterDistanceMeters) recenter = true;
            if (bodyReference != null && Mathf.Abs(Mathf.DeltaAngle(placedYaw, bodyYaw)) > recenterAngleDegrees) recenter = true;
        }
        if (!recenter) return;

        placedOnce = true;
        placedHeadPos = headPos;
        placedYaw = bodyYaw;

        Quaternion yawRot = Quaternion.Euler(0f, placedYaw, 0f);
        Vector3 pos = headPos + yawRot * new Vector3(sideMeters, 0f, forwardMeters) + Vector3.down * belowEyeMeters;
        pos = AvoidWorld(space, h, headPos, pos);
        transform.localPosition = pos;
        // 面向頭:按鈕正面(-Z)朝眼睛,會往上斜
        Vector3 toButton = pos - headPos;
        transform.localRotation = toButton.sqrMagnitude > 1e-6f ? Quaternion.LookRotation(toButton, Vector3.up) : yawRot;
        transform.localScale = Vector3.one;
    }

    // 前面有牆 → 拉近到牆前;下面是地(玩家趴在地上、前方是上坡)→ 往上抬。pos、headPos 是 TrackingSpace 本地(實際公尺)
    Vector3 AvoidWorld(Transform space, Transform h, Vector3 headPos, Vector3 pos)
    {
        float s = Scale(space);
        Vector3 toBtn = pos - headPos;
        Vector3 flat = new Vector3(toBtn.x, 0f, toBtn.z);
        if (space != null && flat.sqrMagnitude > 1e-6f)
        {
            Vector3 dirW = space.TransformDirection(flat.normalized);
            float clear = GuideRigUtil.ClearDistance(h.position, dirW, (flat.magnitude + wallMarginMeters) * s) / s;
            float allowed = Mathf.Max(0.15f, clear - wallMarginMeters);
            if (allowed < flat.magnitude) pos = headPos + flat.normalized * allowed + Vector3.up * toBtn.y;
        }
        Vector3 w = space != null ? space.TransformPoint(pos) : pos;
        float clearance = (TotalHeight * 0.5f + Mathf.Max(groundClearanceMeters, handAboveGroundMeters)) * s;
        Vector3 lifted = GuideRigUtil.KeepAboveGround(w, h.position.y, clearance, (TotalWidth * 0.5f + 0.02f) * s);
        if (lifted.y != w.y) pos = space != null ? space.InverseTransformPoint(lifted) : lifted;
        return pos;
    }

    void UpdateTouch(Transform space)
    {
        var lh = GuideRigUtil.ResolveHand(leftHand, rig, true);
        var rh = GuideRigUtil.ResolveHand(rightHand, rig, false);

        // 按鈕自己移動(重新擺位置、跟著手臂)時,不算穿過
        Vector3 c0 = GuideRigUtil.ToLocal(space, transform.position);
        if (hasPrevCenter && (c0 - prevCenter).magnitude > 0.01f) System.Array.Clear(hasPrev, 0, hasPrev.Length);
        prevCenter = c0; hasPrevCenter = true;
        bool lCross, rCross;
        bool lIn = acceptLeftHand & HandInside(lh, space, true, out lCross);
        bool rIn = acceptRightHand & HandInside(rh, space, false, out rCross);
        lCross &= acceptLeftHand; rCross &= acceptRightHand;
        if (logHandsEverySeconds > 0f && Now >= nextHandLog)
        {
            nextHandLog = Now + logHandsEverySeconds;
            Debug.Log($"[Guide] 按鈕「{label}」手的距離:左 {HandReport(lh, space, true)} | 右 {HandReport(rh, space, false)} | 範圍 左右 ±{TotalWidth * 0.5f + touchBoxMarginMeters:F2} 上下 ±{TotalHeight * 0.5f + touchBoxMarginMeters:F2} 前後 -{touchBoxFrontMeters:F2}~+{touchBoxBackMeters:F2}{(armed ? "" : "(手要先離開)")}");
        }
        hovering = lIn || rIn;

        if (!armed)
        {
            if (!hovering) armed = true;   // 手都離開過範圍才開始接受
            return;
        }
        if (pressedUntil >= Now) return;

        if (pressOnPassThrough && lCross) { Press(OVRInput.Controller.LTouch); return; }
        if (pressOnPassThrough && rCross) { Press(OVRInput.Controller.RTouch); return; }

        float dt = Dt;
        leftDwell = lIn ? leftDwell + dt : 0f;
        rightDwell = rIn ? rightDwell + dt : 0f;

        if (leftDwell >= dwellSeconds) Press(OVRInput.Controller.LTouch);
        else if (rightDwell >= dwellSeconds) Press(OVRInput.Controller.RTouch);
    }

    float nextHandLog;

    // 除錯用:這隻手現在的狀態與指尖離按鈕中心的距離(實際公尺)
    string HandReport(Transform hand, Transform space, bool isLeft)
    {
        var hi = useHandTrackingFingertip ? HandInput.Instance : null;
        Vector3 tipWorld;
        string src;
        if (hi != null && hi.UsingHands)
        {
            var d = isLeft ? hi.left : hi.right;
            if (!d.valid) return d.tracked ? "有追蹤但骨架沒資料" : "沒追蹤到";
            tipWorld = d.indexTip;
            src = d.highConfidence ? "手" : "手(低信心)";
        }
        else
        {
            if (hand == null || !hand.gameObject.activeInHierarchy) return "沒有手把錨點";
            tipWorld = hand.position + hand.forward * (tipForwardMeters * Scale(space));
            src = "手把";
        }
        Vector3 tip = GuideRigUtil.ToLocal(space, tipWorld);
        Vector3 center = GuideRigUtil.ToLocal(space, transform.position);
        Vector3 p = transform.InverseTransformPoint(tipWorld);
        return $"{src} {(tip - center).magnitude:F2} m(左右 {p.x:+0.00;-0.00} 上下 {p.y:+0.00;-0.00} 前後 {p.z:+0.00;-0.00})";
    }

    // 每隻手要檢查的點(手把:錨點前方指尖 + 看得到的蜥蜴手指尖;用手:食指指尖),上一幀在按鈕座標裡的位置
    readonly Vector3[] prevRel = new Vector3[4];
    readonly bool[] hasPrev = new bool[4];
    readonly Vector3[] tipBuf = new Vector3[2];
    Vector3 prevCenter; bool hasPrevCenter;

    bool HandInside(Transform hand, Transform space, bool isLeft, out bool crossed)
    {
        crossed = false;
        int n = 0;
        var hi = useHandTrackingFingertip ? HandInput.Instance : null;
        if (hi != null && hi.UsingHands)
        {
            var d = isLeft ? hi.left : hi.right;
            if (d.valid) tipBuf[n++] = d.indexTip;
        }
        else if (hand != null && hand.gameObject.activeInHierarchy)
        {
            float sc = Scale(space);
            tipBuf[n++] = hand.position + hand.forward * (tipForwardMeters * sc);
            tipBuf[n++] = hand.TransformPoint(lizardFingertipOffset * (sc / Mathf.Max(1e-6f, hand.lossyScale.x)));
        }
        int baseIdx = isLeft ? 0 : 2;
        if (n < 2) hasPrev[baseIdx + 1] = false;
        if (n == 0) { hasPrev[baseIdx] = false; return false; }

        // 都換到 TrackingSpace 本地(實際公尺),再轉到按鈕自己的方向(x 右、y 上、z 法線)
        Vector3 center = GuideRigUtil.ToLocal(space, transform.position);
        Quaternion rel = space != null ? Quaternion.Inverse(space.rotation) * transform.rotation : transform.rotation;
        Quaternion inv = Quaternion.Inverse(rel);
        float hx = TotalWidth * 0.5f + touchBoxMarginMeters, hy = TotalHeight * 0.5f + touchBoxMarginMeters;
        bool inside = false;
        for (int i = 0; i < n; i++)
        {
            Vector3 tip = GuideRigUtil.ToLocal(space, tipBuf[i]);
            if ((tip - center).magnitude <= touchRadiusMeters) inside = true;
            Vector3 q = inv * (tip - center);
            // 按鈕正面朝玩家:玩家在 -z 那側(和 GamePauseMenu「Canvas +Z 朝外」一樣);兩側都算,避免方向弄反
            float depth = Mathf.Abs(q.z);
            bool inRect = Mathf.Abs(q.x) <= hx && Mathf.Abs(q.y) <= hy;
            if (inRect && depth <= Mathf.Max(touchBoxFrontMeters, touchBoxBackMeters) && (q.z <= 0f ? -q.z <= touchBoxFrontMeters : q.z <= touchBoxBackMeters)) inside = true;

            int k = baseIdx + i;
            if (hasPrev[k])
            {
                Vector3 a = prevRel[k];
                if (a.z * q.z < 0f && Mathf.Abs(a.z - q.z) < 0.4f)
                {
                    float t = a.z / (a.z - q.z);
                    Vector3 hit = Vector3.Lerp(a, q, t);
                    if (Mathf.Abs(hit.x) <= hx && Mathf.Abs(hit.y) <= hy) crossed = true;
                }
            }
            prevRel[k] = q; hasPrev[k] = true;
        }
        return inside;
    }

    static float Scale(Transform space) => space != null ? space.lossyScale.x : 1f;

    void Press(OVRInput.Controller controller)
    {
        leftDwell = rightDwell = 0f;
        System.Array.Clear(hasPrev, 0, hasPrev.Length); hasPrevCenter = false;
        armed = false;   // 要放開再碰一次才會再按
        pressedUntil = Now + pressedFeedbackSeconds;
        Debug.Log($"[Guide] 按鈕「{label}」被{(controller == OVRInput.Controller.LTouch ? "左" : "右")}手按下,發出 {eventName}");
        TotalPresses++;
        ownPresses++;
        StartCoroutine(Haptic(controller));
        GuideEvents.Raise(eventName);
    }

    IEnumerator Haptic(OVRInput.Controller controller)
    {
        OVRInput.SetControllerVibration(1f, hapticAmplitude, controller);
        yield return new WaitForSecondsRealtime(hapticSeconds);
        OVRInput.SetControllerVibration(0f, 0f, controller);
    }

    void UpdateFeedback()
    {
        if (face == null) return;
        bool pressed = pressedUntil >= Now;
        bool hint = (HintActive || ArrowOnly) && !hovering && !pressed;
        if (hintRect != null)
        {
            if (hintRect.gameObject.activeSelf != hint) hintRect.gameObject.SetActive(hint);
            if (hint) hintRect.anchoredPosition = new Vector2(0f, IconBlockHeight * MillimetersPerMeter + 6f + 8f * Mathf.Abs(Mathf.Sin(Now * 4f)));
        }
        Color idle = normalColor;
        if (hint && HintActive) idle = Color.Lerp(normalColor, hoverColor, 0.5f + 0.5f * Mathf.Sin(Now * 5f));
        face.color = pressed ? pressedColor : hovering && armed ? hoverColor : idle;
        if (iconRoot != null) iconRoot.localScale = Vector3.one * (pressed ? 0.92f : hovering && armed ? iconHoverScale : 1f);
        // 往裡陷:畫布的 +Z 朝外(離開玩家),本地單位是公釐
        faceRect.localPosition = new Vector3(0f, 0f, pressed ? pressDepthMeters * MillimetersPerMeter : 0f);
    }

    // 目前顯示中的按鈕(GuideHandPokeBlock 用來讓蜥蜴手停在按鈕表面)
    public static readonly System.Collections.Generic.List<GuidePokeButton> Active = new System.Collections.Generic.List<GuidePokeButton>();
    void OnEnable() { if (!Active.Contains(this)) Active.Add(this); }

    // 按鈕面(含圖示)在按鈕座標裡的半寬、半高(實際公尺)
    public Vector2 HalfExtentsMeters => new Vector2(TotalWidth * 0.5f, TotalHeight * 0.5f);

    void OnDisable()
    {
        Active.Remove(this);
        if (ownsInstruction && runner != null && runner.ExtraInstruction == touchHintInstruction) runner.SetExtraInstruction("");
        ownsInstruction = false;
        // 協程被停掉時,確保不會一直震
        OVRInput.SetControllerVibration(0f, 0f, OVRInput.Controller.LTouch);
        OVRInput.SetControllerVibration(0f, 0f, OVRInput.Controller.RTouch);
    }
}
