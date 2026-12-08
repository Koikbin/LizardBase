using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using TMPro;
using UnityEngine;

// 沼澤活力(場景1 的「沼澤與樹枝」)。不用 SwampZone、不改任何現有腳本。
//   在沼澤裡:腳底的水平位置落在沼澤模型的範圍內,而且腳底不比泥巴表面高太多(站在樹枝上 = 不在沼澤裡)。
//            沼澤模型沒有碰撞,所以用模型的頂點在開始時算一張「泥巴表面高度」的格子圖來判斷。
//   活力:在沼澤裡超過 Grace Seconds 秒後開始下降,經過 Drain Seconds 秒從滿降到 0;離開沼澤(爬上樹枝、上岸)就停止下降。
//   樹枝:第一次被爬上(手抓著攀爬,或站在上面)就開始往下沉,Sink Seconds 秒後整根沉進沼澤、消失。
//         攀爬中的玩家跟著樹枝一起往下。
//   活力歸 0 → 和地洞失溫一樣:不能移動、舌頭不能用、畫面變暗、死亡引導顯示一句台詞和「重來」按鈕;
//         按下重來 → 回到重生點(沼澤邊),活力回滿、樹枝回到原位。
//   台詞(各說一次):第一次陷入沼澤、第一次爬上樹、爬過樹之後第一次離開沼澤一帶(引導回太空船)。
public class SwampVitality : MonoBehaviour
{
    public enum State { Active, Dead, Respawning, Stopped }

    [Header("沼澤(模型要開 Read/Write)")]
    [Tooltip("沼澤表面的模型(有 MeshFilter)。沼澤與樹枝/物件_1、物件_3、物件_5")]
    public MeshFilter[] swampMeshes;
    [Tooltip("高度格子的大小(公尺,世界座標)")]
    [Min(0.01f)] public float gridCell = 0.05f;
    [Tooltip("腳底最多比泥巴表面高多少還算在沼澤裡(真實公尺,會乘玩家縮放)")]
    public float surfaceTolerance = 0.3f;
    [Tooltip("腳底比泥巴表面低超過這個值就不算(世界公尺,避免地底的地洞被算進來)")]
    public float maxBelowSurface = 0.6f;
    [Tooltip("沼澤一帶 = 沼澤範圍再往外這麼多(世界公尺)。在這一帶裡才顯示活力面板;爬過樹後離開這一帶 = 說回太空船的台詞")]
    public float regionMargin = 0.8f;

    [Header("樹枝(要有碰撞)")]
    public Collider[] branches;
    [Tooltip("身體離樹枝多近算碰到(真實公尺,會乘玩家縮放)")]
    public float branchTouchMeters = 0.12f;
    [Tooltip("手離樹枝多近算抓著(真實公尺,會乘玩家縮放)")]
    public float handTouchMeters = 0.1f;
    [Tooltip("樹枝被爬上後,幾秒沉到底")]
    [Min(1f)] public float sinkSeconds = 20f;
    [Tooltip("沉到樹枝頂端比泥巴表面再低多少(世界公尺)才算沉完")]
    public float sinkExtra = 0.05f;
    [Tooltip("攀爬中的玩家跟著樹枝一起往下")]
    public bool carryClimber = true;

    [Header("活力")]
    public float maxVitality = 100f;
    [Tooltip("在沼澤裡待多久(秒)才開始掉活力。離開沼澤就重新計算")]
    [Min(0f)] public float graceSeconds = 3f;
    [Tooltip("開始掉之後,從滿到 0 要幾秒")]
    [Min(1f)] public float drainSeconds = 25f;
    [Tooltip("不在沼澤裡時每秒回復多少(0 = 不回復)")]
    [Min(0f)] public float recoverPerSecond = 0f;
    [Tooltip("活力低於這個比例:每秒左手把震一下")]
    [Range(0f, 1f)] public float hapticBelow = 0.3f;

