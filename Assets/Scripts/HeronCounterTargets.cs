using UnityEngine;

// 天敵關:膨脹擋下後的反擊。天敵撲到最前面被定住(HeronLevel 控制慢動作),
// 天敵頭附近一個接一個出現小標靶,玩家用舌頭「出拳」(吹氣/扳機把舌頭彈出去)打中才換下一個。
// 打中判定:舌頭剛彈出去的那一下(TongueTrigger.StrikeWindowOpen,伸過 Catch Above 之後 Strike Window 秒內),
//           整條舌頭(嘴巴 → 舌尖)離標靶中心不到半徑 × Hit Tolerance。舌頭伸著不收回去掃過去不算,要收回再出拳。
// 每個標靶有時間限制,時間到沒打中 = 反擊失敗。
// 由 HeronLevel 呼叫 Begin / Stop;結果用 Done(true/false)回報。自己產生網格和材質,不用 Prefab。
public class HeronCounterTargets : MonoBehaviour
{
    [Header("連結(留空 = 自動找)")]
    public HeronThreat heron;
    public TongueTrigger tongue;
    [Tooltip("標靶面向誰(玩家的頭)。留空 = HeronThreat.player,再沒有就用 Camera.main")]
    public Transform viewer;

    [Header("位置與大小(世界單位)")]
    [Tooltip("標靶直徑。A 段大標靶是 0.35")]
    [Min(0.005f)] public float diameter = 0.21f;   // 2026-12-22:0.07 → 0.21(放大 3 倍)
    [Tooltip("三個標靶散開的範圍(以天敵頭為中心,在面向玩家的平面上,往左右上下最多這麼遠)")]
    [Min(0f)] public float spread = 0.1f;
    [Tooltip("標靶從天敵頭往玩家這側推多少,才不會插在頭裡")]
    [Min(0f)] public float towardViewer = 0.1f;   // 標靶放大後往玩家多推一點,不插進頭裡
    [Tooltip("找不到嘴尖時,標靶中心在天敵腳底上方多高")]
    public float fallbackHeight = 0.44f;
    [Tooltip("判定比畫出來的圓大多少倍(1 = 剛好碰到圓)")]
    [Min(0.5f)] public float hitTolerance = 1.3f;

    [Header("提示舌頭(跟噴射的瞄準提示一樣:半透明白色)")]
    [Tooltip("勾選 = 標靶出現時,嘴巴前面顯示一條半透明的舌頭指向標靶,玩家轉頭讓真的舌頭和它重疊")]
    public bool showHintTongue = true;
    public Color hintColor = new Color(1f, 1f, 1f, 0.5f);
    [Tooltip("真的舌頭方向和提示差不到這麼多度 = 對準:亮一點、不閃")]
    [Range(0.5f, 30f)] public float hintAlignedDegrees = 4f;
    public Color hintAlignedColor = new Color(1f, 1f, 1f, 0.75f);
    [Tooltip("一明一暗的速度(次/秒,0 = 不閃)")]
    [Min(0f)] public float hintPulsePerSecond = 1.2f;
    [Tooltip("提示舌頭比標靶中心短多少(佔距離的比例),尖端不會蓋住標靶")]
    [Range(0f, 0.5f)] public float hintShortenRatio = 0.08f;

    [Header("外觀")]
    public Color fillColor = new Color(1f, 0.85f, 0.2f, 0.95f);
    public Color ringColor = new Color(1f, 0.3f, 0.2f, 0.95f);
    public Color urgentColor = new Color(1f, 0.15f, 0.1f, 0.95f);
    [Tooltip("剩下這個比例的時間時,外圈開始變紅閃爍")]
    [Range(0f, 1f)] public float urgentBelow = 0.35f;
    [Tooltip("出現時從 0 長到原本大小的秒數(真實)")]
    [Min(0.01f)] public float popInSeconds = 0.15f;
    [Tooltip("打中後爆開消失的秒數(真實)")]
    [Min(0.01f)] public float popOutSeconds = 0.2f;

    // ---- 狀態(給 HeronLevel、音效看) ----
    public bool Running { get; private set; }
    public int HitCount { get; private set; }
    public int Total { get; private set; }
    public int HitSerial { get; private set; }   // 每打中一個 +1(不歸零,給音效比較)
    public System.Action<bool> Done;

