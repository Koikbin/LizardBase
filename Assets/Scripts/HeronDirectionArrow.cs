using UnityEngine;

// 天敵方向箭頭:天敵在視野外時,視野邊緣出現一個箭頭指向天敵(掛在頭 CenterEyeAnchor 底下,頭怎麼轉都看得到)。
// 顏色:天敵還在遠處、還沒來追人(緩衝、A 段、退開)= 白色;B 段追人/攻擊(和紅暈警告同一個時機)= 紅色。
// 天敵已經在視野中央附近(Hide Within Degrees 以內)就淡出。從天敵關開始到過關/死亡為止。
// 自己產生網格和材質,執行時產生、不改 prefab。位置、大小、顏色、秒數都在 Inspector。
public class HeronDirectionArrow : MonoBehaviour
{
    [Header("連結(留空 = 自動找)")]
    public HeronLevel level;
    [Tooltip("頭(CenterEyeAnchor)。箭頭掛在它底下")]
    public Transform head;

    [Header("什麼時候顯示")]
    [Tooltip("勾選 = 只在天敵要過來(緩衝、走近、標靶、追人)時顯示;天敵退開、等著回來、開窗戶倒數時不顯示")]
    public bool onlyWhenComing = true;
    [Tooltip("天敵在視線中心這麼多度以內 = 看得到了,箭頭淡出")]
    [Range(5f, 90f)] public float hideWithinDegrees = 35f;
    [Tooltip("超過這個角度才完全出現(在 Hide Within 和這個之間慢慢變明顯)")]
    [Range(5f, 120f)] public float fullAtDegrees = 45f;
    [Tooltip("天敵出現(第一次觸發、之後每次回來)後這麼多秒(真實)內,就算視角已經自動轉向天敵也顯示箭頭(天敵在視線正中央 Appear Hide Within Degrees 以內才不顯示)。0 = 不用")]
    [Min(0f)] public float appearHoldSeconds = 2.5f;
    [Range(0f, 30f)] public float appearHideWithinDegrees = 3f;

    [Header("位置與大小(真實公尺 / 度)")]
    [Tooltip("離眼睛多遠(真實公尺)")]
    [Min(0.05f)] public float distanceMeters = 0.6f;
    [Tooltip("箭頭放在離視線中心幾度的圓圈上")]
    [Range(5f, 45f)] public float ringDegrees = 24f;
    [Tooltip("箭頭長度(真實公尺,沿著指的方向)")]
    [Min(0.005f)] public float lengthMeters = 0.07f;
    [Tooltip("箭頭寬度(真實公尺)")]
    [Min(0.005f)] public float widthMeters = 0.08f;
    [Tooltip("箭頭尾巴凹進去多少(0 = 三角形,0.5 = 很尖的 V 字)")]
    [Range(0f, 0.9f)] public float notch = 0.4f;
    [Tooltip("天敵在正後方時,箭頭往哪邊指:勾選 = 往右(天敵在後方偏右/偏左時照實際方向)")]
    public bool behindPointsRight = true;
    [Tooltip("天敵在前方時,上下方向算多少(0 = 只指左右,1 = 照實際方向)")]
    [Range(0f, 1f)] public float verticalWeight = 0.35f;

    [Header("顏色")]
    [Tooltip("天敵還在遠處(還沒追人)")]
    public Color farColor = new Color(1f, 1f, 1f, 0.9f);
    [Tooltip("天敵追人/攻擊中(和紅暈警告一樣的紅)")]
    public Color dangerColor = new Color(1f, 0.05f, 0.03f, 0.95f);

    [Header("動畫(真實秒數)")]
    [Min(0.01f)] public float fadeSeconds = 0.25f;
    [Tooltip("箭頭沿著圓圈轉到新方向要多久(平滑)")]
    [Min(0f)] public float followSeconds = 0.08f;
    [Tooltip("往外一推一推的距離(真實公尺,0 = 不動)")]
    [Min(0f)] public float pulseMeters = 0.012f;
    [Tooltip("每秒推幾次(紅色時加倍)")]
    [Min(0f)] public float pulsePerSecond = 1.5f;