    [Header("玩家(留空 = 自動找)")]
    public Transform player;
    public LizardLocomotion locomotion;
    public DebugStickTurn stickTurn;
    public TongueTrigger tongue;

    [Header("台詞(各說一次,用自己的 GuideRunner 顯示)")]
    public GuideRunner lineRunner;
    [TextArea(1, 4)] public string enterLine = "你現在陷入沼澤\n身體活力開始下降\n抓住樹枝離開沼澤";
    [TextArea(1, 4)] public string branchLine = "樹現在也在下沉了\n趕緊到下一棵樹";
    [TextArea(1, 4)] public string leaveLine = "成功離開沼澤\n太空船就在前方\n趕快回去";
    [Min(0.5f)] public float lineSeconds = 6f;
    [Tooltip("台詞字型(預先載入字元用)。留空時在編輯器會自動填 Assets/Fonts/NotoSansTC SDF.asset")]
    public TMP_FontAsset font;
    public string enteredEvent = "swamp_entered";
    public string branchEvent = "branch_climbed";
    public string leftEvent = "swamp_left";

    [Header("死亡(跟地洞失溫一樣)")]
    [Tooltip("死亡畫面(變暗),可以用另一個 CaveColdDeathEffect")]
    public CaveColdDeathEffect deathEffect;
    [Tooltip("死亡引導(一句台詞 + 重來按鈕,完成事件 = Retry Event)。它結束 = 重來")]
    public GuideRunner deathGuide;
    public string retryEvent = "swamp_retry";
    [Tooltip("重來時回到這裡(位置 = 腳底,Y 軸角度 = 面向)")]
    public Transform respawnPoint;
    public float respawnLift = 0.02f;
    [Tooltip("死亡時要隱藏的主引導字幕,重來後恢復")]
    public GuideSubtitle[] hideSubtitles;
    [Tooltip("死亡時要隱藏的物件(主引導的繼續按鈕),重來後恢復")]
    public GameObject[] hideObjects;
    [Tooltip("主引導。死亡期間停用,重來後回到死亡前那一句")]
    public GuideRunner mainGuide;
    [Min(0f)] public float holdDarkSeconds = 0.7f;
    [Min(0f)] public float maxWaitHeadTrackedSeconds = 3f;

    [Header("除錯")]
    public bool logEvents = true;

    public State CurrentState => state;
    public float Vitality => vitality;
    public float Vitality01 => maxVitality > 0f ? Mathf.Clamp01(vitality / maxVitality) : 0f;
    public bool InSwamp { get; private set; }
    public bool OnBranch { get; private set; }
    public bool InRegion { get; private set; }
    public bool Draining { get; private set; }

    const string FontPath = "Assets/Fonts/NotoSansTC SDF.asset";

    State state = State.Active;
    float vitality;
    float swampTime;
    float hapticTimer;
    CharacterController controller;
    Transform leftHand, rightHand;

    // 泥巴表面高度格子
    float[] heights;
    int nx, nz;
    Vector2 gridMin;
    bool gridReady;

    // 樹枝
    class Branch
    {
        public Collider col;
        public Transform tr;
        public Vector3 startPos;
        public float depth;       // 要沉多深(世界公尺)
        public float sunk;        // 已經沉了多少
        public bool sinking;
        public bool gone;
    }
    readonly List<Branch> branchList = new List<Branch>();
    readonly Collider[] overlap = new Collider[32];

    bool saidEnter, saidBranch, saidLeave;
    readonly Queue<string> lineQueue = new Queue<string>();
    readonly List<GuideScript> created = new List<GuideScript>();

    bool stickTurnWasEnabled;
    bool[] hideObjectsWereActive, hiddenPanelsWereActive;
    RectTransform[] hiddenPanels;
    bool mainGuideSaved, mainGuideWasEnabled, mainGuideWasRunning, mainGuideWasCompleting;
    int mainGuideStep = -1;
    Coroutine respawnRoutine, hapticRoutine;