    float perTargetSeconds;
    float targetStart;
    Vector3 targetPos;
    int[] order;
    Transform visual, timerRing;
    Material fillMat, ringMat, timerMat;
    Mesh ringMesh;
    Vector3 lastHitPos;
    Vector3 targetAnchor;   // 這個標靶出現時的嘴尖位置(標靶繞著它擺)
    // 最後一次打中:標靶位置、和當時的嘴尖位置(天敵往「標靶 → 嘴尖」的反方向彎)
    public Vector3 LastHitPos => lastHitPos;
    public Vector3 LastHitAnchor { get; private set; }
    float lastHitAt = -10f;
    Transform popVisual;
    Transform hintPivot, hintCube;
    Material hintMat;
    float hintAlpha;

    static readonly Vector2[] Offsets =
    {
        new Vector2(-0.8f, 0.6f), new Vector2(0.9f, 0.1f), new Vector2(-0.1f, -0.9f),
        new Vector2(0.6f, 0.8f), new Vector2(-0.9f, -0.3f), new Vector2(0.3f, -0.6f),
    };

    void Awake()
    {
        if (heron == null) heron = FindFirstObjectByType<HeronThreat>();
        if (tongue == null) tongue = FindFirstObjectByType<TongueTrigger>();
    }

    Transform Viewer => viewer != null ? viewer : (heron != null && heron.player != null ? heron.player : (Camera.main != null ? Camera.main.transform : null));

    public void Begin(int count, float secondsPerTarget)
    {
        EnsureVisual();
        Total = Mathf.Max(1, count);
        HitCount = 0;
        perTargetSeconds = Mathf.Max(0.2f, secondsPerTarget);
        // 位置順序隨機,但三個不重複
        order = new int[Offsets.Length];
        for (int i = 0; i < order.Length; i++) order[i] = i;
        for (int i = order.Length - 1; i > 0; i--) { int j = Random.Range(0, i + 1); (order[i], order[j]) = (order[j], order[i]); }
        Running = true;
        SpawnNext();
        Debug.Log($"[HeronCounter] 反擊開始:{Total} 個標靶,每個 {perTargetSeconds:F1} 秒", this);
    }

    public void Stop()
    {
        Running = false;
        if (visual != null) visual.gameObject.SetActive(false);
    }

    void SpawnNext()
    {
        targetStart = Time.unscaledTime;
        Vector3 anchor = HeadAnchor();
        Transform v = Viewer;
        Vector3 toViewer = v != null ? v.position - anchor : -heron.FacingDirection;
        if (toViewer.sqrMagnitude < 1e-8f) toViewer = Vector3.back;
        toViewer.Normalize();
        Vector3 right = Vector3.Cross(Vector3.up, toViewer);
        if (right.sqrMagnitude < 1e-6f) right = Vector3.right;
        right.Normalize();
        Vector3 up = Vector3.Cross(toViewer, right);
        Vector2 o = Offsets[order[HitCount % order.Length]] * spread;
        targetPos = anchor + toViewer * towardViewer + right * o.x + up * o.y;
        targetAnchor = anchor;
        visual.gameObject.SetActive(true);
    }

    Vector3 HeadAnchor()
    {
        var neck = heron != null ? heron.GetComponentInChildren<HeronNeckAim>() : null;
        if (neck == null && heron != null) neck = heron.GetComponent<HeronNeckAim>();
        if (neck != null && neck.HasBeakTip) return neck.DisplayedBeakTipWorld;
        return heron != null ? heron.transform.position + Vector3.up * fallbackHeight : transform.position;
    }

    void Update()
    {
        UpdatePop();
        UpdateHint();
        if (!Running) return;
        float elapsed = Time.unscaledTime - targetStart;
        float left01 = 1f - Mathf.Clamp01(elapsed / perTargetSeconds);
        DrawTarget(elapsed, left01);

        if (TongueTouches(targetPos, diameter * 0.5f * hitTolerance))
        {
            HitCount++;
            HitSerial++;
            lastHitPos = targetPos;
            LastHitAnchor = targetAnchor;
            lastHitAt = Time.unscaledTime;
            Debug.Log($"[HeronCounter] 舌頭打中標靶 {HitCount}/{Total}(用了 {elapsed:F2} 秒)", this);
            if (HitCount >= Total)
            {
                Running = false;
                visual.gameObject.SetActive(false);
                Done?.Invoke(true);
            }
            else SpawnNext();
            return;
        }

        if (elapsed >= perTargetSeconds)
        {
            Debug.Log($"[HeronCounter] 標靶 {HitCount + 1}/{Total} 時間到,沒打中,反擊失敗", this);
            Running = false;
            visual.gameObject.SetActive(false);
            Done?.Invoke(false);
        }
    }

