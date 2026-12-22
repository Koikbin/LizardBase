using UnityEngine;

// 指向目標的箭頭(例如任務完成後指向傳送門)。做法和 LabObjectiveArrows 一樣:
//   - 目標上方的向下箭頭:上下彈跳、轉向面對玩家,蓋在所有東西前面(隔著石頭也看得到)
//   - 視野邊緣箭頭:目標不在視線中央附近時,視野邊緣出現箭頭指向目標(掛在頭底下)
// Target 有值就顯示、設成 null 就淡出(MissionHub 完成一關時指定傳送門,走進傳送門時清掉)。
// 自己產生網格和材質,執行時產生。
public class GuideTargetArrows : MonoBehaviour
{
    [Tooltip("要指的目標。null = 不顯示")]
    public Transform target;
    [Tooltip("頭(CenterEyeAnchor)。留空 = 從 OVRCameraRig 讀")]
    public Transform head;

    [Header("目標上方的向下箭頭(世界單位;玩家 0.25 倍大,0.1 ≈ 真實 40 公分)")]
    public bool showMarker = true;
    [Tooltip("箭頭尖端離目標外框頂端多高")]
    [Min(0f)] public float markerHeight = 0.05f;
    [Min(0.005f)] public float markerLength = 0.08f;
    [Min(0.005f)] public float markerWidth = 0.07f;
    [Min(0f)] public float markerBob = 0.02f;
    [Tooltip("目標箭頭看起來至少多大(視角,度):目標很遠時自動放大。0 = 不放大")]
    [Min(0f)] public float minMarkerDegrees = 4f;

    [Header("視野邊緣箭頭(真實公尺 / 度)")]
    public bool showEdgeArrow = true;
    [Range(5f, 90f)] public float hideWithinDegrees = 25f;
    [Range(5f, 120f)] public float fullAtDegrees = 35f;
    [Min(0.05f)] public float distanceMeters = 0.6f;
    [Range(5f, 45f)] public float ringDegrees = 20f;
    [Min(0.005f)] public float edgeLengthMeters = 0.06f;
    [Min(0.005f)] public float edgeWidthMeters = 0.07f;
    [Range(0f, 1f)] public float verticalWeight = 0.5f;

    [Header("外觀")]
    public Color color = new Color(1f, 0.85f, 0.2f, 0.95f);
    [Range(0f, 1f)] public float notch = 0.4f;
    [Range(0f, 1f)] public float minBrightness = 0.55f;
    [Min(0f)] public float pulsePerSecond = 1.5f;
    [Min(0.01f)] public float fadeSeconds = 0.35f;
    [Min(0f)] public float followSeconds = 0.08f;
    [Min(0f)] public float edgePulseMeters = 0.012f;

    Material markerMat, edgeMat;
    Mesh markerMesh, edgeMesh;
    Transform markerRoot, edgeRoot;
    MeshRenderer markerRenderer, edgeRenderer;
    Transform boundsOf;
    Bounds targetBounds;
    float alpha, shownAngle, angleVel;
    bool hasAngle;

    void OnDestroy()
    {
        if (markerMesh != null) Destroy(markerMesh);
        if (edgeMesh != null) Destroy(edgeMesh);
        if (markerMat != null) Destroy(markerMat);
        if (edgeMat != null) Destroy(edgeMat);
        if (markerRoot != null) Destroy(markerRoot.gameObject);
        if (edgeRoot != null) Destroy(edgeRoot.gameObject);
    }

    void CacheBounds()
    {
        boundsOf = target;
        bool ok = false;
        foreach (var r in target.GetComponentsInChildren<Renderer>())
        {
            if (r.bounds.size.sqrMagnitude < 1e-12f) continue;
            if (!ok) { targetBounds = r.bounds; ok = true; }
            else targetBounds.Encapsulate(r.bounds);
        }
        if (!ok) targetBounds = new Bounds(target.position, Vector3.one * 0.05f);
    }

    MeshRenderer NewArrow(string name, out Transform root, out Mesh mesh, Material mat, float L, float W)
    {
        var go = new GameObject(name);
        go.hideFlags = HideFlags.DontSave;
        root = go.transform;
        mesh = new Mesh { name = name };
        go.AddComponent<MeshFilter>().sharedMesh = mesh;
        var r = go.AddComponent<MeshRenderer>();
        r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        r.receiveShadows = false;
        r.sharedMaterial = mat;
        r.enabled = false;
        // 箭頭指向 +x,平面在 XY,兩面都畫
        mesh.vertices = new[]
        {
            new Vector3(L * 0.5f, 0f, 0f),
            new Vector3(-L * 0.5f, W * 0.5f, 0f),
            new Vector3(-L * 0.5f + notch * L, 0f, 0f),
            new Vector3(-L * 0.5f, -W * 0.5f, 0f),
        };
        mesh.colors = new Color[4];
        mesh.triangles = new[] { 0, 1, 2, 0, 2, 3, 0, 2, 1, 0, 3, 2 };
        mesh.bounds = new Bounds(Vector3.zero, Vector3.one * 2f);
        return r;
    }

