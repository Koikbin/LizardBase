using TMPro;
using UnityEngine;

// 左手臂上的活力面板(外觀照 CaveColdWristPanel):大字「活力 72」+ 下面一條活力橫條。
//   在沼澤一帶、而且陷入沼澤 / 爬在樹枝上 / 活力沒滿時顯示;死亡時也顯示;任務結束後隱藏。
//   活力低於 Warn 變黃,低於 Danger 變紅並閃爍。
// 面板在執行時產生,掛在左手把錨點底下,不改任何 prefab。錨點的本地單位 = 真實公尺。
public class SwampVitalityWristPanel : MonoBehaviour
{
    public SwampVitality swamp;

    [Header("掛在哪裡(留空 = OVRCameraRig 的左手把錨點)")]
    public Transform anchor;
    public Transform head;
    [Tooltip("文字字型。留空時在編輯器會自動填 Assets/Fonts/NotoSansTC SDF.asset")]
    public TMP_FontAsset font;

    [Header("位置與大小(真實公尺,相對左手把錨點)")]
    public Vector3 localOffsetMeters = new Vector3(0f, 0.035f, -0.09f);
    public bool faceHead = true;
    public Vector3 localEuler = new Vector3(90f, 0f, 0f);
    public Vector2 sizeMeters = new Vector2(0.08f, 0.046f);
    [Range(0.2f, 1f)] public float textHeightRatio = 0.8f;

    [Header("顏色")]
    public string format = "活力 {0}";
    [Range(0f, 1f)] public float warnBelow = 0.5f;
    [Range(0f, 1f)] public float dangerBelow = 0.25f;
    public Color normalColor = new Color(0.55f, 1f, 0.45f, 1f);
    public Color warnColor = new Color(1f, 0.85f, 0.1f, 1f);
    public Color dangerColor = new Color(1f, 0.2f, 0.15f, 1f);
    public Color backgroundColor = new Color(0f, 0f, 0f, 0.55f);
    public Color barBackColor = new Color(1f, 1f, 1f, 0.15f);
    [Min(0.1f)] public float blinkPerSecond = 2f;
    [Range(0f, 1f)] public float blinkMinAlpha = 0.15f;
    [Min(0.001f)] public float barHeightMeters = 0.005f;
    [Min(0f)] public float barMarginMeters = 0.004f;

    [Header("視野裡的活力條(不用看手也看得到)")]
    [Tooltip("勾選 = 在視野下方也顯示活力和橫條,永遠畫在最前面(不會被泥巴、地面擋住)")]
    public bool showHeadBar = true;
    [Tooltip("位置(頭的本地座標,真實公尺):x 左右、y 上下、z 前方距離")]
    public Vector3 headBarOffset = new Vector3(0f, -0.13f, 0.6f);
    public float headBarFontSize = 0.22f;
    [Tooltip("橫條有幾格")]
    [Range(5, 30)] public int headBarSegments = 12;
    public string headBarFilled = "■";
    public string headBarEmpty = "□";

    const string FontPath = "Assets/Fonts/NotoSansTC SDF.asset";
    const float UnitsPerMeter = 1000f;

