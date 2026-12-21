using UnityEngine;

// 進實驗室前:第一次成功防禦後、天敵退開時,視野邊緣出現綠色箭頭指向要爬進去的窗戶(天敵走過來、攻擊時收起來,不和天敵方向箭頭混在一起)。
// 實驗室目標箭頭:遭遇天敵、爬進實驗室(天敵關過關)後,
//   1. 箭頭指向硬碟(還沒吃到)
//   2. 吃到硬碟後,箭頭改指向出口窗戶
//   3. 玩家離開實驗室室內範圍(爬出窗戶)→ 箭頭消失
// 兩種箭頭:
//   - 目標上方的向下箭頭:上下彈跳、轉向面對玩家,蓋在所有東西前面(隔著架子也看得到)
//   - 視野邊緣箭頭:目標不在視線中央附近時,視野邊緣出現箭頭指向目標(掛在頭底下,和天敵方向箭頭同一套做法)
// 自己產生網格和材質,執行時產生、不改 prefab。
public class LabObjectiveArrows : MonoBehaviour
{
    [Header("連結(留空 = 自動找)")]
    public HeronLevel level;
    public DataDriveEat drive;
    public WindowClimbIn windowClimb;
    [Tooltip("頭(CenterEyeAnchor)。視野邊緣箭頭掛在它底下")]
    public Transform head;
    [Tooltip("出口窗戶的位置(箭頭指這裡)。留空 = 自動用 Window Climb In 裡能往外爬(有室外落點)的窗戶中,離玩家最近的那扇的窗洞中心")]
    public Transform exitWindow;

    [Tooltip("要爬進去的窗戶(進實驗室前箭頭指這裡)。留空 = Window Climb In 裡第一扇有室內落點的窗戶(南窗)")]
    public Transform enterWindow;

    [Header("什麼時候顯示")]
    [Tooltip("勾選 = 進實驗室前,天敵退開時也用視野邊緣箭頭指向要爬進去的窗戶")]
    public bool showEnterArrow = true;
    [Tooltip("勾選 = USB 任務開始後、天敵還沒出現前,就用箭頭(窗戶上方向下箭頭 + 視野邊緣箭頭)告訴玩家實驗室的窗戶在哪裡;天敵出現就收起來")]
    public bool showLabBeforeHeron = true;
    [Tooltip("勾選 = 不管天敵關有沒有過,一直顯示(擺位置/調大小用,打包前要關)")]
    public bool alwaysShow = false;
    [Tooltip("勾選 = 吃到硬碟後玩家離開實驗室室內範圍(爬出去)就收掉箭頭")]
    public bool hideWhenLeftLab = true;

    [Header("目標上方的向下箭頭(世界單位;玩家 0.25 倍大,0.1 ≈ 真實 40 公分)")]
    public bool showMarker = true;
    [Tooltip("箭頭尖端離目標外框頂端多高")]
    [Min(0f)] public float markerHeight = 0.05f;
    [Min(0.005f)] public float markerLength = 0.06f;
    [Min(0.005f)] public float markerWidth = 0.05f;
    [Tooltip("上下彈跳多少")]
    [Min(0f)] public float markerBob = 0.015f;
    [Tooltip("勾選 = 蓋在所有東西前面(隔著架子、牆也看得到)")]
    public bool markerOnTop = true;

    [Header("視野邊緣箭頭(真實公尺 / 度)")]
    public bool showEdgeArrow = true;
    [Tooltip("目標在視線中心這麼多度以內 = 看得到了,邊緣箭頭淡出")]
    [Range(5f, 90f)] public float hideWithinDegrees = 25f;
    [Tooltip("超過這個角度才完全出現")]
    [Range(5f, 120f)] public float fullAtDegrees = 35f;
    [Min(0.05f)] public float distanceMeters = 0.6f;
    [Range(5f, 45f)] public float ringDegrees = 20f;
    [Min(0.005f)] public float edgeLengthMeters = 0.06f;
    [Min(0.005f)] public float edgeWidthMeters = 0.07f;
    [Range(0f, 1f)] public float verticalWeight = 0.5f;

    [Header("外觀")]
    [Tooltip("指向硬碟的顏色")]
    public Color driveColor = new Color(0.25f, 1f, 0.35f, 0.95f);
    [Tooltip("指向入口窗戶的顏色(進實驗室前)")]
    public Color enterColor = new Color(0.25f, 1f, 0.35f, 0.95f);
    [Tooltip("指向出口窗戶的顏色")]
    public Color exitColor = new Color(1f, 0.85f, 0.2f, 0.95f);
    [Range(0f, 1f)] public float notch = 0.4f;
    [Range(0f, 1f)] public float minBrightness = 0.55f;
    [Min(0f)] public float pulsePerSecond = 1.5f;
    [Min(0.01f)] public float fadeSeconds = 0.35f;
    [Min(0f)] public float followSeconds = 0.08f;
    [Tooltip("視野邊緣箭頭往外一推一推的距離(真實公尺)")]
    [Min(0f)] public float edgePulseMeters = 0.012f;