    void EnsureBuilt()
    {
        if (markerRoot != null && edgeRoot != null) return;
        var shader = Shader.Find("UI/Default");
        if (shader == null) shader = Shader.Find("Sprites/Default");
        markerMat = new Material(shader) { name = "GuideTargetMarker(執行時產生)", renderQueue = 4005 };
        markerMat.SetInt("unity_GUIZTestMode", (int)UnityEngine.Rendering.CompareFunction.Always);
        edgeMat = new Material(shader) { name = "GuideTargetEdge(執行時產生)", renderQueue = 4010 };
        edgeMat.SetInt("unity_GUIZTestMode", (int)UnityEngine.Rendering.CompareFunction.Always);
        markerRenderer = NewArrow("目標箭頭(執行時產生)", out markerRoot, out markerMesh, markerMat, markerLength, markerWidth);
        edgeRenderer = NewArrow("目標邊緣箭頭(執行時產生)", out edgeRoot, out edgeMesh, edgeMat, edgeLengthMeters, edgeWidthMeters);
    }

    static void SetColor(Mesh m, Color c) { m.colors = new[] { c, c, c, c }; }

    void LateUpdate()
    {
        if (head == null) head = GuideRigUtil.ResolveHead(null, null);
        EnsureBuilt();
        bool have = target != null && target.gameObject.activeInHierarchy;
        if (have && boundsOf != target) CacheBounds();

        float dt = Time.unscaledDeltaTime;
        alpha = Mathf.MoveTowards(alpha, have ? 1f : 0f, dt / fadeSeconds);
        if (alpha <= 0f || boundsOf == null)
        {
            if (markerRenderer.enabled) markerRenderer.enabled = false;
            if (edgeRenderer.enabled) edgeRenderer.enabled = false;
            hasAngle = false;
            return;
        }

        Vector3 targetPos = targetBounds.center;
        float t = Time.unscaledTime;
        float wave = 0.5f + 0.5f * Mathf.Sin(t * pulsePerSecond * Mathf.PI * 2f);
        Color c = color;
        float bright = Mathf.Lerp(minBrightness, 1f, wave);
        c.r *= bright; c.g *= bright; c.b *= bright;

        // 目標上方的向下箭頭
        if (markerRenderer.enabled != showMarker) markerRenderer.enabled = showMarker;
        if (showMarker)
        {
            // 遠的時候放大:看起來至少 Min Marker Degrees 度(2026-12-22:地洞傳送門在 15 m 外,8 cm 的箭頭看不到)
            float k = 1f;
            if (head != null && minMarkerDegrees > 0f)
            {
                float d = Vector3.Distance(head.position, targetPos);
                float want = 2f * d * Mathf.Tan(minMarkerDegrees * 0.5f * Mathf.Deg2Rad);
                k = Mathf.Max(1f, want / Mathf.Max(0.001f, markerLength));
            }
            markerRoot.localScale = Vector3.one * k;
            markerRoot.position = new Vector3(targetPos.x, targetBounds.max.y + (markerHeight + markerLength * 0.5f + markerBob * wave) * k, targetPos.z);
            Vector3 toEye = head != null ? head.position - markerRoot.position : -Vector3.forward;
            toEye.y = 0f;
            if (toEye.sqrMagnitude < 1e-8f) toEye = Vector3.forward;
            Vector3 fwd = toEye.normalized;
            markerRoot.rotation = Quaternion.LookRotation(fwd, Vector3.Cross(fwd, Vector3.down).normalized);
            Color mc = c; mc.a *= alpha;
            SetColor(markerMesh, mc);
        }

        // 視野邊緣箭頭
        if (!showEdgeArrow || head == null) { if (edgeRenderer.enabled) edgeRenderer.enabled = false; return; }
        Vector3 local = head.InverseTransformDirection(targetPos - head.position);
        float offAngle = local.sqrMagnitude > 1e-8f ? Vector3.Angle(Vector3.forward, local) : 0f;
        float edgeAlpha = alpha * Mathf.InverseLerp(hideWithinDegrees, Mathf.Max(hideWithinDegrees + 0.01f, fullAtDegrees), offAngle);
        if (edgeAlpha <= 0f) { if (edgeRenderer.enabled) edgeRenderer.enabled = false; hasAngle = false; return; }
        if (!edgeRenderer.enabled) edgeRenderer.enabled = true;

        Vector2 dir2 = local.z < 0f
            ? new Vector2(Mathf.Abs(local.x) > 1e-4f ? Mathf.Sign(local.x) : 1f, 0f)   // 在身後:只指左右
            : new Vector2(local.x, local.y * verticalWeight);
        if (dir2.sqrMagnitude < 1e-6f) dir2 = Vector2.right;
        float targetAngle = Mathf.Atan2(dir2.y, dir2.x) * Mathf.Rad2Deg;
        if (!hasAngle) { shownAngle = targetAngle; angleVel = 0f; hasAngle = true; }
        else shownAngle = Mathf.SmoothDampAngle(shownAngle, targetAngle, ref angleVel, followSeconds, Mathf.Infinity, dt);

        float a = shownAngle * Mathf.Deg2Rad;
        float ringRad = ringDegrees * Mathf.Deg2Rad;
        Vector3 onRing = new Vector3(Mathf.Cos(a) * Mathf.Sin(ringRad), Mathf.Sin(a) * Mathf.Sin(ringRad), Mathf.Cos(ringRad));
        Vector3 outward = new Vector3(Mathf.Cos(a), Mathf.Sin(a), 0f);
        if (edgeRoot.parent != head) edgeRoot.SetParent(head, false);
        edgeRoot.localPosition = onRing * distanceMeters + outward * (edgePulseMeters * wave);
        Vector3 eup = Vector3.Cross(onRing, outward).normalized;
        if (eup.sqrMagnitude < 1e-6f) eup = Vector3.up;
        edgeRoot.localRotation = Quaternion.LookRotation(onRing, eup);
        edgeRoot.localScale = Vector3.one;
        Color ec = c; ec.a *= edgeAlpha;
        SetColor(edgeMesh, ec);
    }
}
