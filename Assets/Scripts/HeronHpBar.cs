using UnityEngine;

// 天敵關血量條:固定在視野偏下方(掛在頭 CenterEyeAnchor 底下),頭怎麼轉都看得到、沒有延遲。
// 一條橫的長條,分成 Max Hp 格(3 格),格子是平行四邊形(格線傾斜 Slant Degrees);剩下的亮紅,剛扣的那格閃一下再變暗。
// 只在被攻擊時顯示:天敵開始準備咬 → 淡入,咬完(不論有沒有扣血)再停留 Linger Seconds 秒 → 淡出;血量歸零那一下也顯示。
// Only When Attacked 不勾 = 舊行為(天敵關進行中一直顯示)。畫在最上面(不會被牆、紅暈蓋住)。
// 自己產生網格和材質,執行時產生、不改 prefab。位置、大小、傾斜、顏色、秒數都在 Inspector。
public class HeronHpBar : MonoBehaviour
{
    [Header("連結(留空 = 自動找)")]
    public HeronLevel level;
    [Tooltip("頭(CenterEyeAnchor)。血量條掛在它底下")]
    public Transform head;

    [Header("位置與大小(真實公尺 / 度)")]
    [Tooltip("離眼睛多遠(真實公尺)")]
    [Min(0.05f)] public float distanceMeters = 0.6f;
    [Tooltip("在視線中心往下幾度")]
    [Range(-40f, 40f)] public float downDegrees = 22f;
    [Tooltip("在視線中心往右幾度(負 = 往左)")]
    [Range(-40f, 40f)] public float rightDegrees = 0f;
    [Tooltip("整條的寬度(佔視野幾度)")]
    [Range(2f, 110f)] public float widthDegrees = 76f;
    [Tooltip("格子高度(真實公尺)")]
    [Min(0.002f)] public float heightMeters = 0.022f;
    [Tooltip("格線傾斜角度(度,0 = 直的)")]
    [Range(-60f, 60f)] public float slantDegrees = 25f;
    [Tooltip("格子之間的縫(真實公尺)")]
    [Min(0f)] public float gapMeters = 0.006f;
    [Tooltip("外框比格子多出來的邊(真實公尺,0 = 沒有外框)")]
    [Min(0f)] public float framePaddingMeters = 0.004f;

    [Header("顏色")]
    public Color fullColor = new Color(1f, 0.22f, 0.2f, 0.95f);
    public Color emptyColor = new Color(1f, 1f, 1f, 0.15f);
    public Color frameColor = new Color(0f, 0f, 0f, 0.5f);

    [Header("什麼時候顯示")]
    [Tooltip("勾選 = 只在天敵攻擊(準備咬到咬完)時顯示;不勾 = 天敵關進行中一直顯示")]
    public bool onlyWhenAttacked = true;
    [Tooltip("咬完之後還停留幾秒(真實)再淡出")]
    [Min(0f)] public float lingerSeconds = 3f;

    [Header("動畫(真實秒數)")]
    [Min(0.01f)] public float fadeSeconds = 0.3f;
    [Tooltip("剛扣的那格閃幾秒")]
    [Min(0f)] public float lostBlinkSeconds = 1.2f;
    [Tooltip("每秒閃幾次")]
    [Min(0.1f)] public float blinkPerSecond = 4f;

    [Header("目前(唯讀)")]
    [SerializeField] int shownHp = -1;
    [SerializeField] float alpha;

    Transform root;
    Mesh mesh;
    Material material;
    MeshRenderer meshRenderer;
    Color[] colors;
    int cells;
    int lostCell = -1;
    float lostUntil;
    bool dirtyGeometry = true;
    float showUntil = -1f;

    void Awake()
    {
        if (level == null) level = FindFirstObjectByType<HeronLevel>();
    }

    void OnValidate() { dirtyGeometry = true; }

    void OnDestroy()
    {
        if (mesh != null) Destroy(mesh);
        if (material != null) Destroy(material);
        if (root != null) Destroy(root.gameObject);
    }

    void EnsureBuilt()
    {
        if (root != null) return;
        var go = new GameObject("天敵關血量條(執行時產生)");
        root = go.transform;
        go.AddComponent<MeshFilter>().sharedMesh = mesh = new Mesh { name = "HeronHpBar" };
        meshRenderer = go.AddComponent<MeshRenderer>();
        meshRenderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        meshRenderer.receiveShadows = false;
        var shader = Shader.Find("UI/Default");
        if (shader == null) shader = Shader.Find("Sprites/Default");
        material = new Material(shader) { name = "HeronHpBar(執行時產生)" };
        // UI/Default 的 ZTest 讀 unity_GUIZTestMode:設成 Always = 畫在最上面
        material.SetInt("unity_GUIZTestMode", (int)UnityEngine.Rendering.CompareFunction.Always);
        material.renderQueue = 4010;   // 比紅暈(4000)晚畫,蓋在紅暈上面
        meshRenderer.sharedMaterial = material;
        meshRenderer.enabled = false;
        dirtyGeometry = true;
    }