    [Header("除錯")]
    public bool logEvents = true;

    public enum Goal { None, Drive, Exit, Done, Enter, Approach }   // Approach = 天敵還沒出現,指向實驗室窗戶

    [Header("目前(唯讀)")]
    [SerializeField] Goal goal = Goal.None;
    [SerializeField] float alpha;
    [SerializeField] float offAngle;
    [SerializeField] Vector3 targetPos;

    Material markerMat, edgeMat;
    Mesh markerMesh, edgeMesh;
    Transform markerRoot, edgeRoot;
    MeshRenderer markerRenderer, edgeRenderer;
    Bounds driveBounds;
    bool driveBoundsOk;
    float shownAngle, angleVel;
    bool hasAngle;
    bool markerForGoal = true;
    Color shownColor;
    bool dirty = true;

    void Awake()
    {
        if (level == null) level = FindFirstObjectByType<HeronLevel>();
        if (drive == null) drive = FindFirstObjectByType<DataDriveEat>();
        if (windowClimb == null) windowClimb = FindFirstObjectByType<WindowClimbIn>();
    }

    void Start()
    {
        CacheDriveBounds();
        if (level == null) Debug.LogWarning("[LabObjectiveArrows] 找不到 HeronLevel,箭頭不會出現(除非勾 Always Show)", this);
        if (drive == null) Debug.LogWarning("[LabObjectiveArrows] 找不到 DataDriveEat,直接指出口窗戶", this);
        if (exitWindow == null && windowClimb == null) Debug.LogWarning("[LabObjectiveArrows] 沒有出口窗戶也找不到 WindowClimbIn,吃完硬碟後沒有箭頭", this);
    }

    void OnValidate() { dirty = true; }

    void OnDestroy()
    {
        if (markerMesh != null) Destroy(markerMesh);
        if (edgeMesh != null) Destroy(edgeMesh);
        if (markerMat != null) Destroy(markerMat);
        if (edgeMat != null) Destroy(edgeMat);
        if (markerRoot != null) Destroy(markerRoot.gameObject);
        if (edgeRoot != null) Destroy(edgeRoot.gameObject);
    }

    // 硬碟吃掉前先記下外框(吃掉後 renderer 關掉、硬碟會被吸走)
    void CacheDriveBounds()
    {
        driveBoundsOk = false;
        if (drive == null) return;
        Transform t = drive.drive != null ? drive.drive : drive.transform;
        foreach (var r in t.GetComponentsInChildren<Renderer>())
        {
            // 空網格(大小 0)的外框在原點附近:硬碟裡有 3 個,算進來外框中心會跑到實驗室外面 8 公尺(2026-12-13)
            if (r.bounds.size.sqrMagnitude < 1e-12f) continue;
            if (!driveBoundsOk) { driveBounds = r.bounds; driveBoundsOk = true; }
            else driveBounds.Encapsulate(r.bounds);
        }
        if (!driveBoundsOk) { driveBounds = new Bounds(t.position, Vector3.one * 0.02f); driveBoundsOk = true; }
    }

    bool DriveEaten => drive == null
        || drive.CurrentState == DataDriveEat.State.WaitTriggerUp
        || drive.CurrentState == DataDriveEat.State.Done;

    bool InsideLab()
    {
        if (level == null || level.labInsideZone == null || level.playerFeet == null) return true;
        return level.labInsideZone.Contains(level.playerFeet.position);
    }

    Vector3 PlayerPos()
    {
        if (level != null && level.playerFeet != null) return level.playerFeet.position;
        return head != null ? head.position : transform.position;
    }

    // 出口窗戶:目標點 + 外框頂端
    bool ExitTarget(out Vector3 center, out float top)
    {
        center = Vector3.zero; top = 0f;
        if (exitWindow != null) { center = exitWindow.position; top = center.y; return true; }
        if (windowClimb == null || windowClimb.windows == null) return false;
        Vector3 p = PlayerPos();
        float best = float.MaxValue; bool found = false;
        foreach (var w in windowClimb.windows)
        {
            if (w == null || w.opening == null || w.outsideLanding == null) continue;
            var box = w.opening.GetComponent<Collider>();
            Bounds b = box != null ? box.bounds : new Bounds(w.opening.transform.position, Vector3.zero);
            float d = (b.center - p).sqrMagnitude;
            if (d < best) { best = d; center = b.center; top = b.max.y; found = true; }
        }
        return found;
    }