    static readonly FieldInfo SubtitlePanelField =
        typeof(GuideSubtitle).GetField("panelRoot", BindingFlags.Instance | BindingFlags.NonPublic);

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
        if (locomotion == null) locomotion = FindFirstObjectByType<LizardLocomotion>();
        if (player == null && locomotion != null) player = locomotion.transform;
        if (player != null)
        {
            controller = player.GetComponent<CharacterController>();
            if (stickTurn == null) stickTurn = player.GetComponent<DebugStickTurn>();
        }
        if (tongue == null) tongue = FindFirstObjectByType<TongueTrigger>();
        vitality = maxVitality;
    }

    void OnEnable()
    {
        GuideEvents.Raised += OnGuideEvent;
        if (deathGuide != null) deathGuide.onFinished.AddListener(OnDeathGuideFinished);
    }

    void OnDisable()
    {
        GuideEvents.Raised -= OnGuideEvent;
        if (deathGuide != null) deathGuide.onFinished.RemoveListener(OnDeathGuideFinished);
        StopHaptic();
    }

    void OnDestroy()
    {
        foreach (var s in created) if (s != null) Destroy(s);
    }

    void Start()
    {
        if (player == null) Debug.LogError("[Swamp] 找不到 Player(LizardLocomotion),沼澤活力不會運作。", this);
        if (font != null) font.TryAddCharacters(enterLine + branchLine + leaveLine, out _);
        BuildGrid();
        SetupBranches();
        var rig = GuideRigUtil.FindRig();
        leftHand = GuideRigUtil.ResolveHand(null, rig, true);
        rightHand = GuideRigUtil.ResolveHand(null, rig, false);
    }

    // ---------- 泥巴表面高度格子 ----------

    void BuildGrid()
    {
        var verts = new List<Vector3>();
        var tris = new List<int[]>();
        var bounds = new Bounds();
        bool any = false;
        if (swampMeshes != null)
            foreach (var mf in swampMeshes)
            {
                if (mf == null || mf.sharedMesh == null) continue;
                var mesh = mf.sharedMesh;
                if (!mesh.isReadable) { Debug.LogError($"[Swamp] {mf.name} 的模型沒有開 Read/Write,無法判斷沼澤範圍。", this); continue; }
                var m = mf.transform.localToWorldMatrix;
                int baseIndex = verts.Count;
                foreach (var v in mesh.vertices)
                {
                    var w = m.MultiplyPoint3x4(v);
                    verts.Add(w);
                    if (!any) { bounds = new Bounds(w, Vector3.zero); any = true; }
                    else bounds.Encapsulate(w);
                }
                var t = mesh.triangles;
                var shifted = new int[t.Length];
                for (int i = 0; i < t.Length; i++) shifted[i] = t[i] + baseIndex;
                tris.Add(shifted);
            }
        if (!any) { Debug.LogError("[Swamp] 沒有可用的沼澤模型(Swamp Meshes)。", this); return; }

        gridMin = new Vector2(bounds.min.x, bounds.min.z);
        nx = Mathf.Max(1, Mathf.CeilToInt(bounds.size.x / gridCell) + 1);
        nz = Mathf.Max(1, Mathf.CeilToInt(bounds.size.z / gridCell) + 1);
        heights = new float[nx * nz];
        for (int i = 0; i < heights.Length; i++) heights[i] = float.NegativeInfinity;

        // 頂點:三角形很小(比格子小),先把每個頂點放進它的格子
        foreach (var v in verts) Splat(v.x, v.z, v.y);

        // 三角形:比格子大的三角形,把蓋到的格子中心都填上
        foreach (var t in tris)
            for (int i = 0; i + 2 < t.Length; i += 3)
                RasterTriangle(verts[t[i]], verts[t[i + 1]], verts[t[i + 2]]);

        // 補洞:空格子有兩個以上的上下左右鄰居有值 → 用鄰居的最高值
        var copy = (float[])heights.Clone();
        for (int z = 0; z < nz; z++)
            for (int x = 0; x < nx; x++)
            {
                int i = z * nx + x;
                if (!float.IsNegativeInfinity(copy[i])) continue;
                int n = 0; float best = float.NegativeInfinity;
                if (x > 0 && !float.IsNegativeInfinity(copy[i - 1])) { n++; best = Mathf.Max(best, copy[i - 1]); }
                if (x < nx - 1 && !float.IsNegativeInfinity(copy[i + 1])) { n++; best = Mathf.Max(best, copy[i + 1]); }
                if (z > 0 && !float.IsNegativeInfinity(copy[i - nx])) { n++; best = Mathf.Max(best, copy[i - nx]); }
                if (z < nz - 1 && !float.IsNegativeInfinity(copy[i + nx])) { n++; best = Mathf.Max(best, copy[i + nx]); }
                if (n >= 2) heights[i] = best;
            }

        int filled = 0;
        foreach (var h in heights) if (!float.IsNegativeInfinity(h)) filled++;
        gridReady = true;
        Log($"沼澤範圍:{nx}×{nz} 格(每格 {gridCell:F2}m),有泥巴的 {filled} 格,範圍 {bounds.min:F2}~{bounds.max:F2}");
    }

    void Splat(float x, float z, float y)
    {
        int ix = Mathf.FloorToInt((x - gridMin.x) / gridCell);
        int iz = Mathf.FloorToInt((z - gridMin.y) / gridCell);
        if (ix < 0 || iz < 0 || ix >= nx || iz >= nz) return;
        int i = iz * nx + ix;
        if (y > heights[i]) heights[i] = y;
    }

    void RasterTriangle(Vector3 a, Vector3 b, Vector3 c)
    {
        float minX = Mathf.Min(a.x, Mathf.Min(b.x, c.x)), maxX = Mathf.Max(a.x, Mathf.Max(b.x, c.x));
        float minZ = Mathf.Min(a.z, Mathf.Min(b.z, c.z)), maxZ = Mathf.Max(a.z, Mathf.Max(b.z, c.z));
        int x0 = Mathf.CeilToInt((minX - gridMin.x) / gridCell - 0.5f), x1 = Mathf.FloorToInt((maxX - gridMin.x) / gridCell - 0.5f);
        int z0 = Mathf.CeilToInt((minZ - gridMin.y) / gridCell - 0.5f), z1 = Mathf.FloorToInt((maxZ - gridMin.y) / gridCell - 0.5f);
        if (x1 < x0 || z1 < z0) return;
        float d = (b.z - c.z) * (a.x - c.x) + (c.x - b.x) * (a.z - c.z);
        if (Mathf.Abs(d) < 1e-12f) return;
        for (int iz = Mathf.Max(0, z0); iz <= Mathf.Min(nz - 1, z1); iz++)
            for (int ix = Mathf.Max(0, x0); ix <= Mathf.Min(nx - 1, x1); ix++)
            {
                float px = gridMin.x + (ix + 0.5f) * gridCell, pz = gridMin.y + (iz + 0.5f) * gridCell;
                float w1 = ((b.z - c.z) * (px - c.x) + (c.x - b.x) * (pz - c.z)) / d;
                float w2 = ((c.z - a.z) * (px - c.x) + (a.x - c.x) * (pz - c.z)) / d;
                float w3 = 1f - w1 - w2;
                if (w1 < 0f || w2 < 0f || w3 < 0f) continue;
                float y = w1 * a.y + w2 * b.y + w3 * c.y;
                int i = iz * nx + ix;
                if (y > heights[i]) heights[i] = y;
            }
    }

    // 這個水平位置的泥巴表面高度;不在沼澤上 = false
    public bool SurfaceAt(Vector3 p, out float y)
    {
        y = 0f;
        if (!gridReady) return false;
        int ix = Mathf.FloorToInt((p.x - gridMin.x) / gridCell);
        int iz = Mathf.FloorToInt((p.z - gridMin.y) / gridCell);
        if (ix < 0 || iz < 0 || ix >= nx || iz >= nz) return false;
        y = heights[iz * nx + ix];
        return !float.IsNegativeInfinity(y);
    }

    bool InRegionXZ(Vector3 p)
    {
        if (!gridReady) return false;
        return p.x >= gridMin.x - regionMargin && p.z >= gridMin.y - regionMargin
            && p.x <= gridMin.x + nx * gridCell + regionMargin && p.z <= gridMin.y + nz * gridCell + regionMargin;
    }

    // ---------- 樹枝 ----------

    void SetupBranches()
    {
        branchList.Clear();
        if (branches == null) return;
        foreach (var c in branches)
        {
            if (c == null) continue;
            // 會移動的碰撞要有 kinematic Rigidbody,物理才不用每幀重建
            var rb = c.GetComponent<Rigidbody>();
            if (rb == null) { rb = c.gameObject.AddComponent<Rigidbody>(); rb.isKinematic = true; rb.useGravity = false; }
            var b = c.bounds;
            float surface = SurfaceAt(b.center, out float s) ? s : SwampTopNear(b);
            float depth = Mathf.Max(0.05f, b.max.y - surface + sinkExtra);
            branchList.Add(new Branch { col = c, tr = c.transform, startPos = c.transform.position, depth = depth });
            Log($"樹枝 {c.name}:頂端 {b.max.y:F2},泥巴表面 {surface:F2},要沉 {depth:F2}m");
        }
    }

    // 樹枝中心正下方沒有泥巴時:找樹枝範圍內最高的泥巴
    float SwampTopNear(Bounds b)
    {
        float best = float.NegativeInfinity;
        for (float x = b.min.x; x <= b.max.x; x += gridCell)
            for (float z = b.min.z; z <= b.max.z; z += gridCell)
                if (SurfaceAt(new Vector3(x, 0f, z), out float y)) best = Mathf.Max(best, y);
        return float.IsNegativeInfinity(best) ? b.min.y : best;
    }

    // 玩家正在碰的樹枝(身體或手)。沒有 = null
    Branch TouchingBranch(float scale)
    {
        if (controller == null) return null;
        Vector3 center = controller.bounds.center;
        float bodyR = controller.radius * Mathf.Abs(player.lossyScale.x) + branchTouchMeters * scale;
        var hit = FindBranch(center, bodyR);
        if (hit != null) return hit;
        if (locomotion != null && locomotion.IsClimbing)
        {
            float handR = handTouchMeters * scale;
            if (leftHand != null && (hit = FindBranch(leftHand.position, handR)) != null) return hit;
            if (rightHand != null && (hit = FindBranch(rightHand.position, handR)) != null) return hit;
        }
        return null;
    }

    Branch FindBranch(Vector3 pos, float radius)
    {
        int n = Physics.OverlapSphereNonAlloc(pos, radius, overlap, ~0, QueryTriggerInteraction.Ignore);
        for (int i = 0; i < n; i++)
            foreach (var b in branchList)
                if (!b.gone && overlap[i] == b.col) return b;
        return null;
    }

    void TickBranches(float dt, Branch climbed)
    {
        foreach (var b in branchList)
        {
            if (!b.sinking || b.gone) continue;
            float step = Mathf.Min(b.depth - b.sunk, b.depth / sinkSeconds * dt);
            b.sunk += step;
            b.tr.position = b.startPos + Vector3.down * b.sunk;
            // 攀爬中:玩家跟著往下(手抓的點也一起往下,才不會被當成手離開樹枝)
            if (carryClimber && b == climbed && locomotion != null && locomotion.IsClimbing && controller != null && controller.enabled)
                controller.Move(Vector3.down * step);
            if (b.sunk >= b.depth - 1e-5f)
            {
                b.gone = true;
                b.tr.gameObject.SetActive(false);
                Log($"樹枝 {b.tr.name} 沉到底,消失");
            }
        }
    }

    void ResetBranches()
    {
        foreach (var b in branchList)
        {
            b.sinking = false;
            b.gone = false;
            b.sunk = 0f;
            b.tr.position = b.startPos;
            b.tr.gameObject.SetActive(true);
        }
        Physics.SyncTransforms();
    }

    // ---------- 每幀 ----------

    void Update()
    {
        if (lineQueue.Count > 0 && lineRunner != null && !lineRunner.IsRunning) PlayLine(lineQueue.Dequeue());

        if (player == null || !gridReady) return;

        if (state == State.Dead)
        {
            // 暫停選單「重新開始此關」把移動打開並傳走:當作外部重來
            if (locomotion != null && locomotion.enabled) ExternalRestart();
            else if (tongue != null) tongue.SetOverride(this, 0f, false);
            return;
        }
        if (state != State.Active) { InSwamp = OnBranch = Draining = false; return; }

        float dt = Time.deltaTime;
        float scale = RigScale();
        Vector3 feet = player.position;

        InRegion = InRegionXZ(feet);
        bool inSwamp = false;
        if (SurfaceAt(feet, out float surface))
            inSwamp = feet.y <= surface + surfaceTolerance * scale && feet.y >= surface - maxBelowSurface;

        Branch touching = InRegion ? TouchingBranch(scale) : null;
        bool climbing = locomotion != null && locomotion.IsClimbing;
        // 爬上樹枝 = 碰著樹枝,而且在攀爬,或腳已經離開泥巴(站在樹枝上)
        Branch climbed = touching != null && (climbing || !inSwamp) ? touching : null;
        if (climbed != null) inSwamp = false;

        InSwamp = inSwamp;
        OnBranch = climbed != null;

        if (climbed != null && !climbed.sinking)
        {
            climbed.sinking = true;
            Log($"爬上樹枝 {climbed.tr.name},開始下沉({sinkSeconds:F0} 秒沉到底)");
            if (!saidBranch)
            {
                saidBranch = true;
                Raise(branchEvent);
                Say(branchLine, "第一次爬上樹");
            }
        }
        TickBranches(dt, climbed);

        if (inSwamp)
        {
            if (!saidEnter)
            {
                saidEnter = true;
                Raise(enteredEvent);
                Say(enterLine, "第一次陷入沼澤");
            }
            swampTime += dt;
            Draining = swampTime >= graceSeconds;
            if (Draining) vitality -= maxVitality / drainSeconds * dt;
        }
        else
        {
            swampTime = 0f;
            Draining = false;
            vitality += recoverPerSecond * dt;
        }
        vitality = Mathf.Clamp(vitality, 0f, maxVitality);

        if (saidBranch && !saidLeave && !InRegion)
        {
            saidLeave = true;
            Raise(leftEvent);
            Say(leaveLine, "爬過樹之後離開沼澤一帶");
        }

        // 活力低:每秒震一下
        if (Draining && Vitality01 <= hapticBelow)
        {
            hapticTimer += dt;
            if (hapticTimer >= 1f) { hapticTimer = 0f; Buzz(); }
        }
        else hapticTimer = 0f;

        if (vitality <= 0f) Die();
    }

    float RigScale()
    {
        var rig = GuideRigUtil.FindRig();
        return rig != null && rig.trackingSpace != null ? Mathf.Abs(rig.trackingSpace.lossyScale.x) : 1f;
    }

    // 任務結束時呼叫:不再掉活力、不再說話,面板收起來
    public void StopAll()
    {
        if (state == State.Dead || state == State.Respawning) return;
        state = State.Stopped;
        InSwamp = OnBranch = Draining = false;
        lineQueue.Clear();
        StopHaptic();
        Log("任務結束,沼澤活力停止");
    }

    // ---------- 台詞 ----------

    void Raise(string e)
    {
        if (string.IsNullOrEmpty(e)) return;
        Log($"發出引導事件 {e}");
        GuideEvents.Raise(e);
    }

    void Say(string line, string why)
    {
        if (string.IsNullOrWhiteSpace(line)) return;
        Log($"{why}:{line}");
        lineQueue.Enqueue(line);
        if (lineRunner != null && !lineRunner.IsRunning) PlayLine(lineQueue.Dequeue());
    }

    void PlayLine(string line)
    {
        if (lineRunner == null) return;
        var script = ScriptableObject.CreateInstance<GuideScript>();
        script.name = "沼澤台詞(執行時產生)";
        script.defaultSpeaker = "";
        script.steps.Add(new GuideStep { note = "沼澤台詞", line = line, allowContinue = false, autoAdvanceSeconds = lineSeconds });
        created.Add(script);
        lineRunner.script = script;
        lineRunner.startStepNumber = 1;
        lineRunner.Play();
    }

    // ---------- 死亡與重來(照 CaveColdController) ----------

    void Die()
    {
        state = State.Dead;
        vitality = 0f;
        StopHaptic();
        Log("活力歸 0,沼澤死亡");
        if (locomotion != null) locomotion.enabled = false;
        if (stickTurn != null) { stickTurnWasEnabled = stickTurn.enabled; stickTurn.enabled = false; }
        if (tongue != null) { tongue.DropCaught(); tongue.SetOverride(this, 0f, false); }
        if (lineRunner != null && lineRunner.IsRunning) lineRunner.Stop();
        lineQueue.Clear();
        HideMainGuide();
        if (deathEffect != null) deathEffect.Show();
        if (deathGuide != null) deathGuide.Play();
    }

    void OnGuideEvent(string e)
    {
        if (state == State.Dead && deathGuide == null && e == retryEvent) Respawn();
    }

    void OnDeathGuideFinished()
    {
        if (state == State.Dead) Respawn();
    }

    public void Respawn()
    {
        if (state != State.Dead) return;
        if (deathGuide != null && deathGuide.IsRunning) deathGuide.Stop();
        state = State.Respawning;
        ClearDeathControls();
        ResetBranches();

        if (respawnPoint != null && player != null)
        {
            Vector3 p = respawnPoint.position + Vector3.up * respawnLift;
            Quaternion r = Quaternion.Euler(0f, respawnPoint.eulerAngles.y, 0f);
            if (controller != null) controller.enabled = false;
            player.SetPositionAndRotation(p, r);
            if (controller != null) controller.enabled = true;
            Physics.SyncTransforms();
        }
        if (locomotion != null) { locomotion.enabled = true; locomotion.ResetMotion(); }
        Log("重來:回到沼澤邊,活力回滿,樹枝回到原位");
        if (respawnRoutine != null) StopCoroutine(respawnRoutine);
        respawnRoutine = StartCoroutine(FinishRespawn());
    }

    IEnumerator FinishRespawn()
    {
        if (holdDarkSeconds > 0f) yield return new WaitForSeconds(holdDarkSeconds);
        float giveUpAt = Time.time + maxWaitHeadTrackedSeconds;
        while (!HeadTracked() && Time.time < giveUpAt) yield return null;
        if (locomotion != null && locomotion.enabled && HeadTracked()) locomotion.ResetView();
        if (deathEffect != null) deathEffect.Hide();
        RestoreMainGuide();
        respawnRoutine = null;
        state = State.Active;
    }

    static bool HeadTracked()
    {
        if (OVRManager.instance != null && !OVRManager.isHmdPresent) return false;
        var rig = GuideRigUtil.FindRig();
        var head = rig != null ? rig.centerEyeAnchor : null;
        return head != null && head.localPosition.y > 0.5f;
    }

    void ExternalRestart()
    {
        if (deathGuide != null && deathGuide.IsRunning) deathGuide.Stop();
        ClearDeathControls();
        ResetBranches();
        if (deathEffect != null) deathEffect.Hide();
        RestoreMainGuide();
        if (locomotion != null) locomotion.ResetMotion();
        state = State.Active;
        Log("死亡時被選單重來,活力回滿,樹枝回到原位");
    }

    void ClearDeathControls()
    {
        if (tongue != null) { tongue.DropCaught(); tongue.ReleaseOverride(this); }
        if (stickTurn != null) stickTurn.enabled = stickTurnWasEnabled;
        StopHaptic();
        vitality = maxVitality;
        swampTime = 0f;
    }

    void HideMainGuide()
    {
        mainGuideSaved = false;
        if (mainGuide != null)
        {
            mainGuideSaved = true;
            mainGuideWasEnabled = mainGuide.enabled;
            mainGuideWasRunning = mainGuide.IsRunning;
            mainGuideStep = mainGuide.StepIndex;
            mainGuideWasCompleting = mainGuide.IsShowingCompleteLine;
            mainGuide.enabled = false;
        }
        if (hideObjects != null)
        {
            hideObjectsWereActive = new bool[hideObjects.Length];
            for (int i = 0; i < hideObjects.Length; i++)
            {
                if (hideObjects[i] == null) continue;
                hideObjectsWereActive[i] = hideObjects[i].activeSelf;
                hideObjects[i].SetActive(false);
            }
        }
        if (hideSubtitles != null && SubtitlePanelField != null)
        {
            hiddenPanels = new RectTransform[hideSubtitles.Length];
            hiddenPanelsWereActive = new bool[hideSubtitles.Length];
            for (int i = 0; i < hideSubtitles.Length; i++)
            {
                var sub = hideSubtitles[i];
                if (sub == null) continue;
                var panel = SubtitlePanelField.GetValue(sub) as RectTransform;
                sub.enabled = false;
                if (panel == null) continue;
                hiddenPanels[i] = panel;
                hiddenPanelsWereActive[i] = panel.gameObject.activeSelf;
                panel.gameObject.SetActive(false);
            }
        }
    }

    void RestoreMainGuide()
    {
        if (hideObjects != null && hideObjectsWereActive != null)
            for (int i = 0; i < hideObjects.Length && i < hideObjectsWereActive.Length; i++)
                if (hideObjects[i] != null) hideObjects[i].SetActive(hideObjectsWereActive[i]);
        hideObjectsWereActive = null;

        if (hideSubtitles != null)
            for (int i = 0; i < hideSubtitles.Length; i++)
            {
                if (hideSubtitles[i] == null) continue;
                if (hiddenPanels != null && i < hiddenPanels.Length && hiddenPanels[i] != null)
                    hiddenPanels[i].gameObject.SetActive(hiddenPanelsWereActive[i]);
                hideSubtitles[i].enabled = true;
            }
        hiddenPanels = null;
        hiddenPanelsWereActive = null;

        if (mainGuideSaved && mainGuide != null)
        {
            mainGuideSaved = false;
            mainGuide.enabled = mainGuideWasEnabled;
            if (mainGuideWasEnabled && mainGuideWasRunning && !mainGuideWasCompleting && mainGuideStep >= 0)
                mainGuide.JumpTo(mainGuideStep);
        }
    }

    // ---------- 震動 ----------

    void Buzz()
    {
        StopHaptic();
        hapticRoutine = StartCoroutine(HapticPulse());
    }

    IEnumerator HapticPulse()
    {
        OVRInput.SetControllerVibration(1f, 0.6f, OVRInput.Controller.LTouch);
        yield return new WaitForSecondsRealtime(0.08f);
        OVRInput.SetControllerVibration(0f, 0f, OVRInput.Controller.LTouch);
        hapticRoutine = null;
    }

    void StopHaptic()
    {
        if (hapticRoutine != null) { StopCoroutine(hapticRoutine); hapticRoutine = null; }
        OVRInput.SetControllerVibration(0f, 0f, OVRInput.Controller.LTouch);
    }

    void Log(string msg)
    {
        if (logEvents) Debug.Log("[Swamp] " + msg, this);
    }

#if UNITY_EDITOR
    void OnDrawGizmosSelected()
    {
        if (respawnPoint != null)
        {
            Gizmos.color = Color.green;
            Gizmos.DrawWireSphere(respawnPoint.position, 0.1f);
        }
    }
#endif
}
