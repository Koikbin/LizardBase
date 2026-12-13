using UnityEngine;

// 天敵關 A 段的標靶:放在天敵身上(胸口到脖子之間)、往玩家這側推一點、一直面向玩家。
// Continuous Fill 勾選(預設):一個不分格的圓,從 12 點鐘方向順時針連續填滿(打中時平滑長到新的比例)。
//   不勾 = 舊樣式:分成 Hits To Fill 格,打中一隻亮一格。
// Counts As Hit 勾選(預設):標靶圓面也是命中範圍 —— 螞蟻的飛行路線穿過這個圓就算打中(AntHitVolume.SetDisc),
//   打到天敵身上(脖子骨頭)也照樣算。標靶沒顯示時圓面不算。
// 只在標靶倒數時(HeronLevel.Phase.ATarget)出現;填滿那一下全亮停一下再淡出。
// 自己產生網格和材質(Sprites/Default:不受光、半透明、用頂點顏色),不用另外做 Prefab。
public class HeronTargetPie : MonoBehaviour
{
    [Header("連結(留空 = 自動找)")]
    public HeronLevel level;
    public HeronThreat heron;
    [Tooltip("圓餅面向誰(玩家的頭)。留空 = HeronThreat.player,再沒有就用 Camera.main")]
    public Transform viewer;
    [Tooltip("命中判定用的受擊範圍。留空 = 天敵身上的 AntHitVolume")]
    public AntHitVolume hitVolume;

    [Header("樣式")]
    [Tooltip("勾選 = 不分格、連續填滿。不勾 = 舊樣式(分格)")]
    public bool continuousFill = true;
    [Tooltip("勾選 = 標靶圓面也是命中範圍(螞蟻穿過圓就算打中)。不勾 = 只是畫面")]
    public bool countsAsHit = true;

    [Header("位置與大小(公尺,世界)")]
    [Tooltip("圓餅中心在天敵腳底上方多高。天敵模型高約 0.73 m,身體約 0.24~0.45、脖子 0.45~0.64")]
    public float heightAboveFeet = 0.42f;
    [Tooltip("圓餅中心從天敵往玩家這側(水平)推多少,才不會插在天敵身體裡")]
    [Min(0f)] public float towardViewer = 0.12f;
    [Tooltip("圓餅直徑(也是命中範圍的直徑)")]
    [Min(0.01f)] public float diameter = 0.35f;
    [Tooltip("中間空心的比例(0 = 實心圓餅)")]
    [Range(0f, 0.8f)] public float innerRadiusRatio = 0.18f;
    [Tooltip("舊樣式:格子之間的縫(度)")]
    [Range(0f, 15f)] public float gapDegrees = 3f;
    [Tooltip("外框粗細(佔半徑的比例,0 = 沒有外框)")]
    [Range(0f, 0.3f)] public float ringWidthRatio = 0.07f;
    [Tooltip("位置跟著天敵的平滑速度(越大越跟手;0 = 直接貼著)")]
    [Min(0f)] public float followSmoothing = 12f;

    [Header("左右飄移(第二次遭遇起)")]
    [Tooltip("成功防禦過幾次之後,標靶被打中就開始左右飄移(1 = 第二次遭遇起;0 = 第一次就飄)")]
    [Min(0)] public int driftFromDefendCount = 1;
    [Tooltip("左右飄移的幅度(世界單位,往左右各這麼多)")]
    [Min(0f)] public float driftAmplitude = 0.25f;
    [Tooltip("飄一個來回要幾秒(真實)")]
    [Min(0.5f)] public float driftCycleSeconds = 5f;

    [Header("顏色")]
    public Color filledColor = new Color(1f, 0.78f, 0.2f, 0.95f);
    public Color emptyColor = new Color(0.1f, 0.1f, 0.12f, 0.55f);
    public Color ringColor = new Color(1f, 0.35f, 0.25f, 0.95f);
    [Tooltip("剛打中時,填滿的部分先亮成這個顏色,再慢慢變回 Filled Color")]
    public Color hitFlashColor = Color.white;

    [Header("閃現(真實秒數)")]
    [Tooltip("勾選 = 標靶顯示一下又淡出,沒打中就隔一段時間再出現;打中那一下馬上再出現。看不到的時候打中天敵頭部一樣算")]
    public bool blink = true;
    [Tooltip("每次出現停留幾秒(不含淡入淡出)")]
    [Min(0.1f)] public float blinkShowSeconds = 1.5f;
    [Tooltip("消失後隔幾秒再出現(不含淡入淡出)")]
    [Min(0f)] public float blinkHideSeconds = 2f;
    [Tooltip("閃現的淡入、淡出秒數")]
    [Min(0.01f)] public float blinkFadeSeconds = 0.5f;

