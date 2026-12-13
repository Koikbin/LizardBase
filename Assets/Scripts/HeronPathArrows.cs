using UnityEngine;

// 天敵關路線引導:螢光色箭頭,告訴玩家往哪裡走(進實驗室的窗戶)。
// 每個子物件 = 一個箭頭:箭頭指向子物件的「藍色軸(forward)」,箭頭平面貼著「綠色軸(up)」那一面(地上 = up 朝上;牆上 = up 朝牆外)。
// 在場景裡直接拖子物件就能改位置和方向;要多一個箭頭就複製一個子物件。
// 什麼時候顯示:天敵關開始到過關為止(Show Only In Level 不勾 = 一直顯示,方便擺位置)。
// 箭頭沿著指的方向來回滑動、亮度一閃一閃。執行時自己產生網格和材質。
public class HeronPathArrows : MonoBehaviour
{
    [Header("連結(留空 = 自動找)")]
    public HeronLevel level;

    [Header("什麼時候顯示")]
    [Tooltip("勾選 = 只在天敵關進行中顯示;不勾 = 一直顯示(擺位置用)")]
    public bool showOnlyInLevel = true;
    [Tooltip("勾選 = 天敵關裡只在該爬進實驗室的時候顯示(第一次成功防禦後到第二次遭遇、第二次成功防禦後的窗戶倒數);天敵走過來、攻擊時不顯示")]
    public bool onlyWhenClimbTime = true;

    [Header("大小(世界單位;玩家是 0.25 倍大,所以 0.1 ≈ 真實 40 公分)")]
    [Min(0.01f)] public float length = 0.12f;
    [Min(0.01f)] public float width = 0.1f;
    [Tooltip("尾巴凹進去多少(0 = 三角形)")]
    [Range(0f, 0.9f)] public float notch = 0.35f;
    [Tooltip("離表面多高(避免跟地面/牆面重疊閃爍)")]
    [Min(0f)] public float lift = 0.006f;

    [Header("外觀")]
    public Color color = new Color(0.25f, 1f, 0.35f, 0.95f);
    [Tooltip("亮度最低到幾倍(一閃一閃)")]
    [Range(0f, 1f)] public float minBrightness = 0.45f;
    [Tooltip("每秒閃幾次")]
    [Min(0f)] public float pulsePerSecond = 1.2f;
    [Tooltip("沿著指的方向來回滑多遠(世界單位)")]
    [Min(0f)] public float slideDistance = 0.04f;
    [Tooltip("同一列箭頭一個接一個亮:每個延遲幾秒")]
    [Min(0f)] public float chaseDelay = 0.25f;
    [Min(0.01f)] public float fadeSeconds = 0.4f;

    [Header("目前(唯讀)")]
    [SerializeField] float alpha;

    Mesh mesh;
    Material material;
    Transform[] anchors = new Transform[0];
    GameObject[] visuals = new GameObject[0];
    MaterialPropertyBlock block;
    bool dirty = true;

    void Awake()
    {
        if (level == null) level = FindFirstObjectByType<HeronLevel>();
    }

    void OnValidate() { dirty = true; }

    void OnDestroy()
    {
        if (mesh != null) Destroy(mesh);
        if (material != null) Destroy(material);
        foreach (var v in visuals) if (v != null) Destroy(v);
    }

    void Rebuild()
    {
        dirty = false;
        if (mesh == null) mesh = new Mesh { name = "HeronPathArrow" };
        float L = length, W = width;
        // 平面在 XZ,指向 +Z
        mesh.Clear();
        mesh.vertices = new[]
        {
            new Vector3(0f, 0f, L * 0.5f),
            new Vector3(-W * 0.5f, 0f, -L * 0.5f),
            new Vector3(0f, 0f, -L * 0.5f + notch * L),
            new Vector3(W * 0.5f, 0f, -L * 0.5f),
        };
        mesh.triangles = new[] { 0, 2, 1, 0, 3, 2, 0, 1, 2, 0, 2, 3 };
        mesh.RecalculateBounds();

        if (material == null)
        {
            var shader = Shader.Find("Sprites/Default");
            material = new Material(shader) { name = "HeronPathArrow(執行時產生)" };
            material.renderQueue = 3100;
        }

        foreach (var v in visuals) if (v != null) Destroy(v);
        int n = transform.childCount;
        anchors = new Transform[n];
        visuals = new GameObject[n];
        for (int i = 0; i < n; i++)
        {
            anchors[i] = transform.GetChild(i);
            var go = new GameObject("箭頭(執行時產生)");
            go.hideFlags = HideFlags.DontSave;
            go.transform.SetParent(anchors[i], false);
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var r = go.AddComponent<MeshRenderer>();
            r.sharedMaterial = material;
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            r.receiveShadows = false;
            visuals[i] = go;
        }
    }

    void LateUpdate()
    {
        if (dirty || anchors.Length != transform.childCount) Rebuild();
        if (block == null) block = new MaterialPropertyBlock();

        bool show = !showOnlyInLevel || (level != null && level.InLevel && (!onlyWhenClimbTime || level.ClimbTime));
        alpha = Mathf.MoveTowards(alpha, show ? 1f : 0f, Time.unscaledDeltaTime / fadeSeconds);
        float t = Time.unscaledTime;
        for (int i = 0; i < visuals.Length; i++)
        {
            var go = visuals[i];
            if (go == null) continue;
            bool on = alpha > 0f;
            if (go.activeSelf != on) go.SetActive(on);
            if (!on) continue;
            float ph = (t - i * chaseDelay) * pulsePerSecond;
            float wave = 0.5f + 0.5f * Mathf.Sin(ph * Mathf.PI * 2f);
            go.transform.localPosition = Vector3.up * lift + Vector3.forward * (slideDistance * (wave - 0.5f));
            Color c = color;
            float b = Mathf.Lerp(minBrightness, 1f, wave);
            c.r *= b; c.g *= b; c.b *= b; c.a *= alpha;
            block.SetColor("_Color", c);
            go.GetComponent<MeshRenderer>().SetPropertyBlock(block);
        }
    }
}
