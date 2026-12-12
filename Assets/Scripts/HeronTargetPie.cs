using UnityEngine;

// 天敵關 A 段的標靶圓餅:浮在天敵頭上、一直面向玩家,分成 Hits To Fill 格(預設 12),打中一隻亮一格。
// 只在標靶倒數時(HeronLevel.Phase.ATarget)出現;填滿那一下全亮閃一下再淡出。
// 只是畫面,不參與命中判定(打中天敵身體任何地方都算,判定在 AntHitVolume / HeronLevel)。
// 自己產生網格和材質(Sprites/Default:不受光、半透明、用頂點顏色),不用另外做 Prefab。
public class HeronTargetPie : MonoBehaviour
{
    [Header("連結(留空 = 自動找)")]
    public HeronLevel level;
    public HeronThreat heron;
    [Tooltip("圓餅面向誰(玩家的頭)。留空 = HeronThreat.player,再沒有就用 Camera.main")]
    public Transform viewer;

    [Header("位置與大小(公尺,世界)")]
    [Tooltip("圓餅中心在天敵腳底上方多高。天敵模型高約 0.73 m")]
    public float heightAboveFeet = 1.05f;
    [Tooltip("圓餅直徑")]
    [Min(0.01f)] public float diameter = 0.4f;
    [Tooltip("中間空心的比例(0 = 實心圓餅)")]
    [Range(0f, 0.8f)] public float innerRadiusRatio = 0.18f;
    [Tooltip("格子之間的縫(度)")]
    [Range(0f, 15f)] public float gapDegrees = 3f;
    [Tooltip("外框粗細(佔半徑的比例,0 = 沒有外框)")]
    [Range(0f, 0.3f)] public float ringWidthRatio = 0.07f;
    [Tooltip("位置跟著天敵的平滑速度(越大越跟手;0 = 直接貼著)")]
    [Min(0f)] public float followSmoothing = 12f;

    [Header("顏色")]
    public Color filledColor = new Color(1f, 0.78f, 0.2f, 0.95f);
    public Color emptyColor = new Color(0.1f, 0.1f, 0.12f, 0.55f);
    public Color ringColor = new Color(1f, 0.35f, 0.25f, 0.95f);
    [Tooltip("剛打中的那一格先亮成這個顏色,再慢慢變成 Filled Color")]
    public Color hitFlashColor = Color.white;

    [Header("動畫(真實秒數)")]
    [Tooltip("出現、消失的淡入淡出秒數")]
    [Min(0.01f)] public float fadeSeconds = 0.3f;
    [Tooltip("打中時圓餅彈一下的大小(1.15 = 放大 15%)")]
    [Min(1f)] public float hitPulseScale = 1.15f;
    [Tooltip("打中時彈一下、那一格閃白的秒數")]
    [Min(0.01f)] public float hitPulseSeconds = 0.25f;
    [Tooltip("填滿後全亮停留幾秒才淡出")]
    [Min(0f)] public float filledHoldSeconds = 0.8f;
    [Tooltip("每格弧線分幾段(越多越圓)")]
    [Range(1, 12)] public int arcSegmentsPerSlot = 4;

    [Header("目前(唯讀)")]
    [SerializeField] int shownHits;
    [SerializeField] float alpha;

    Mesh mesh;
    Material material;
    MeshRenderer meshRenderer;
    Transform visual;
    Color[] colors;
    int slots;
    int vertsPerSlot;
    int ringStart;
    int ringVerts;
    float pulseT = 99f;
    int flashSlot = -1;
    float filledUntil;
    HeronLevel.Phase lastPhase;
    bool hasPos;
    Vector3 smoothPos;

    void Awake()
    {
        if (level == null) level = FindFirstObjectByType<HeronLevel>();
        if (heron == null) heron = level != null && level.heron != null ? level.heron : FindFirstObjectByType<HeronThreat>();
    }

    void Start()
    {
        var go = new GameObject("標靶圓餅(執行時產生)");
        visual = go.transform;
        visual.SetParent(transform, false);
        go.AddComponent<MeshFilter>().sharedMesh = mesh = new Mesh { name = "HeronTargetPie" };
        meshRenderer = go.AddComponent<MeshRenderer>();
        meshRenderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        meshRenderer.receiveShadows = false;
        var shader = Shader.Find("Sprites/Default");
        if (shader == null) { Debug.LogError("[HeronTargetPie] 找不到 Sprites/Default,標靶圓餅不會顯示", this); enabled = false; return; }
        material = new Material(shader) { name = "HeronTargetPie(執行時產生)" };
        material.renderQueue = 3100;   // 畫在一般半透明物件之後
        meshRenderer.sharedMaterial = material;
        BuildMesh();
        alpha = 0f;
        meshRenderer.enabled = false;
        if (level != null) lastPhase = level.CurrentPhase;
    }

    void OnDestroy()
    {
        if (mesh != null) Destroy(mesh);
        if (material != null) Destroy(material);
    }

    void OnValidate()
    {
        if (mesh != null && Application.isPlaying) BuildMesh();
    }