    [Header("動畫(真實秒數)")]
    [Tooltip("出現、消失的淡入淡出秒數")]
    [Min(0.01f)] public float fadeSeconds = 0.3f;
    [Tooltip("連續填滿:打中後長到新的比例大約要幾秒")]
    [Min(0.01f)] public float fillAnimSeconds = 0.3f;
    [Tooltip("打中時圓餅彈一下的大小(1.15 = 放大 15%)")]
    [Min(1f)] public float hitPulseScale = 1.15f;
    [Tooltip("打中時彈一下、閃白的秒數")]
    [Min(0.01f)] public float hitPulseSeconds = 0.25f;
    [Tooltip("填滿後全亮停留幾秒才淡出")]
    [Min(0f)] public float filledHoldSeconds = 0.8f;
    [Tooltip("連續填滿:整圈分幾段(越多越圓)")]
    [Range(16, 256)] public int circleSegments = 96;
    [Tooltip("舊樣式:每格弧線分幾段(越多越圓)")]
    [Range(1, 12)] public int arcSegmentsPerSlot = 4;

    [Header("目前(唯讀)")]
    [SerializeField] int shownHits;
    [SerializeField] float shownFill;
    [SerializeField] float alpha;

    Mesh mesh;
    Material material;
    MeshRenderer meshRenderer;
    Transform visual;
    Color[] colors;
    Vector3[] verts;
    bool builtContinuous;
    // 舊樣式
    int slots;
    int vertsPerSlot;
    // 連續樣式:背景圓環、填滿扇形各 (segs+1)*2 個點
    int segs;
    int bgStart, fillStart;
    int ringStart;
    int ringVerts;
    float fillVel;
    float pulseT = 99f;
    int flashSlot = -1;
    float filledUntil;
    HeronLevel.Phase lastPhase;
    bool lastActive;
    bool drifting;
    float blinkT;
    float driftPhase, driftWeight;
    bool hasPos;
    Vector3 smoothPos;

    void Awake()
    {
        if (level == null) level = FindFirstObjectByType<HeronLevel>();
        if (heron == null) heron = level != null && level.heron != null ? level.heron : FindFirstObjectByType<HeronThreat>();
        if (hitVolume == null && heron != null) hitVolume = heron.GetComponent<AntHitVolume>();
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
        if (level != null) { lastPhase = level.CurrentPhase; lastActive = level.TargetActive; }
    }

    void OnDisable()
    {
        if (hitVolume != null) hitVolume.SetDisc(false, Vector3.zero, Vector3.forward, 0f);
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
        builtContinuous = continuousFill;
        if (continuousFill) BuildContinuous(); else BuildSlots();
    }

    // ---------- 連續樣式 ----------
    void BuildContinuous()
    {
        segs = Mathf.Max(16, circleSegments);
        float rOut = 0.5f;                       // 單位大小,實際大小用 localScale
        float rRing = rOut * (1f - ringWidthRatio);
        float rIn = rRing * innerRadiusRatio;
        int n = (segs + 1) * 2;
        bgStart = 0;
        fillStart = n;
        ringStart = n * 2;
        ringVerts = ringWidthRatio > 0f ? n : 0;
        int total = n * 2 + ringVerts;
        verts = new Vector3[total];
        colors = new Color[total];
        var tris = new System.Collections.Generic.List<int>(segs * 6 * 3);

        // 背景圓環(空的部分)→ 填滿扇形(畫在背景上面,稍微往玩家推)→ 外框
        AddAnnulus(tris, bgStart, rIn, rRing - rOut * 0.02f, 0f, 1f, 0f);
        AddAnnulus(tris, fillStart, rIn, rRing - rOut * 0.02f, 0f, 0f, -0.002f);
        if (ringVerts > 0) AddAnnulus(tris, ringStart, rRing, rOut, 0f, 1f, 0f);

        mesh.Clear();
        mesh.vertices = verts;
        mesh.SetTriangles(tris, 0);
        mesh.bounds = new Bounds(Vector3.zero, Vector3.one * 2f);
        ApplyColors();
    }

    // 從 12 點鐘方向順時針(從玩家看)、從 from 到 to(0~1 圈)的圓環;三角形只在建網格時加一次
    void AddAnnulus(System.Collections.Generic.List<int> tris, int start, float rIn, float rOut, float from, float to, float z)
    {
        SetAnnulusVerts(start, rIn, rOut, from, to, z);
        for (int k = 0; k < segs; k++)
        {
            int i0 = start + k * 2, i1 = i0 + 1, i2 = i0 + 2, i3 = i0 + 3;
            tris.Add(i0); tris.Add(i1); tris.Add(i3);
            tris.Add(i0); tris.Add(i3); tris.Add(i2);
        }
    }