    // 入口窗戶的窗洞中心
    bool EnterTarget(out Vector3 center) => EnterTarget(out center, out _);

    bool EnterTarget(out Vector3 center, out float top)
    {
        center = Vector3.zero; top = 0f;
        if (enterWindow != null) { center = enterWindow.position; top = center.y; return true; }
        if (windowClimb == null || windowClimb.windows == null) return false;
        foreach (var w in windowClimb.windows)
        {
            if (w == null || w.opening == null || w.landing == null) continue;
            var box = w.opening.GetComponent<Collider>();
            center = box != null ? box.bounds.center : w.opening.transform.position;
            top = box != null ? box.bounds.max.y : center.y;
            return true;
        }
        return false;
    }

    void UpdateGoal()
    {
        Goal want;
        if (showEnterArrow && level != null && level.ClimbTime) want = Goal.Enter;
        else if (showLabBeforeHeron && level != null && level.CurrentPhase == HeronLevel.Phase.Idle
                 && !string.IsNullOrEmpty(level.onlyDuringLevel) && MissionHub.IsPlaying(level.onlyDuringLevel) && !InsideLab()) want = Goal.Approach;
        else if (!alwaysShow && (level == null || level.CurrentPhase != HeronLevel.Phase.Passed)) want = goal == Goal.Done ? Goal.Done : Goal.None;
        else if (goal == Goal.Done) want = Goal.Done;
        else if (!DriveEaten) want = Goal.Drive;
        else if (hideWhenLeftLab && !alwaysShow && !InsideLab()) want = Goal.Done;
        else want = Goal.Exit;

        if (want == goal) return;
        if (logEvents)
        {
            string msg = want == Goal.Drive ? "箭頭指向硬碟"
                       : want == Goal.Exit ? "吃到硬碟了,箭頭改指向出口窗戶"
                       : want == Goal.Enter ? "天敵退開,箭頭指向要爬進去的窗戶"
                       : want == Goal.Approach ? "USB 任務開始,箭頭指向實驗室窗戶"
                       : want == Goal.Done ? "離開實驗室,箭頭收掉" : "箭頭關閉";
            Debug.Log("[LabObjectiveArrows] " + msg, this);
        }
        goal = want;
    }

    void EnsureBuilt()
    {
        if (markerRoot == null)
        {
            var go = new GameObject("實驗室目標箭頭(執行時產生)");
            go.hideFlags = HideFlags.DontSave;
            markerRoot = go.transform;
            go.AddComponent<MeshFilter>().sharedMesh = markerMesh = new Mesh { name = "LabObjectiveMarker" };
            markerRenderer = go.AddComponent<MeshRenderer>();
            markerRenderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            markerRenderer.receiveShadows = false;
            markerRenderer.enabled = false;
            dirty = true;
        }
        if (edgeRoot == null)
        {
            var go = new GameObject("實驗室目標邊緣箭頭(執行時產生)");
            go.hideFlags = HideFlags.DontSave;
            edgeRoot = go.transform;
            go.AddComponent<MeshFilter>().sharedMesh = edgeMesh = new Mesh { name = "LabObjectiveEdge" };
            edgeRenderer = go.AddComponent<MeshRenderer>();
            edgeRenderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            edgeRenderer.receiveShadows = false;
            edgeRenderer.enabled = false;
            dirty = true;
        }
        if (!dirty) return;
        dirty = false;

        var shader = Shader.Find("UI/Default");
        if (shader == null) shader = Shader.Find("Sprites/Default");
        if (edgeMat == null)
        {
            edgeMat = new Material(shader) { name = "LabObjectiveEdge(執行時產生)" };
            edgeMat.SetInt("unity_GUIZTestMode", (int)UnityEngine.Rendering.CompareFunction.Always);
            edgeMat.renderQueue = 4010;
            edgeRenderer.sharedMaterial = edgeMat;
        }
        if (markerMat == null)
        {
            markerMat = new Material(shader) { name = "LabObjectiveMarker(執行時產生)" };
            markerRenderer.sharedMaterial = markerMat;
        }
        markerMat.SetInt("unity_GUIZTestMode", (int)(markerOnTop ? UnityEngine.Rendering.CompareFunction.Always : UnityEngine.Rendering.CompareFunction.LessEqual));
        markerMat.renderQueue = markerOnTop ? 4005 : 3100;

        BuildArrow(markerMesh, markerLength, markerWidth);
        BuildArrow(edgeMesh, edgeLengthMeters, edgeWidthMeters);
    }