    void BuildMesh()
    {
        slots = level != null ? Mathf.Max(1, level.HitsToFill) : 12;
        int arc = Mathf.Max(1, arcSegmentsPerSlot);
        float rOut = 0.5f;                       // 單位大小,實際大小用 localScale
        float rRing = rOut * (1f - ringWidthRatio);
        float rIn = rRing * innerRadiusRatio;
        float slotDeg = 360f / slots;
        float gap = Mathf.Min(gapDegrees, slotDeg * 0.8f);

        // 每格:內外各 arc+1 個點;外框:一圈 (slots*arc) 段,內外各一點
        vertsPerSlot = (arc + 1) * 2;
        int ringSegs = slots * arc;
        ringVerts = ringWidthRatio > 0f ? (ringSegs + 1) * 2 : 0;
        int total = slots * vertsPerSlot + ringVerts;
        var v = new Vector3[total];
        colors = new Color[total];
        var tris = new System.Collections.Generic.List<int>(slots * arc * 6 + ringSegs * 6);

        for (int s = 0; s < slots; s++)
        {
            float a0 = s * slotDeg + gap * 0.5f;
            float a1 = (s + 1) * slotDeg - gap * 0.5f;
            int b = s * vertsPerSlot;
            for (int k = 0; k <= arc; k++)
            {
                float a = Mathf.Lerp(a0, a1, k / (float)arc) * Mathf.Deg2Rad;
                // 從 12 點鐘方向開始、順時針(從玩家看)
                Vector3 dir = new Vector3(Mathf.Sin(a), Mathf.Cos(a), 0f);
                v[b + k * 2] = dir * rIn;
                v[b + k * 2 + 1] = dir * (rRing - rOut * 0.02f);
                if (k < arc)
                {
                    int i0 = b + k * 2, i1 = i0 + 1, i2 = i0 + 2, i3 = i0 + 3;
                    tris.Add(i0); tris.Add(i1); tris.Add(i3);
                    tris.Add(i0); tris.Add(i3); tris.Add(i2);
                }
            }
        }
        ringStart = slots * vertsPerSlot;
        if (ringVerts > 0)
        {
            for (int k = 0; k <= ringSegs; k++)
            {
                float a = k / (float)ringSegs * Mathf.PI * 2f;
                Vector3 dir = new Vector3(Mathf.Sin(a), Mathf.Cos(a), 0f);
                v[ringStart + k * 2] = dir * rRing;
                v[ringStart + k * 2 + 1] = dir * rOut;
                if (k < ringSegs)
                {
                    int i0 = ringStart + k * 2, i1 = i0 + 1, i2 = i0 + 2, i3 = i0 + 3;
                    tris.Add(i0); tris.Add(i1); tris.Add(i3);
                    tris.Add(i0); tris.Add(i3); tris.Add(i2);
                }
            }
        }
        mesh.Clear();
        mesh.vertices = v;
        mesh.SetTriangles(tris, 0);
        mesh.RecalculateBounds();
        mesh.bounds = new Bounds(Vector3.zero, Vector3.one * 2f);
        ApplyColors();
    }

    void Update()
    {
        if (level == null || heron == null || mesh == null) return;
        float dt = Time.unscaledDeltaTime;

        var phase = level.CurrentPhase;
        int hits = phase == HeronLevel.Phase.ATarget ? Mathf.Min(level.Hits, slots) : shownHits;
        // 填滿:HeronLevel 馬上切到 AWindow,這裡全亮停一下再淡出
        if (lastPhase == HeronLevel.Phase.ATarget && phase == HeronLevel.Phase.AWindow)
        {
            hits = slots;
            filledUntil = Time.unscaledTime + filledHoldSeconds;
        }
        if (phase == HeronLevel.Phase.ATarget && lastPhase != HeronLevel.Phase.ATarget) { hits = level.Hits; shownHits = -1; }
        lastPhase = phase;

        if (hits != shownHits)
        {
            if (hits > shownHits && shownHits >= 0) { pulseT = 0f; flashSlot = hits - 1; }
            shownHits = hits;
        }

        bool show = phase == HeronLevel.Phase.ATarget || Time.unscaledTime < filledUntil;
        alpha = Mathf.MoveTowards(alpha, show ? 1f : 0f, dt / fadeSeconds);
        if (alpha <= 0f) { if (meshRenderer.enabled) meshRenderer.enabled = false; hasPos = false; return; }
        if (!meshRenderer.enabled) meshRenderer.enabled = true;

        pulseT += dt;
        ApplyColors();
        Place(dt);
    }

    void Place(float dt)
    {
        Vector3 target = heron.transform.position + Vector3.up * heightAboveFeet;
        if (!hasPos || followSmoothing <= 0f) { smoothPos = target; hasPos = true; }
        else smoothPos = Vector3.Lerp(smoothPos, target, 1f - Mathf.Exp(-followSmoothing * dt));

        Transform eye = viewer != null ? viewer : (heron.player != null ? heron.player : (Camera.main != null ? Camera.main.transform : null));
        Quaternion rot = visual.rotation;
        if (eye != null)
        {
            Vector3 away = smoothPos - eye.position;   // 網格的正面朝 -Z,所以 +Z 朝遠離玩家
            if (away.sqrMagnitude > 1e-6f) rot = Quaternion.LookRotation(away, Vector3.up);
        }
        float pulse = pulseT < hitPulseSeconds ? Mathf.Lerp(hitPulseScale, 1f, pulseT / hitPulseSeconds) : 1f;
        float fadeScale = Mathf.Lerp(0.6f, 1f, alpha);
        visual.SetPositionAndRotation(smoothPos, rot);
        visual.localScale = Vector3.one * (diameter * pulse * fadeScale);
    }

    void ApplyColors()
    {
        if (colors == null) return;
        float flash = pulseT < hitPulseSeconds ? 1f - pulseT / hitPulseSeconds : 0f;
        for (int s = 0; s < slots; s++)
        {
            Color c = s < shownHits ? filledColor : emptyColor;
            if (s == flashSlot && flash > 0f) c = Color.Lerp(c, hitFlashColor, flash);
            c.a *= alpha;
            int b = s * vertsPerSlot;
            for (int k = 0; k < vertsPerSlot; k++) colors[b + k] = c;
        }
        Color rc = ringColor; rc.a *= alpha;
        for (int k = 0; k < ringVerts; k++) colors[ringStart + k] = rc;
        mesh.colors = colors;
    }
}
