using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

// 訓練基地開場「看看鏡子裡的自己」:引導到第 Step Number 步的最後一頁時,在字幕下方跳出一面小鏡子,
// 玩家看到自己是一隻蜥蜴(頭、前腳會跟著動),看完碰「繼續」就收起來。
// 做法:複製一份蜥蜴模型放在專用圖層(主相機看不到),每幀同步本體的骨頭;
//       一台只拍這個圖層的小相機從蜥蜴前方拍,畫面左右翻轉後貼在懸浮面板上(像鏡子)。
// 相機只在鏡子出現時才開,平常不耗效能。
public class GuideMirrorPanel : MonoBehaviour
{
    [Header("引導")]
    [Tooltip("留空 = 同一個物件上的 GuideRunner")]
    public GuideRunner runner;
    [Tooltip("第幾步(從 1 算)的最後一頁出現鏡子")]
    [Min(1)] public int stepNumber = 3;

    [Header("蜥蜴(留空 = 用場景裡 LizardMirrorWalls 的設定)")]
    public Transform source;
    public Transform sourceModel;
    public LizardBodyFollow follow;

    [Header("鏡子")]
    [Tooltip("分身放在這個圖層,主相機看不到,只有鏡子相機拍")]
    [Range(8, 31)] public int mirrorLayer = 31;
    [Tooltip("鏡子離眼睛多遠(實際公尺)")]
    public float distanceMeters = 0.6f;
    [Tooltip("鏡子中心比眼睛低多少(實際公尺),放在字幕下方才不會擋到字")]
    public float belowEyeMeters = 0.34f;
    [Tooltip("鏡子大小(實際公尺,正方形)")]
    public float sizeMeters = 0.34f;
    [Tooltip("鏡子的畫面解析度")]
    public int textureSize = 512;
    public Color background = new Color(0.08f, 0.12f, 0.2f, 1f);
    public Color frameColor = new Color(0.55f, 0.85f, 1f, 1f);
    [Tooltip("鏡子相機的視角")]
    public float fieldOfView = 40f;
    [Tooltip("蜥蜴在鏡子裡的留白:1 = 剛好塞滿,越大蜥蜴越小")]
    public float framePadding = 1.05f;

    Transform clone;
    readonly List<Transform> srcBones = new List<Transform>();
    readonly List<Transform> dstBones = new List<Transform>();
    Camera cam;
    RenderTexture rt;
    GameObject panel;
    Bounds localBounds;
    bool shown;

    void Awake()
    {
        if (runner == null) runner = GetComponent<GuideRunner>();
        var mw = FindFirstObjectByType<LizardMirrorWalls>(FindObjectsInactive.Include);
        if (mw != null)
        {
            if (source == null) source = mw.source;
            if (sourceModel == null) sourceModel = mw.sourceModel;
            if (follow == null) follow = mw.follow;
        }
    }

    void Start()
    {
        if (runner == null || source == null || sourceModel == null) { enabled = false; return; }
        // 主相機不要拍到分身(分身就在玩家身上,會擋住視線)
        foreach (var c in Camera.allCameras) c.cullingMask &= ~(1 << mirrorLayer);
    }

    void Update()
    {
        bool want = runner.IsRunning && runner.StepIndex + 1 == stepNumber && runner.IsLastPage && !runner.IsShowingCompleteLine;
        if (want != shown) { if (want) Show(); else Hide(); }
    }

    void LateUpdate()
    {
        if (!shown || clone == null) return;
        clone.SetPositionAndRotation(source.position, source.rotation);
        int n = Mathf.Min(srcBones.Count, dstBones.Count);
        for (int i = 1; i < n; i++)
        {
            dstBones[i].localPosition = srcBones[i].localPosition;
            dstBones[i].localRotation = srcBones[i].localRotation;
        }
        PlaceCamera();
    }

    void Show()
    {
        shown = true;
        if (clone == null) BuildClone();
        if (cam == null) BuildCamera();
        if (panel == null) BuildPanel();
        clone.gameObject.SetActive(true);
        cam.enabled = true;
        PlacePanel();
        panel.SetActive(true);
        Debug.Log("[Guide] 鏡子出現");
    }

    void Hide()
    {
        shown = false;
        if (clone != null) clone.gameObject.SetActive(false);
        if (cam != null) cam.enabled = false;
        if (panel != null) panel.SetActive(false);
    }