    void SetAnnulusVerts(int start, float rIn, float rOut, float from, float to, float z)
    {
        for (int k = 0; k <= segs; k++)
        {
            float a = Mathf.Lerp(from, to, k / (float)segs) * Mathf.PI * 2f;
            Vector3 dir = new Vector3(Mathf.Sin(a), Mathf.Cos(a), 0f);
            verts[start + k * 2] = dir * rIn + Vector3.forward * z;
            verts[start + k * 2 + 1] = dir * rOut + Vector3.forward * z;
        }
    }

    void UpdateFillVerts()
    {
        float rOut = 0.5f;
        float rRing = rOut * (1f - ringWidthRatio);
        float rIn = rRing * innerRadiusRatio;
        SetAnnulusVerts(fillStart, rIn, rRing - rOut * 0.02f, 0f, Mathf.Clamp01(shownFill), -0.002f);
        mesh.vertices = verts;
    }

    // ---------- 舊樣式(分格) ----------
    void BuildSlots()
    {
        int arc = Mathf.Max(1, arcSegmentsPerSlot);
        float rOut = 0.5f;
        float rRing = rOut * (1f - ringWidthRatio);
        float rIn = rRing * innerRadiusRatio;
        float slotDeg = 360f / slots;
        float gap = Mathf.Min(gapDegrees, slotDeg * 0.8f);

        vertsPerSlot = (arc + 1) * 2;
        int ringSegs = slots * arc;
        ringVerts = ringWidthRatio > 0f ? (ringSegs + 1) * 2 : 0;
        int total = slots * vertsPerSlot + ringVerts;
        verts = new Vector3[total];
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
                Vector3 dir = new Vector3(Mathf.Sin(a), Mathf.Cos(a), 0f);
                verts[b + k * 2] = dir * rIn;
                verts[b + k * 2 + 1] = dir * (rRing - rOut * 0.02f);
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
                verts[ringStart + k * 2] = dir * rRing;
                verts[ringStart + k * 2 + 1] = dir * rOut;
                if (k < ringSegs)
                {
                    int i0 = ringStart + k * 2, i1 = i0 + 1, i2 = i0 + 2, i3 = i0 + 3;
                    tris.Add(i0); tris.Add(i1); tris.Add(i3);
                    tris.Add(i0); tris.Add(i3); tris.Add(i2);
                }
            }
        }
        mesh.Clear();
        mesh.vertices = verts;
        mesh.SetTriangles(tris, 0);
        mesh.bounds = new Bounds(Vector3.zero, Vector3.one * 2f);
        ApplyColors();
    }

    void Update()
    {
        if (level == null || heron == null || mesh == null) return;
        if (builtContinuous != continuousFill || slots != Mathf.Max(1, level.HitsToFill)) BuildMesh();   // 第二次遭遇格數不同
        float dt = Time.unscaledDeltaTime;

        var phase = level.CurrentPhase;
        bool active = level.TargetActive;   // 標靶倒數中,或(保持噴射)天敵追過來時
        int hits = active ? Mathf.Min(level.Hits, slots) : shownHits;
        bool justFilled = lastActive && level.DefendedPhase && level.LastDefendWasFill;
        // 填滿:HeronLevel 馬上切到 AWindow,這裡全亮停一下再淡出
        if (justFilled)
        {
            hits = slots;
            filledUntil = Time.unscaledTime + filledHoldSeconds;
        }
        if (active && !lastActive)
        {
            hits = level.Hits;
            shownHits = -1;
            shownFill = slots > 0 ? (float)hits / slots : 0f;
            fillVel = 0f;
            drifting = false;
            blinkT = 0f;
            driftPhase = 0f;
            driftWeight = 0f;
        }
        lastPhase = phase;
        lastActive = active;

        if (hits != shownHits)
        {
            if (hits > shownHits && shownHits >= 0)
            {
                pulseT = 0f; flashSlot = hits - 1;
                blinkT = 0f;   // 打中 → 馬上再出現(重新計算)
                if (active && !drifting && level.DefendCount >= driftFromDefendCount)
                {
                    drifting = true;
                    Debug.Log($"[TargetPie] 第 {level.DefendCount + 1} 次遭遇,標靶被打中,開始左右飄移(±{driftAmplitude:F2},{driftCycleSeconds:F1} 秒一個來回)", this);
                }
            }
            shownHits = hits;
        }

        // 閃現:出現(淡入 + 停留)→ 淡出 + 隱藏,一直循環;打中時 blinkT 歸零
        bool blinkOn = true;
        if (blink && active)
        {
            blinkT += dt;
            float cycle = blinkFadeSeconds + blinkShowSeconds + blinkFadeSeconds + blinkHideSeconds;
            if (blinkT >= cycle) blinkT -= cycle;
            blinkOn = blinkT < blinkFadeSeconds + blinkShowSeconds;
        }
        bool show = (active && blinkOn) || Time.unscaledTime < filledUntil;
        float fade = blink && active ? blinkFadeSeconds : fadeSeconds;
        alpha = Mathf.MoveTowards(alpha, show ? 1f : 0f, dt / fade);
        blinkHidden = active && alpha <= 0f;
        if (alpha <= 0f && !active)
        {
            if (meshRenderer.enabled) meshRenderer.enabled = false;
            hasPos = false;
            if (hitVolume != null && hitVolume.DiscActive) hitVolume.SetDisc(false, Vector3.zero, Vector3.forward, 0f);
            return;
        }
        if (meshRenderer.enabled != !blinkHidden) meshRenderer.enabled = !blinkHidden;

        pulseT += dt;
        if (continuousFill)
        {
            float target = slots > 0 ? Mathf.Clamp01((float)shownHits / slots) : 0f;
            shownFill = Mathf.SmoothDamp(shownFill, target, ref fillVel, fillAnimSeconds * 0.35f, Mathf.Infinity, dt);
            if (Mathf.Abs(shownFill - target) < 0.0005f) { shownFill = target; fillVel = 0f; }
            UpdateFillVerts();
        }
        ApplyColors();
        Place(dt);

        // 命中範圍:只在標靶倒數中(填滿後的全亮停留不算)
        if (hitVolume != null)
        {
            bool on = countsAsHit && active;
            hitVolume.SetDisc(on, visual.position, visual.forward, diameter * 0.5f);
        }
    }

    bool blinkHidden;
    bool active01 => level != null && level.TargetActive && blink;

    void Place(float dt)
    {
        Transform eye = viewer != null ? viewer : (heron.player != null ? heron.player : (Camera.main != null ? Camera.main.transform : null));
        Vector3 target = heron.transform.position + Vector3.up * heightAboveFeet;
        if (eye != null)
        {
            Vector3 toEye = eye.position - target; toEye.y = 0f;
            if (toEye.sqrMagnitude > 1e-6f)
            {
                toEye.Normalize();
                if (towardViewer > 0f) target += toEye * towardViewer;
                // 左右飄移:沿著跟玩家視線垂直的水平方向
                driftWeight = Mathf.MoveTowards(driftWeight, drifting ? 1f : 0f, dt);
                if (drifting) driftPhase += dt * Mathf.PI * 2f / driftCycleSeconds;
                if (driftWeight > 0f) target += Vector3.Cross(Vector3.up, toEye) * (driftAmplitude * driftWeight * Mathf.Sin(driftPhase));
            }
        }
        if (!hasPos || followSmoothing <= 0f) { smoothPos = target; hasPos = true; }
        else smoothPos = Vector3.Lerp(smoothPos, target, 1f - Mathf.Exp(-followSmoothing * dt));

        Quaternion rot = visual.rotation;
        if (eye != null)
        {
            Vector3 away = smoothPos - eye.position;   // 網格的正面朝 -Z,所以 +Z 朝遠離玩家
            if (away.sqrMagnitude > 1e-6f) rot = Quaternion.LookRotation(away, Vector3.up);
        }
        float pulse = pulseT < hitPulseSeconds ? Mathf.Lerp(hitPulseScale, 1f, pulseT / hitPulseSeconds) : 1f;
        float fadeScale = active01 ? 1f : Mathf.Lerp(0.6f, 1f, alpha);   // 閃現時不縮放,只淡入淡出
        visual.SetPositionAndRotation(smoothPos, rot);
        visual.localScale = Vector3.one * (diameter * pulse * fadeScale);
    }

    void ApplyColors()
    {
        if (colors == null) return;
        float flash = pulseT < hitPulseSeconds ? 1f - pulseT / hitPulseSeconds : 0f;
        if (builtContinuous)
        {
            Color bg = emptyColor; bg.a *= alpha;
            Color fc = flash > 0f ? Color.Lerp(filledColor, hitFlashColor, flash) : filledColor; fc.a *= alpha;
            int n = (segs + 1) * 2;
            for (int k = 0; k < n; k++) { colors[bgStart + k] = bg; colors[fillStart + k] = fc; }
        }
        else
        {
            for (int s = 0; s < slots; s++)
            {
                Color c = s < shownHits ? filledColor : emptyColor;
                if (s == flashSlot && flash > 0f) c = Color.Lerp(c, hitFlashColor, flash);
                c.a *= alpha;
                int b = s * vertsPerSlot;
                for (int k = 0; k < vertsPerSlot; k++) colors[b + k] = c;
            }
        }
        Color rc = ringColor; rc.a *= alpha;
        for (int k = 0; k < ringVerts; k++) colors[ringStart + k] = rc;
        mesh.colors = colors;
    }
}