    // 舌頭剛彈出去(出拳)的那一下,整條舌頭離標靶中心夠近
    bool TongueTouches(Vector3 center, float radius)
    {
        if (tongue == null || tongue.tip == null) return false;
        if (!tongue.StrikeWindowOpen || tongue.Extension <= tongue.catchAbove) return false;
        Vector3 a = tongue.transform.position, b = tongue.tip.position;
        Vector3 ab = b - a;
        float t = ab.sqrMagnitude > 1e-10f ? Mathf.Clamp01(Vector3.Dot(center - a, ab) / ab.sqrMagnitude) : 0f;
        return (a + ab * t - center).sqrMagnitude <= radius * radius;
    }

    void DrawTarget(float elapsed, float left01)
    {
        Transform v = Viewer;
        visual.position = targetPos;
        if (v != null) visual.rotation = Quaternion.LookRotation(visual.position - v.position, Vector3.up);
        float pop = Mathf.Clamp01(elapsed / popInSeconds);
        float s = diameter * (1f - (1f - pop) * (1f - pop)) * (1f + 0.08f * Mathf.Sin(Time.unscaledTime * 12f));
        visual.localScale = Vector3.one * s;
        // 外面一圈時間環:從大圈縮到標靶外框,縮完 = 時間到
        timerRing.localScale = Vector3.one * Mathf.Lerp(1f, 2.6f, left01);
        bool urgent = left01 < urgentBelow;
        Color tc = urgent && Mathf.Repeat(Time.unscaledTime * 6f, 1f) < 0.5f ? urgentColor : ringColor;
        timerMat.color = new Color(tc.r, tc.g, tc.b, tc.a * 0.8f);
        ringMat.color = urgent ? urgentColor : ringColor;
    }

    // 半透明舌頭:從嘴巴(舌頭根部)指向目前的標靶,粗細跟真的舌頭一樣,固定在世界裡(不跟著頭轉)
    void UpdateHint()
    {
        if (hintPivot == null) return;
        float want = Running && showHintTongue && tongue != null ? 1f : 0f;
        hintAlpha = Mathf.MoveTowards(hintAlpha, want, Time.unscaledDeltaTime / 0.2f);
        bool on = hintAlpha > 0f && tongue != null;
        hintPivot.gameObject.SetActive(on);
        if (!on) return;
        Vector3 mouth = tongue.transform.position;
        Vector3 to = targetPos - mouth;
        float dist = to.magnitude;
        if (dist < 1e-5f) { hintPivot.gameObject.SetActive(false); return; }
        hintPivot.SetPositionAndRotation(mouth, Quaternion.LookRotation(to / dist, Vector3.up));
        Vector3 thick = tongue.tongue != null ? tongue.tongue.lossyScale : Vector3.one * diameter * 0.2f;
        float len = dist * (1f - hintShortenRatio);
        hintCube.localScale = new Vector3(thick.x, thick.y, len);
        hintCube.localPosition = new Vector3(0f, 0f, len * 0.5f);
        bool aligned = Vector3.Angle(tongue.transform.forward, to) <= hintAlignedDegrees;
        Color c = aligned ? hintAlignedColor : hintColor;
        float pulse = aligned || hintPulsePerSecond <= 0f ? 1f : 0.6f + 0.4f * (0.5f + 0.5f * Mathf.Sin(Time.unscaledTime * hintPulsePerSecond * Mathf.PI * 2f));
        c.a *= hintAlpha * pulse;
        hintMat.color = c;
    }

    void UpdatePop()
    {
        if (popVisual == null) return;
        float u = (Time.unscaledTime - lastHitAt) / popOutSeconds;
        if (u >= 1f) { popVisual.gameObject.SetActive(false); return; }
        popVisual.gameObject.SetActive(true);
        popVisual.position = lastHitPos;
        Transform v = Viewer;
        if (v != null) popVisual.rotation = Quaternion.LookRotation(lastHitPos - v.position, Vector3.up);
        popVisual.localScale = Vector3.one * diameter * Mathf.Lerp(1f, 2.5f, u);
        var m = popVisual.GetComponent<MeshRenderer>().sharedMaterial;
        m.color = new Color(1f, 1f, 1f, 1f - u);
    }

