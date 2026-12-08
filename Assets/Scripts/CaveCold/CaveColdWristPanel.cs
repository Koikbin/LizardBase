using TMPro;
using UnityEngine;

// 左手臂上的體溫面板:只顯示一個大數字(例如 24°C),無條件進位到整數。
//   Cold Threshold 以下變藍,Critical Threshold 以下變紅並閃爍(門檻讀 CaveColdController)。
// 面板在執行時產生,掛在左手把錨點(LeftControllerAnchor)底下,不改任何 prefab。
// 錨點的本地單位 = 真實公尺(rig 縮放 0.25 由父物件自動乘上),所以位置、大小都直接用真實公尺。
// 倒數開始後才顯示;過關後隱藏。
public class CaveColdWristPanel : MonoBehaviour
{
    public CaveColdController cold;

    [Header("掛在哪裡(留空 = OVRCameraRig 的左手把錨點)")]
    public Transform anchor;
    [Tooltip("頭(朝向用)。留空 = CenterEyeAnchor")]
    public Transform head;

    [Header("外觀(留空 = 自己做一塊小畫布)")]
    [Tooltip("要用的面板 prefab(World Space Canvas,例如 Assets/HUDPanel/Canvas.prefab)。會複製一份,不改 prefab。" +
             "留空 = 自己做一塊半透明小畫布")]
    public GameObject panelPrefab;
    [Tooltip("文字字型。留空時在編輯器會自動填 Assets/Fonts/NotoSansTC SDF.asset")]
    public TMP_FontAsset font;

    [Header("位置與大小(真實公尺,相對左手把錨點)")]
    [Tooltip("x 右 / y 上 / z 前。預設在手把後方(手腕)上面一點")]
    public Vector3 localOffsetMeters = new Vector3(0f, 0.035f, -0.09f);
    [Tooltip("勾選 = 面板一直轉向眼睛(數字永遠是正的);不勾 = 用 Local Euler 固定角度")]
    public bool faceHead = true;
    public Vector3 localEuler = new Vector3(90f, 0f, 0f);
    public Vector2 sizeMeters = new Vector2(0.08f, 0.04f);
    [Tooltip("數字高度佔面板高度的比例")]
    [Range(0.2f, 1f)] public float textHeightRatio = 0.8f;

    [Header("顏色")]
    public Color normalColor = Color.white;
    public Color coldColor = new Color(0.35f, 0.7f, 1f, 1f);
    public Color criticalColor = new Color(1f, 0.2f, 0.15f, 1f);
    public Color backgroundColor = new Color(0f, 0f, 0f, 0.55f);
    [Tooltip("紅色閃爍:每秒幾次")]
    [Min(0.1f)] public float blinkPerSecond = 2f;
    [Tooltip("閃爍時暗下去的透明度")]
    [Range(0f, 1f)] public float blinkMinAlpha = 0.15f;
    public string format = "{0}°C";

    const string FontPath = "Assets/Fonts/NotoSansTC SDF.asset";
    const float UnitsPerMeter = 1000f;   // 畫布 1 單位 = 1 公釐

    RectTransform root;
    TextMeshProUGUI text;
    int shownValue = int.MinValue;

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
        if (cold == null) cold = FindFirstObjectByType<CaveColdController>();
    }

    void Start()
    {
        if (cold == null) { Debug.LogError("[CaveCold] 手臂面板找不到 CaveColdController。", this); enabled = false; return; }
        if (font == null) Debug.LogError($"[CaveCold] 手臂面板沒有字型,請指定 {FontPath}", this);
        else font.TryAddCharacters("0123456789-°C", out _);
    }

    void OnDestroy()
    {
        if (root != null) Destroy(root.gameObject);
    }

    void LateUpdate()
    {
        bool want = cold.CurrentState == CaveColdController.State.Running
                 || cold.CurrentState == CaveColdController.State.Paused
                 || cold.CurrentState == CaveColdController.State.Dead;
        if (!want) { if (root != null && root.gameObject.activeSelf) root.gameObject.SetActive(false); return; }

        if (root == null && !Build()) return;
        if (!root.gameObject.activeSelf) root.gameObject.SetActive(true);

        Place();

        float t = cold.Temperature;
        int value = Mathf.CeilToInt(t - 0.0001f);   // 無條件進位,10.4 → 11;剛好 10 → 10
        if (value != shownValue)
        {
            shownValue = value;
            text.text = string.Format(format, value);
        }

        Color c;
        if (t <= cold.criticalThreshold)
        {
            c = criticalColor;
            if (cold.CurrentState != CaveColdController.State.Dead)
            {
                float k = 0.5f + 0.5f * Mathf.Cos(Time.unscaledTime * blinkPerSecond * Mathf.PI * 2f);
                c.a = Mathf.Lerp(blinkMinAlpha, 1f, k);
            }
        }
        else if (t <= cold.coldThreshold) c = coldColor;
        else c = normalColor;
        text.color = c;
    }

    bool Build()
    {
        if (anchor == null)
        {
            var rig = GuideRigUtil.FindRig();
            if (rig != null) anchor = rig.leftControllerAnchor != null ? rig.leftControllerAnchor : rig.leftHandAnchor;
        }
        if (head == null) head = GuideRigUtil.ResolveHead(null, null);
        if (anchor == null) return false;

        GameObject go;
        if (panelPrefab != null)
        {
            go = Instantiate(panelPrefab);
            go.name = "體溫面板";
            // 原本的內容全部隱藏,只留數字
            foreach (Transform child in go.transform) child.gameObject.SetActive(false);
        }
        else
        {
            go = new GameObject("體溫面板", typeof(RectTransform));
            var bg = go.AddComponent<UnityEngine.UI.Image>();
            bg.color = backgroundColor;
            bg.raycastTarget = false;
        }
        go.layer = 5;
        root = go.GetComponent<RectTransform>();
        root.SetParent(anchor, false);
        var canvas = go.GetComponent<Canvas>();
        if (canvas == null) canvas = go.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.WorldSpace;
        foreach (var r in go.GetComponentsInChildren<UnityEngine.UI.GraphicRaycaster>(true)) r.enabled = false;
        root.sizeDelta = sizeMeters * UnitsPerMeter;
        root.localScale = Vector3.one / UnitsPerMeter;

        var textGo = new GameObject("體溫", typeof(RectTransform));
        textGo.layer = 5;
        var trt = (RectTransform)textGo.transform;
        trt.SetParent(root, false);
        trt.anchorMin = Vector2.zero;
        trt.anchorMax = Vector2.one;
        trt.offsetMin = trt.offsetMax = Vector2.zero;
        text = textGo.AddComponent<TextMeshProUGUI>();
        if (font != null) text.font = font;
        text.alignment = TextAlignmentOptions.Center;
        text.fontStyle = FontStyles.Bold;
        text.enableAutoSizing = true;
        text.fontSizeMin = 8f;
        text.fontSizeMax = sizeMeters.y * UnitsPerMeter * textHeightRatio;
        text.textWrappingMode = TextWrappingModes.NoWrap;
        text.raycastTarget = false;
        shownValue = int.MinValue;
        return true;
    }

    void Place()
    {
        if (root.parent != anchor) root.SetParent(anchor, false);
        root.localPosition = localOffsetMeters;
        if (faceHead && head != null)
        {
            // 畫布的 +Z 朝外(離開眼睛),文字上方跟頭的上方
            Vector3 dir = root.position - head.position;
            if (dir.sqrMagnitude > 1e-8f) root.rotation = Quaternion.LookRotation(dir, head.up);
        }
        else root.localRotation = Quaternion.Euler(localEuler);
    }
}