    RectTransform root;
    TextMeshProUGUI text;
    RectTransform barFill;
    UnityEngine.UI.Image barFillImage;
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
        if (swamp == null) swamp = GetComponent<SwampVitality>();
        if (swamp == null) swamp = FindFirstObjectByType<SwampVitality>();
    }

    void Start()
    {
        if (swamp == null) { Debug.LogError("[Swamp] 活力面板找不到 SwampVitality。", this); enabled = false; return; }
        if (font != null) font.TryAddCharacters(format + "0123456789-", out _);
    }

    void OnDestroy()
    {
        if (root != null) Destroy(root.gameObject);
        if (headBar != null) Destroy(headBar.gameObject);
    }

    TextMeshPro headBar;
    int headBarShownValue = int.MinValue;
    bool headBarShownBlinkOn;

    void LateUpdate()
    {
        var st = swamp.CurrentState;
        bool want = st == SwampVitality.State.Dead
                 || (st == SwampVitality.State.Active && swamp.InRegion
                     && (swamp.InSwamp || swamp.OnBranch || swamp.Vitality < swamp.maxVitality));
        UpdateHeadBar(want, st);
        if (!want) { if (root != null && root.gameObject.activeSelf) root.gameObject.SetActive(false); return; }

        if (root == null && !Build()) return;
        if (!root.gameObject.activeSelf) root.gameObject.SetActive(true);
        Place();

        float f = swamp.Vitality01;
        int value = Mathf.CeilToInt(swamp.Vitality - 0.0001f);
        if (value != shownValue) { shownValue = value; text.text = string.Format(format, value); }

        Color c = f <= dangerBelow ? dangerColor : f <= warnBelow ? warnColor : normalColor;
        Color textColor = c;
        if (f <= dangerBelow && st != SwampVitality.State.Dead)
        {
            float k = 0.5f + 0.5f * Mathf.Cos(Time.unscaledTime * blinkPerSecond * Mathf.PI * 2f);
            textColor.a = Mathf.Lerp(blinkMinAlpha, 1f, k);
        }
        text.color = textColor;
        barFill.anchorMax = new Vector2(f, 1f);
        barFillImage.color = c;
    }

    // 視野下方的活力條:3D 文字掛在頭底下(本地單位 = 真實公尺),ZTest Always + renderQueue 4000 永遠在最前面
    void UpdateHeadBar(bool want, SwampVitality.State st)
    {
        if (!showHeadBar || !want)
        {
            if (headBar != null && headBar.gameObject.activeSelf) headBar.gameObject.SetActive(false);
            return;
        }
        if (headBar == null)
        {
            if (head == null) head = GuideRigUtil.ResolveHead(null, null);
            if (head == null) return;
            var go = new GameObject("活力條(視野)");
            go.transform.SetParent(head, false);
            headBar = go.AddComponent<TextMeshPro>();
            if (font != null) headBar.font = font;
            headBar.alignment = TextAlignmentOptions.Center;
            headBar.textWrappingMode = TextWrappingModes.NoWrap;
            headBar.richText = true;
            headBar.rectTransform.sizeDelta = new Vector2(0.5f, 0.12f);
            Material m = headBar.fontMaterial;
            m.SetFloat(ShaderUtilities.ShaderTag_ZTestMode, (float)UnityEngine.Rendering.CompareFunction.Always);
            m.renderQueue = 4000;
            if (font != null) font.TryAddCharacters(headBarFilled + headBarEmpty, out _);
            headBarShownValue = int.MinValue;
        }
        if (!headBar.gameObject.activeSelf) headBar.gameObject.SetActive(true);
        headBar.transform.localPosition = headBarOffset;
        headBar.transform.localRotation = Quaternion.identity;
        headBar.fontSize = headBarFontSize;

        float f = swamp.Vitality01;
        int value = Mathf.CeilToInt(swamp.Vitality - 0.0001f);
        bool blinkOn = true;
        if (f <= dangerBelow && st != SwampVitality.State.Dead)
            blinkOn = Mathf.Repeat(Time.unscaledTime * blinkPerSecond, 1f) < 0.6f;
        if (value == headBarShownValue && blinkOn == headBarShownBlinkOn) return;
        headBarShownValue = value;
        headBarShownBlinkOn = blinkOn;

        Color c = f <= dangerBelow ? dangerColor : f <= warnBelow ? warnColor : normalColor;
        if (!blinkOn) c.a *= blinkMinAlpha;
        int filled = Mathf.Clamp(Mathf.CeilToInt(f * headBarSegments - 0.0001f), 0, headBarSegments);
        string hex = ColorUtility.ToHtmlStringRGBA(c);
        var sb = new System.Text.StringBuilder();
        sb.Append("<color=#").Append(hex).Append('>').Append(string.Format(format, value)).Append("\n");
        for (int i = 0; i < filled; i++) sb.Append(headBarFilled);
        sb.Append("</color><color=#FFFFFF59>");
        for (int i = filled; i < headBarSegments; i++) sb.Append(headBarEmpty);
        sb.Append("</color>");
        headBar.text = sb.ToString();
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

        var go = new GameObject("活力面板", typeof(RectTransform));
        go.layer = 5;
        var bg = go.AddComponent<UnityEngine.UI.Image>();
        bg.color = backgroundColor;
        bg.raycastTarget = false;
        root = go.GetComponent<RectTransform>();
        root.SetParent(anchor, false);
        var canvas = go.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.WorldSpace;
        root.sizeDelta = sizeMeters * UnitsPerMeter;
        root.localScale = Vector3.one / UnitsPerMeter;

        float barArea = (barHeightMeters + 2f * barMarginMeters) * UnitsPerMeter;
        var textGo = new GameObject("活力", typeof(RectTransform));
        textGo.layer = 5;
        var trt = (RectTransform)textGo.transform;
        trt.SetParent(root, false);
        trt.anchorMin = Vector2.zero;
        trt.anchorMax = Vector2.one;
        trt.offsetMin = new Vector2(0f, barArea);
        trt.offsetMax = Vector2.zero;
        text = textGo.AddComponent<TextMeshProUGUI>();
        if (font != null) text.font = font;
        text.alignment = TextAlignmentOptions.Center;
        text.fontStyle = FontStyles.Bold;
        text.enableAutoSizing = true;
        text.fontSizeMin = 8f;
        text.fontSizeMax = (sizeMeters.y * UnitsPerMeter - barArea) * textHeightRatio;
        text.textWrappingMode = TextWrappingModes.NoWrap;
        text.raycastTarget = false;
        shownValue = int.MinValue;

        float m = barMarginMeters * UnitsPerMeter, h = barHeightMeters * UnitsPerMeter;
        var backGo = new GameObject("活力橫條", typeof(RectTransform));
        backGo.layer = 5;
        var brt = (RectTransform)backGo.transform;
        brt.SetParent(root, false);
        brt.anchorMin = new Vector2(0f, 0f);
        brt.anchorMax = new Vector2(1f, 0f);
        brt.pivot = new Vector2(0.5f, 0f);
        brt.offsetMin = new Vector2(m, m);
        brt.offsetMax = new Vector2(-m, m + h);
        var back = backGo.AddComponent<UnityEngine.UI.Image>();
        back.color = barBackColor;
        back.raycastTarget = false;

        var fillGo = new GameObject("剩餘", typeof(RectTransform));
        fillGo.layer = 5;
        barFill = (RectTransform)fillGo.transform;
        barFill.SetParent(brt, false);
        barFill.anchorMin = Vector2.zero;
        barFill.anchorMax = Vector2.one;
        barFill.offsetMin = barFill.offsetMax = Vector2.zero;
        barFillImage = fillGo.AddComponent<UnityEngine.UI.Image>();
        barFillImage.raycastTarget = false;
        return true;
    }

    void Place()
    {
        if (root.parent != anchor) root.SetParent(anchor, false);
        root.localPosition = localOffsetMeters;
        if (faceHead && head != null)
        {
            Vector3 dir = root.position - head.position;
            if (dir.sqrMagnitude > 1e-8f) root.rotation = Quaternion.LookRotation(dir, head.up);
        }
        else root.localRotation = Quaternion.Euler(localEuler);
    }
}