    void Build()
    {
        dirtyGeometry = false;
        cells = level != null ? Mathf.Max(1, level.MaxHp) : 3;
        float d = distanceMeters;
        float w = 2f * d * Mathf.Tan(widthDegrees * 0.5f * Mathf.Deg2Rad);
        float h = heightMeters;
        float slant = h * Mathf.Tan(slantDegrees * Mathf.Deg2Rad);   // 上緣比下緣往右多少
        float gap = Mathf.Min(gapMeters, w / cells * 0.5f);
        float cellW = (w - gap * (cells - 1) - Mathf.Abs(slant)) / cells;
        float pad = framePaddingMeters;

        // 外框(一個大的平行四邊形)+ 每格一個平行四邊形;中心在 (0,0)
        int quads = cells + (pad > 0f ? 1 : 0);
        var v = new Vector3[quads * 4];
        var tris = new int[quads * 6];
        colors = new Color[v.Length];
        int q = 0;
        float tan = Mathf.Tan(slantDegrees * Mathf.Deg2Rad);
        float xL = -w * 0.5f + (slant < 0f ? -slant : 0f);   // 第一格下緣的左端
        if (pad > 0f)
        {
            // 外框:跟格子同樣的斜率,四邊各多 pad。下緣往下 pad → 沿著斜邊往左移 pad × tan
            float frameLeft = xL - pad * tan - pad;
            float frameWidth = (w - Mathf.Abs(slant)) + pad * 2f;
            AddCell(v, tris, q++, frameLeft, frameWidth, -h * 0.5f - pad, h + pad * 2f, (h + pad * 2f) * tan);
        }
        for (int i = 0; i < cells; i++)
            AddCell(v, tris, q++, xL + i * (cellW + gap), cellW, -h * 0.5f, h, slant);
        mesh.Clear();
        mesh.vertices = v;
        mesh.triangles = tris;
        mesh.bounds = new Bounds(Vector3.zero, Vector3.one * 2f);
    }

    // 一格:下緣從 left 到 left+width,上緣往右平移 slant
    static void AddCell(Vector3[] v, int[] tris, int q, float left, float width, float bottom, float height, float slant)
    {
        int b = q * 4;
        v[b + 0] = new Vector3(left, bottom, 0f);
        v[b + 1] = new Vector3(left + width, bottom, 0f);
        v[b + 2] = new Vector3(left + width + slant, bottom + height, 0f);
        v[b + 3] = new Vector3(left + slant, bottom + height, 0f);
        int t = q * 6;
        tris[t + 0] = b; tris[t + 1] = b + 2; tris[t + 2] = b + 1;
        tris[t + 3] = b; tris[t + 4] = b + 3; tris[t + 5] = b + 2;
    }

    void LateUpdate()
    {
        if (level == null) return;
        if (head == null) { head = GuideRigUtil.ResolveHead(null, null); if (head == null) return; }
        EnsureBuilt();
        if (dirtyGeometry || (level.MaxHp != cells)) Build();

        float dt = Time.unscaledDeltaTime;
        bool show;
        if (!onlyWhenAttacked) show = level.InLevel || level.CurrentPhase == HeronLevel.Phase.Dead;
        else
        {
            bool attacking = level.InLevel && level.heron != null && level.heron.CurrentState == HeronThreat.State.Attack;
            if (attacking || level.CurrentPhase == HeronLevel.Phase.Dead) showUntil = Time.unscaledTime + lingerSeconds;
            show = Time.unscaledTime < showUntil && (level.InLevel || level.CurrentPhase == HeronLevel.Phase.Dead);
        }
        alpha = Mathf.MoveTowards(alpha, show ? 1f : 0f, dt / fadeSeconds);
        if (alpha <= 0f) { if (meshRenderer.enabled) meshRenderer.enabled = false; return; }
        if (!meshRenderer.enabled) meshRenderer.enabled = true;

        // 跟著頭:掛在頭底下,本地座標 = 真實公尺(頭的縮放 = 玩家大小)
        if (root.parent != head) root.SetParent(head, false);
        Quaternion dir = Quaternion.Euler(downDegrees, rightDegrees, 0f);
        root.localPosition = dir * Vector3.forward * distanceMeters;
        root.localRotation = dir;
        root.localScale = Vector3.one;

        int hp = level.Hp;
        if (shownHp >= 0 && hp < shownHp)
        {
            lostCell = hp; lostUntil = Time.unscaledTime + lostBlinkSeconds;
            showUntil = Mathf.Max(showUntil, Time.unscaledTime + lingerSeconds);
        }
        shownHp = hp;

        int q = 0;
        bool hasFrame = framePaddingMeters > 0f;
        if (hasFrame) SetQuadColor(q++, Fade(frameColor));
        for (int i = 0; i < cells; i++)
        {
            Color c = i < hp ? fullColor : emptyColor;
            if (i == lostCell && Time.unscaledTime < lostUntil)
            {
                float k = 0.5f + 0.5f * Mathf.Cos((lostUntil - Time.unscaledTime) * blinkPerSecond * Mathf.PI * 2f);
                c = Color.Lerp(emptyColor, fullColor, k);
            }
            SetQuadColor(q++, Fade(c));
        }
        mesh.colors = colors;
    }

    Color Fade(Color c) { c.a *= alpha; return c; }

    void SetQuadColor(int q, Color c)
    {
        int b = q * 4;
        for (int k = 0; k < 4; k++) colors[b + k] = c;
    }
}