    [Header("目前(唯讀)")]
    [SerializeField] float offAngle;
    [SerializeField] float alpha;
    [SerializeField] bool danger;

    Transform root;
    Mesh mesh;
    Material material;
    MeshRenderer meshRenderer;
    float shownAngle;       // 箭頭在圓圈上的角度(度,0 = 右,90 = 上)
    float angleVel;
    bool hasAngle;
    bool dirtyGeometry = true;
    int lastAppearSerial;
    const float InViewRingRatio = 0.55f;   // 天敵看得到時,箭頭放在離視線中心「天敵角度 × 這個比例」的地方
    float appearUntil = -1f;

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
        var go = new GameObject("天敵方向箭頭(執行時產生)");
        root = go.transform;
        go.AddComponent<MeshFilter>().sharedMesh = mesh = new Mesh { name = "HeronDirectionArrow" };
        meshRenderer = go.AddComponent<MeshRenderer>();
        meshRenderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        meshRenderer.receiveShadows = false;
        var shader = Shader.Find("UI/Default");
        if (shader == null) shader = Shader.Find("Sprites/Default");
        material = new Material(shader) { name = "HeronDirectionArrow(執行時產生)" };
        material.SetInt("unity_GUIZTestMode", (int)UnityEngine.Rendering.CompareFunction.Always);
        material.renderQueue = 4010;
        meshRenderer.sharedMaterial = material;
        meshRenderer.enabled = false;
        dirtyGeometry = true;
    }

    // 箭頭指向 +x:尖端在 (+L/2, 0),兩翼在 (-L/2, ±W/2),尾巴凹口在 (-L/2 + notch·L, 0)
    void Build()
    {
        dirtyGeometry = false;
        float L = lengthMeters, W = widthMeters;
        var v = new Vector3[4];
        v[0] = new Vector3(L * 0.5f, 0f, 0f);
        v[1] = new Vector3(-L * 0.5f, W * 0.5f, 0f);
        v[2] = new Vector3(-L * 0.5f + notch * L, 0f, 0f);
        v[3] = new Vector3(-L * 0.5f, -W * 0.5f, 0f);
        mesh.Clear();
        mesh.vertices = v;
        mesh.colors = new Color[4];
        // 兩面都畫(看的方向不會錯)
        mesh.triangles = new int[] { 0, 1, 2, 0, 2, 3, 0, 2, 1, 0, 3, 2 };
        mesh.bounds = new Bounds(Vector3.zero, Vector3.one * 2f);
    }

    void LateUpdate()
    {
        if (level == null || level.heron == null) return;
        if (head == null) { head = GuideRigUtil.ResolveHead(null, null); if (head == null) return; }
        EnsureBuilt();
        if (dirtyGeometry) Build();

        float dt = Time.unscaledDeltaTime;
        var heron = level.heron;

        // 天敵在頭的本地座標的方向(用天敵身體中間的高度)
        Vector3 target = heron.transform.position + Vector3.up * (heron.bodyHeight * 0.5f);
        Vector3 local = head.InverseTransformDirection(target - head.position);
        offAngle = local.sqrMagnitude > 1e-8f ? Vector3.Angle(Vector3.forward, local) : 0f;

        // 只在天敵要過來(緩衝、走近、標靶、追人)時出現;天敵退開、等著回來、開窗戶倒數時不顯示
        bool show = level.InLevel && (!onlyWhenComing || level.HeronComing);
        // 天敵剛出現:視角會自動轉向天敵(天敵一下就進到 Hide Within 裡),箭頭先留著幾秒當提示
        if (level.AppearSerial != lastAppearSerial)
        {
            lastAppearSerial = level.AppearSerial;
            appearUntil = Time.unscaledTime + appearHoldSeconds;
        }
        bool appearing = show && Time.unscaledTime < appearUntil;
        float want = !show ? 0f
            : appearing && offAngle > appearHideWithinDegrees ? 1f
            : Mathf.InverseLerp(hideWithinDegrees, Mathf.Max(hideWithinDegrees + 0.01f, fullAtDegrees), offAngle);
        alpha = Mathf.MoveTowards(alpha, want, dt / fadeSeconds);
        if (alpha <= 0f) { if (meshRenderer.enabled) meshRenderer.enabled = false; hasAngle = false; return; }
        if (!meshRenderer.enabled) meshRenderer.enabled = true;

        // 箭頭在圓圈上的角度:看天敵在左右上下哪邊。正後方(左右上下都很小)時往設定的那邊
        // 天敵在身後(z < 0):只指左或右(要轉身的方向),不指上下;在前方:上下乘 Vertical Weight(轉身才是主要動作)
        // 剛出現、天敵已經在圓圈裡面(看得到):箭頭放在視線中心和天敵中間、指向天敵(不然會指到天敵外面)
        bool inView = appearing && local.z > 0f && offAngle * InViewRingRatio < ringDegrees;
        Vector2 dir2;
        if (local.z < 0f)
        {
            float side = Mathf.Abs(local.x) > 1e-4f ? Mathf.Sign(local.x) : (behindPointsRight ? 1f : -1f);
            dir2 = new Vector2(side, 0f);
        }
        else dir2 = new Vector2(local.x, local.y * (inView ? 1f : verticalWeight));
        if (dir2.sqrMagnitude < 1e-6f) dir2 = behindPointsRight ? Vector2.right : Vector2.left;
        float targetAngle = Mathf.Atan2(dir2.y, dir2.x) * Mathf.Rad2Deg;
        if (!hasAngle) { shownAngle = targetAngle; angleVel = 0f; hasAngle = true; }
        else shownAngle = Mathf.SmoothDampAngle(shownAngle, targetAngle, ref angleVel, followSeconds, Mathf.Infinity, dt);

        danger = level.CurrentPhase == HeronLevel.Phase.BChase
              && (heron.CurrentState == HeronThreat.State.Approach || heron.CurrentState == HeronThreat.State.Attack)
              && !heron.PainShaking;

        // 擺位置:圓圈上 shownAngle 的那一點,面向眼睛,箭頭往外指
        float a = shownAngle * Mathf.Deg2Rad;
        float pulse = pulseMeters * (0.5f + 0.5f * Mathf.Sin(Time.unscaledTime * pulsePerSecond * (danger ? 2f : 1f) * Mathf.PI * 2f));
        float ringRad = (inView ? offAngle * InViewRingRatio : ringDegrees) * Mathf.Deg2Rad;   // 邊界上兩個一樣大,不會跳
        Vector3 onRing = new Vector3(Mathf.Cos(a) * Mathf.Sin(ringRad), Mathf.Sin(a) * Mathf.Sin(ringRad), Mathf.Cos(ringRad));
        Vector3 outward = new Vector3(Mathf.Cos(a), Mathf.Sin(a), 0f);
        if (root.parent != head) root.SetParent(head, false);
        root.localPosition = onRing * distanceMeters + outward * pulse;
        // 面向眼睛(+z = onRing),箭頭的 +x 指向 outward。LookRotation 的 +x = Cross(up, fwd) → up = Cross(fwd, outward)
        Vector3 up = Vector3.Cross(onRing, outward).normalized;
        if (up.sqrMagnitude < 1e-6f) up = Vector3.up;
        root.localRotation = Quaternion.LookRotation(onRing, up);
        root.localScale = Vector3.one;

        Color c = danger ? dangerColor : farColor;
        c.a *= alpha;
        var cols = new Color[] { c, c, c, c };
        mesh.colors = cols;
    }
}