    void OnDisable() { if (shown) Hide(); }

    void OnDestroy()
    {
        if (rt != null) { rt.Release(); Destroy(rt); }
    }

    void BuildClone()
    {
        CollectTransforms(sourceModel, srcBones);
        var hidden = new HashSet<string>();
        if (follow != null && follow.hideBones != null)
            foreach (var b in follow.hideBones) if (b != null) hidden.Add(PathFrom(sourceModel, b));

        clone = new GameObject("鏡子分身").transform;
        clone.gameObject.SetActive(false);   // 先關著再複製:模型上的腳本不會跑 Awake / OnEnable
        var model = Instantiate(sourceModel.gameObject, clone).transform;
        model.name = sourceModel.name;
        model.localPosition = sourceModel.localPosition;
        model.localRotation = sourceModel.localRotation;
        model.localScale = sourceModel.localScale;
        // 分身只要模型:拿掉腳本和碰撞器(不要再跑本體的邏輯、不要擋到玩家)
        foreach (var mb in model.GetComponentsInChildren<MonoBehaviour>(true)) DestroyImmediate(mb);
        foreach (var col in model.GetComponentsInChildren<Collider>(true)) DestroyImmediate(col);
        CollectTransforms(model, dstBones);
        for (int i = 0; i < dstBones.Count; i++)
        {
            dstBones[i].gameObject.layer = mirrorLayer;
            if (hidden.Contains(PathFrom(model, dstBones[i]))) dstBones[i].localScale = Vector3.one;   // 第一人稱藏起來的頭、脖子
        }
        foreach (var r in model.GetComponentsInChildren<Renderer>(true))
        {
            r.enabled = true;   // 本體的網格是關掉的
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            r.receiveShadows = false;
            if (r is SkinnedMeshRenderer smr) smr.updateWhenOffscreen = true;
        }
        clone.SetPositionAndRotation(source.position, source.rotation);
        clone.localScale = source.lossyScale;
        clone.gameObject.SetActive(true);   // 關著的 Renderer 量不到大小

        // 模型大小(本地座標),用來決定相機要離多遠
        var b0 = new Bounds();
        bool any = false;
        foreach (var r in model.GetComponentsInChildren<Renderer>(true))
        {
            var bb = r.bounds;
            Vector3 c = clone.InverseTransformPoint(bb.center);
            Vector3 e = clone.InverseTransformVector(bb.extents);
            e = new Vector3(Mathf.Abs(e.x), Mathf.Abs(e.y), Mathf.Abs(e.z));
            var lb = new Bounds(c, e * 2f);
            if (!any) { b0 = lb; any = true; } else b0.Encapsulate(lb);
        }
        localBounds = any ? b0 : new Bounds(Vector3.up * 0.1f, Vector3.one * 0.3f);
    }

    void BuildCamera()
    {
        rt = new RenderTexture(textureSize, textureSize, 24) { name = "鏡子畫面", antiAliasing = 2 };
        var go = new GameObject("鏡子相機");
        go.transform.SetParent(transform, false);
        cam = go.AddComponent<Camera>();
        cam.targetTexture = rt;
        cam.cullingMask = 1 << mirrorLayer;
        cam.clearFlags = CameraClearFlags.SolidColor;
        cam.backgroundColor = background;
        cam.fieldOfView = fieldOfView;
        cam.stereoTargetEye = StereoTargetEyeMask.None;
        cam.depth = -10;
        cam.enabled = false;
    }

    // 從蜥蜴正前方稍微偏上拍整隻(畫面左右翻轉 → 像照鏡子)
    void PlaceCamera()
    {
        Vector3 fwd = Vector3.ProjectOnPlane(source.forward, Vector3.up);
        if (fwd.sqrMagnitude < 1e-6f) fwd = Vector3.forward;
        fwd.Normalize();
        // 從前面看,身體的長度大多被擋在後面:用寬、高(和一部分長度)決定要多近,對準偏頭的那一側
        Vector3 ext = clone.TransformVector(localBounds.extents);
        ext = new Vector3(Mathf.Abs(ext.x), Mathf.Abs(ext.y), Mathf.Abs(ext.z));
        float len = Vector3.Dot(ext, new Vector3(Mathf.Abs(fwd.x), 0f, Mathf.Abs(fwd.z)));
        float across = Mathf.Max(Vector3.Dot(ext, new Vector3(Mathf.Abs(fwd.z), 0f, Mathf.Abs(fwd.x))), ext.y);
        float radius = Mathf.Max(across, len * 0.5f) * framePadding;
        Vector3 center = clone.TransformPoint(localBounds.center) + fwd * (len * 0.25f);
        float dist = radius / Mathf.Tan(fieldOfView * 0.5f * Mathf.Deg2Rad);
        Vector3 dir = (fwd + Vector3.up * 0.45f).normalized;
        cam.transform.position = center + dir * dist;
        cam.transform.rotation = Quaternion.LookRotation(center - cam.transform.position, Vector3.up);
        cam.nearClipPlane = Mathf.Max(0.001f, dist * 0.05f);
        cam.farClipPlane = dist * 4f;
    }