    void EnsureVisual()
    {
        if (visual != null) return;
        var shader = Shader.Find("Sprites/Default");
        ringMesh = BuildRing(0.38f, 0.5f, 48);
        var thinRing = BuildRing(0.46f, 0.5f, 64);

        visual = new GameObject("反擊標靶(執行時產生)").transform;
        visual.SetParent(transform, false);
        fillMat = MakeMat(shader, fillColor, 3110);
        ringMat = MakeMat(shader, ringColor, 3111);
        timerMat = MakeMat(shader, ringColor, 3112);
        AddPart(visual, "中心", BuildRing(0f, 0.36f, 48), fillMat, 1f);
        AddPart(visual, "外框", ringMesh, ringMat, 1f);
        timerRing = AddPart(visual, "時間環", thinRing, timerMat, 1f);
        visual.gameObject.SetActive(false);

        popVisual = AddPart(transform, "打中爆開(執行時產生)", BuildRing(0.3f, 0.5f, 48), MakeMat(shader, Color.white, 3113), 1f);
        popVisual.gameObject.SetActive(false);

        hintPivot = new GameObject("反擊提示舌頭(執行時產生)").transform;
        hintPivot.SetParent(transform, false);
        var cube = GameObject.CreatePrimitive(PrimitiveType.Cube);
        cube.name = "舌頭";
        var col = cube.GetComponent<Collider>();
        if (col != null) Destroy(col);
        hintCube = cube.transform;
        hintCube.SetParent(hintPivot, false);
        var hr = cube.GetComponent<MeshRenderer>();
        hr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        hr.receiveShadows = false;
        hintMat = MakeMat(shader, hintColor, 3105);
        hr.sharedMaterial = hintMat;
        hintPivot.gameObject.SetActive(false);
    }

    static Material MakeMat(Shader shader, Color c, int queue)
    {
        var m = new Material(shader) { name = "反擊標靶(執行時產生)", color = c };
        m.renderQueue = queue;
        return m;
    }

    static Transform AddPart(Transform parent, string name, Mesh mesh, Material mat, float scale)
    {
        var go = new GameObject(name);
        go.transform.SetParent(parent, false);
        go.transform.localScale = Vector3.one * scale;
        go.AddComponent<MeshFilter>().sharedMesh = mesh;
        var r = go.AddComponent<MeshRenderer>();
        r.sharedMaterial = mat;
        r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        r.receiveShadows = false;
        return go.transform;
    }

    // 單位大小的圓環(內半徑 rIn、外半徑 rOut;rIn = 0 = 實心圓),雙面
    static Mesh BuildRing(float rIn, float rOut, int segs)
    {
        var verts = new Vector3[(segs + 1) * 2];
        var tris = new int[segs * 12];
        for (int i = 0; i <= segs; i++)
        {
            float a = i * Mathf.PI * 2f / segs;
            var d = new Vector3(Mathf.Cos(a), Mathf.Sin(a), 0f);
            verts[i * 2] = d * rIn;
            verts[i * 2 + 1] = d * rOut;
        }
        int k = 0;
        for (int i = 0; i < segs; i++)
        {
            int a0 = i * 2, a1 = a0 + 1, b0 = a0 + 2, b1 = a0 + 3;
            tris[k++] = a0; tris[k++] = b0; tris[k++] = a1;
            tris[k++] = a1; tris[k++] = b0; tris[k++] = b1;
            tris[k++] = a0; tris[k++] = a1; tris[k++] = b0;
            tris[k++] = a1; tris[k++] = b1; tris[k++] = b0;
        }
        var m = new Mesh { name = "HeronCounterRing", vertices = verts, triangles = tris };
        m.RecalculateBounds();
        return m;
    }

    void OnDestroy()
    {
        if (visual != null) foreach (var r in visual.GetComponentsInChildren<MeshRenderer>(true)) if (r.sharedMaterial != null) Destroy(r.sharedMaterial);
        if (popVisual != null) Destroy(popVisual.GetComponent<MeshRenderer>().sharedMaterial);
        if (hintMat != null) Destroy(hintMat);
    }
}