    // 箭頭指向 +x,平面在 XY:尖端 (+L/2,0),兩翼 (-L/2,±W/2),尾巴凹口 (-L/2+notch·L,0)。兩面都畫
    void BuildArrow(Mesh m, float L, float W)
    {
        m.Clear();
        m.vertices = new[]
        {
            new Vector3(L * 0.5f, 0f, 0f),
            new Vector3(-L * 0.5f, W * 0.5f, 0f),
            new Vector3(-L * 0.5f + notch * L, 0f, 0f),
            new Vector3(-L * 0.5f, -W * 0.5f, 0f),
        };
        m.colors = new Color[4];
        m.triangles = new[] { 0, 1, 2, 0, 2, 3, 0, 2, 1, 0, 3, 2 };
        m.bounds = new Bounds(Vector3.zero, Vector3.one * 2f);
    }

    static void SetColor(Mesh m, Color c) { m.colors = new[] { c, c, c, c }; }

    void LateUpdate()
    {
        UpdateGoal();
        if (head == null) head = GuideRigUtil.ResolveHead(null, null);
        EnsureBuilt();

        float dt = Time.unscaledDeltaTime;
        bool haveTarget = false;
        float top = 0f;
        Color wantColor = driveColor;
        if (goal == Goal.Drive && driveBoundsOk)
        {
            targetPos = driveBounds.center; top = driveBounds.max.y; haveTarget = true;
        }
        else if (goal == Goal.Exit)
        {
            haveTarget = ExitTarget(out targetPos, out top);
            wantColor = exitColor;
        }
        else if (goal == Goal.Enter)
        {
            haveTarget = EnterTarget(out targetPos);
            wantColor = enterColor;
        }
        else if (goal == Goal.Approach)
        {
            haveTarget = EnterTarget(out targetPos, out top);
            wantColor = enterColor;
        }
        if (haveTarget) markerForGoal = goal != Goal.Enter;   // 入口窗戶的牆上已經有路線箭頭,不再加向下箭頭;淡出時維持原本的

        alpha = Mathf.MoveTowards(alpha, haveTarget ? 1f : 0f, dt / fadeSeconds);
        if (alpha <= 0f)
        {
            if (markerRenderer.enabled) markerRenderer.enabled = false;
            if (edgeRenderer.enabled) edgeRenderer.enabled = false;
            hasAngle = false;
            return;
        }
        if (haveTarget) shownColor = wantColor;   // 淡出時保持原本顏色

        float t = Time.unscaledTime;
        float wave = 0.5f + 0.5f * Mathf.Sin(t * pulsePerSecond * Mathf.PI * 2f);
        Color c = shownColor;
        float bright = Mathf.Lerp(minBrightness, 1f, wave);
        c.r *= bright; c.g *= bright; c.b *= bright;

        // 目標上方的向下箭頭:尖端朝下,繞垂直軸轉向玩家
        bool markerOn = showMarker && markerForGoal;
        if (markerRenderer.enabled != markerOn) markerRenderer.enabled = markerOn;
        if (markerOn)
        {
            markerRoot.SetParent(null, false);
            markerRoot.position = new Vector3(targetPos.x, top + markerHeight + markerLength * 0.5f + markerBob * wave, targetPos.z);
            Vector3 toEye = head != null ? head.position - markerRoot.position : -Vector3.forward;
            toEye.y = 0f;
            if (toEye.sqrMagnitude < 1e-8f) toEye = Vector3.forward;
            // 箭頭平面的法線(+z)朝玩家,+x(尖端)朝下:up = Cross(forward, right) 讓 +x = 下
            Vector3 fwd = toEye.normalized;
            Vector3 up = Vector3.Cross(fwd, Vector3.down).normalized;
            markerRoot.rotation = Quaternion.LookRotation(fwd, up);
            Color mc = c; mc.a *= alpha;
            SetColor(markerMesh, mc);
        }

        // 視野邊緣箭頭
        if (!showEdgeArrow || head == null)
        {
            if (edgeRenderer.enabled) edgeRenderer.enabled = false;
            return;
        }
        Vector3 local = head.InverseTransformDirection(targetPos - head.position);
        offAngle = local.sqrMagnitude > 1e-8f ? Vector3.Angle(Vector3.forward, local) : 0f;
        float edgeAlpha = alpha * Mathf.InverseLerp(hideWithinDegrees, Mathf.Max(hideWithinDegrees + 0.01f, fullAtDegrees), offAngle);
        if (edgeAlpha <= 0f) { if (edgeRenderer.enabled) edgeRenderer.enabled = false; hasAngle = false; return; }
        if (!edgeRenderer.enabled) edgeRenderer.enabled = true;

        Vector2 dir2;
        if (local.z < 0f) dir2 = new Vector2(Mathf.Abs(local.x) > 1e-4f ? Mathf.Sign(local.x) : 1f, 0f);   // 在身後:只指左右
        else dir2 = new Vector2(local.x, local.y * verticalWeight);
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