    void BuildPanel()
    {
        panel = new GameObject("鏡子面板", typeof(RectTransform), typeof(Canvas));
        var canvas = panel.GetComponent<Canvas>();
        canvas.renderMode = RenderMode.WorldSpace;
        canvas.sortingOrder = 5;
        var root = (RectTransform)panel.transform;
        root.sizeDelta = new Vector2(1000f, 1000f);

        var frame = new GameObject("框", typeof(RectTransform), typeof(Image));
        frame.transform.SetParent(root, false);
        var frt = (RectTransform)frame.transform;
        frt.anchorMin = Vector2.zero; frt.anchorMax = Vector2.one; frt.offsetMin = frt.offsetMax = Vector2.zero;
        frame.GetComponent<Image>().color = frameColor;

        var img = new GameObject("鏡面", typeof(RectTransform), typeof(RawImage));
        img.transform.SetParent(root, false);
        var irt = (RectTransform)img.transform;
        irt.anchorMin = Vector2.zero; irt.anchorMax = Vector2.one;
        irt.offsetMin = new Vector2(30f, 30f); irt.offsetMax = new Vector2(-30f, -30f);
        var raw = img.GetComponent<RawImage>();
        raw.texture = rt;
        raw.uvRect = new Rect(1f, 0f, -1f, 1f);   // 左右翻轉 = 鏡子
        panel.SetActive(false);
    }

    // 出現時放在眼睛前方偏下(字幕下面),面向玩家,之後固定不動
    void PlacePanel()
    {
        Transform head = GuideRigUtil.ResolveHead(null, GuideRigUtil.FindRig());
        float s = Mathf.Max(1e-4f, source.lossyScale.x);
        if (head != null && head.parent != null) s = Mathf.Max(1e-4f, head.parent.lossyScale.x);
        Vector3 eye = head != null ? head.position : source.position + Vector3.up * 0.3f * s;
        Vector3 fwd = head != null ? Vector3.ProjectOnPlane(head.forward, Vector3.up) : Vector3.ProjectOnPlane(source.forward, Vector3.up);
        if (fwd.sqrMagnitude < 1e-6f) fwd = Vector3.forward;
        fwd.Normalize();
        Vector3 pos = eye + fwd * (distanceMeters * s) - Vector3.up * (belowEyeMeters * s);
        // 前面有牆就拉近
        float clear = GuideRigUtil.ClearDistance(eye, fwd, distanceMeters * s);
        if (clear < distanceMeters * s) pos = eye + fwd * Mathf.Max(0.25f * s, clear - 0.05f * s) - Vector3.up * (belowEyeMeters * s);
        // 鏡子下緣不要埋進地面
        pos = GuideRigUtil.KeepAboveGround(pos - Vector3.up * (sizeMeters * 0.5f * s), eye.y, 0.02f * s, sizeMeters * 0.5f * s) + Vector3.up * (sizeMeters * 0.5f * s);
        var t = panel.transform;
        t.position = pos;
        // Canvas 正面朝 -Z:讓 +Z 指離玩家 = 面向眼睛
        t.rotation = Quaternion.LookRotation(pos - eye, Vector3.up);
        t.localScale = Vector3.one * (sizeMeters * s / 1000f);
    }

    static void CollectTransforms(Transform root, List<Transform> list)
    {
        list.Add(root);
        for (int i = 0; i < root.childCount; i++) CollectTransforms(root.GetChild(i), list);
    }

    static string PathFrom(Transform root, Transform t)
    {
        string p = "";
        while (t != null && t != root) { p = "/" + t.name + p; t = t.parent; }
        return p;
    }
}
