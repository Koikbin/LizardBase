using UnityEngine;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

// 舌頭拉動身體(類似立體機動裝置):吹龍負責伸出、抓住;食指扳機負責拉。
//
// 流程:
//   1. 吹龍 → 舌頭照常由 TongueTrigger 伸出。
//   2. 舌頭碰到有 TongueGrabSurface 的碰撞體(而且麥克風真的在吹)→ 舌尖黏在碰到的點,接手舌頭(SetOverride)。
//      2026-12-09:BLOW ON 時改成「同時按住左右扳機」才黏、按住累積到抓穩(Both Triggers To Stick);BLOW OFF 照舊。
//      之後不用對準(TonguePivot 每幀轉向抓點),只要一直吹。抓點上顯示進度圈,兩手把輕微震動。
//      吹氣中斷 ≤ 容許中斷秒數:進度暫停不歸零;超過:放開、進度歸零。
//   3. 持續滿「抓穩秒數」→ 抓穩:「喀」音效、兩手把明顯震一下。舌頭固定,停止吹氣也不縮回;爬行暫停(掛在舌頭上)。
//   4'. 用手(手部追蹤,HandInput.UsingHands):雙手同時往後拉 → 身體沿舌頭往抓點移動,速度跟拉的速度成正比(有上限、平滑),
//       手停就停、仍然黏著;Hand Idle Release Seconds 秒沒拉 → 放開。爬行暫停中(ExternalPause),所以不會觸發跳躍、爬行。
//       2026-12-12:Hand Pull To End 打勾(預設)= 拉一下就一路拉到抓點(像扳機的 Pull To End On Press),不會停在半空中。
//   4. 按住左或右食指扳機 → 身體沿舌頭往抓點移動(CharacterController.Move,會被牆擋住);放開 → 停在原地,仍然抓著。
//      Pull To End On Press 打勾(預設):按一下扳機就一路拉到抓點,中途放開扳機也不會停(撞牆卡住照樣放開)。
//   5. 到達抓點附近 / 抓穩後連續「自動放開秒數」沒按扳機 / 按著扳機但卡住 → 舌頭放開並收回,恢復爬行。
//      到達抓點,或拉動距離達「完成門檻」→ 發出 AI 引導事件 tongue_pulled。被別人搶走舌頭、死亡、凍結 → 中止,不發事件。
//
// 舌頭擁有權:沿用 TongueTrigger 的 SetOverride / ReleaseOverride。SetOverride 不檢查目前擁有者(最後呼叫的贏),
//   所以每幀先 ReleaseOverride(this) 再看 IsOverridden:還是 true = 別人(噴螞蟻 AntLauncher、地洞失溫死亡)拿走了 → 中止。
// 暫停爬行:LizardLocomotion.ExternalPause(不用 enabled = false:重新啟用 0.5 秒後會自動重設視角)。
// 不轉視角、不搖鏡頭:只移動 Player(CharacterController),只轉 TonguePivot(舌頭)。
//
// 單位:標「真實」的距離、速度都會乘上玩家縮放(TonguePivot 的 lossyScale,含膨脹)。
// Editor 沒頭盔:空白鍵 = 吹(DebugInput),按住 G = 扳機。
[DefaultExecutionOrder(-10)]   // 比 TongueTrigger 早:這一幀接手舌頭,TongueTrigger 同一幀就用覆寫長度、不會再去黏螞蟻
public class TonguePull : MonoBehaviour
{
    [Header("參考(留空會自動找)")]
    public TongueTrigger tongue;
    public LizardLocomotion locomotion;
    public CharacterController controller;
    [Tooltip("麥克風吹龍偵測。留空 = 用 TongueTrigger 的 Mic Input,再沒有就搜尋場景")]
    public BlowMicDetector mic;
    [Tooltip("膨脹校準時右扳機是確認鍵,校準期間扳機不算拉")]
    public ExpansionInput expansion;
    [Tooltip("拉動時開暗角(forceOn)")]
    public LateralTunnel tunnel;

    [Header("偵測")]
    [Tooltip("沿舌頭打 SphereCast 的半徑(公尺,真實)")]
    public float probeRadius = 0.02f;
    [Tooltip("偵測哪些圖層。預設 = 全部,但不含 Ignore Raycast(玩家在這層)")]
    public LayerMask grabMask = ~(1 << 2);
    [Tooltip("勾選 = 任何碰撞體都能抓(測試用)。不勾 = 只有掛 TongueGrabSurface 的物件")]
    public bool grabAnyCollider = false;
    [Tooltip("舌頭至少伸出這麼多(0~1)才開始偵測")]
    public float minExtension = 0.03f;
    [Tooltip("舌尖碰到表面後,再往後檢查這麼遠(公尺,真實)有沒有能吃的東西(螞蟻等);有就不黏、讓舌頭穿過去吃")]
    public float edibleCheckBeyond = 0.3f;

    [Header("抓住 → 抓穩")]
    [Tooltip("持續吹多久才抓穩(秒)")]
    public float holdSeconds = 2f;
    [Tooltip("右手食指扳機也算吹氣(黏住、累積進度都算)。右扳機還能伸舌頭的期間打開;完成品拿掉扳機伸舌頭時關掉。\n" +
             "打開時,抓穩後要先放開扳機、再按住才會開始拉(不然一路按著,抓穩瞬間就被拉走)")]
    public bool triggerCountsAsBlow = true;
    [Tooltip("BLOW ON(吹龍伸舌頭)時:舌尖碰到表面要同時按住左右兩個扳機才會黏住,而且要一直按住到抓穩;只吹氣(吃東西)不會黏。\n" +
             "BLOW OFF(右扳機伸舌頭)不受影響,照上面的 Trigger Counts As Blow")]
    public bool bothTriggersToStick = true;
    [Tooltip("吹氣中斷不超過這麼久(秒),進度暫停不歸零;超過就放開")]
    public float dropoutTolerance = 0.3f;

    [Header("拉動")]
    [Tooltip("拉動速度(公尺/秒,真實;玩家縮放 0.25 時 = 世界 0.5 m/s,舌頭全長約 2 秒)")]
    public float pullSpeed = 2f;
    [Tooltip("開始拉時從 0 加速到全速的時間(秒)")]
    public float accelSeconds = 0.12f;
    [Tooltip("放開扳機時從全速減到 0 的時間(秒)")]
    public float decelSeconds = 0.12f;
    [Tooltip("扳機按超過這個值(0~1)才算按住")]
    public float triggerThreshold = 0.5f;
    [Tooltip("打勾 = 按一下扳機就一路拉到抓點,中途不能停。不勾 = 按住才拉、放開就停")]
    public bool pullToEndOnPress = true;
    [Tooltip("嘴巴離抓點、或抓點離身體(碰撞膠囊表面)這麼近(公尺,真實)= 到達;已經在這個範圍內的點不會黏住")]
    public float arriveDistance = 0.15f;

    [Header("用手拉動(手部追蹤):黏穩後雙手同時往後拉")]
    [Tooltip("兩手往後速度(比較慢的那隻,真實公尺/秒)超過這個值才算在拉")]
    public float handPullMinSpeed = 0.15f;
    [Tooltip("身體速度 = 往後拉的速度 × 這個倍數(真實公尺/秒)")]
    public float handPullGain = 2.5f;
    [Tooltip("身體速度上限(真實公尺/秒)")]
    public float handPullMaxSpeed = 4.5f;
    [Tooltip("速度平滑時間(秒):越大越滑順、反應越慢")]
    public float handPullSmoothing = 0.1f;
    [Tooltip("打勾 = 雙手往後拉一下就一路拉到抓點,中途手停也不會停在半空中(撞牆卡住照樣放開)。" +
             "不勾 = 舊的行為:手停身體就停、仍然黏著")]
    public bool handPullToEnd = true;
    [Tooltip("Hand Pull To End:一路拉到抓點的速度(真實公尺/秒)。拉的當下手更快就照手的速度(不超過 Hand Pull Max Speed)")]
    public float handPullToEndSpeed = 4.5f;
    [Tooltip("一路拉到底(用手 Hand Pull To End、扳機 Pull To End On Press)時被擋住:打勾 = 不足的距離直接沿舌頭補上,強制拉到抓點" +
             "(往下的部分不補,不會被拉進地面);不勾 = 舊的行為,被擋住 Stuck Seconds 秒就放開")]
    public bool forcePullThrough = true;
    bool wasForcing;

    [Header("拉到牆面:接成爬牆")]
    [Tooltip("打勾 = 到達抓點或卡住而放開時,身體旁邊有 Climbable 牆面就掛在牆上(不往下掉),手碰到牆就接成爬牆。不勾 = 舊的行為:放開就恢復重力")]
    public bool holdWallOnRelease = true;
    [Tooltip("身體(碰撞膠囊)表面離 Climbable 牆面多近(公尺,真實)算在牆邊")]
    public float holdWallReach = 0.2f;

    [Header("自動放開")]
    [Tooltip("抓穩後連續這麼久(秒)沒按扳機 → 放開")]
    public float idleReleaseSeconds = 5f;
    [Tooltip("用手時:抓穩後連續這麼久(秒)沒有雙手往後拉 → 放開(第一次玩的人需要時間反應)")]
    public float handIdleReleaseSeconds = 8f;
    [Tooltip("按著扳機,但這麼久(秒)內幾乎沒前進 → 判定卡牆,放開")]
    public float stuckSeconds = 1.5f;
    [Tooltip("「幾乎沒前進」的門檻:這段時間內離抓點縮短不到這個距離(公尺,真實)")]
    public float stuckDistance = 0.05f;

    [Header("AI 引導事件")]
    public string pulledEvent = "tongue_pulled";
    [Tooltip("自動放開、卡牆放開時,累計拉動至少這麼遠(公尺,真實)才發事件。到達抓點一律發")]
    public float minPullDistance = 0.3f;

    [Header("收回")]
    [Tooltip("放開後舌頭收回到 0 的時間(秒)。收完要等兩隻扳機都放開才把舌頭交還 TongueTrigger")]
    public float retractSeconds = 0.15f;

    [Header("震動")]
    [Tooltip("抓住中(累積進度時)的輕微震動強度 0~1")]
    [Range(0f, 1f)] public float holdHapticAmplitude = 0.15f;
    [Range(0f, 1f)] public float holdHapticFrequency = 0.3f;
    [Tooltip("抓穩那一下的震動強度 0~1")]
    [Range(0f, 1f)] public float lockHapticAmplitude = 1f;
    [Range(0f, 1f)] public float lockHapticFrequency = 0.8f;
    public float lockHapticSeconds = 0.15f;

    [Header("音效(空的就不播)")]
    public AudioClip lockSound;
    [Range(0f, 1f)] public float lockVolume = 1f;

    [Header("用手(手部追蹤)時:沒有手把震動,改用音效與圓圈閃光")]
    [Tooltip("用手時 Lock Sound 是空的 → 用程式產生的「喀」一聲(專案裡沒有音效檔)")]
    public bool generateLockClickForHands = true;
    [Range(0f, 1f)] public float handLockClickVolume = 0.8f;
    [Tooltip("用手時抓穩那一下圓圈閃光的秒數(手把模式用下面的 Ring Flash Seconds)")]
    public float handLockFlashSeconds = 0.6f;

    [Header("進度圈")]
    [Tooltip("LineRenderer 用的材質(支援頂點顏色的透明材質)。留空用 Sprites/Default")]
    public Material ringMaterial;
    [Tooltip("看起來的大小(視角,度)")]
    public float ringAngularSize = 3f;
    [Tooltip("線寬 / 半徑")]
    public float ringWidthRatio = 0.18f;
    [Tooltip("往鏡頭方向挪一點(公尺,真實),避免被地面吃掉")]
    public float ringTowardCamera = 0.01f;
    public Color ringBaseColor = new Color(1f, 1f, 1f, 0.25f);
    public Color ringFillColor = new Color(1f, 1f, 1f, 0.95f);
    public Color ringFlashColor = new Color(1f, 1f, 0.6f, 1f);
    public float ringFlashSeconds = 0.25f;

    [Header("除錯")]
    public bool logEvents = true;

    public enum State { Idle, Holding, Locked, Retracting, WaitTriggerUp }
    public State CurrentState => state;
    public float HoldProgress01 => holdSeconds > 0f ? Mathf.Clamp01(holdProgress / holdSeconds) : 1f;
    /// 舌尖黏住的點(Holding / Locked 才有意義)
    public Vector3 AnchorPoint => anchor;
    /// 抓穩後多久沒拉了(秒);沒抓穩 = 0
    public float LockedIdleSeconds => state == State.Locked ? Time.time - lastTriggerTime : 0f;
    /// 抓穩後正在被拉過去
    public bool IsPulling => state == State.Locked && speed > 0.0001f;
    /// 玩家縮放(舌頭樞紐的縮放)
    public float PlayerSizeScale => SizeScale;

    State state = State.Idle;
    Transform pivot;
    Quaternion pivotRestRotation;
    bool pivotAimed;
    Vector3 anchor;
    Collider anchorCollider;
    float holdProgress;
    float lastBlowTime;
    float lockTime;
    float lastTriggerTime;
    float speed;            // 目前速度(世界 m/s)
    float pulledDistance;   // 累計移動(世界 m)
    float stuckRefDistance = -1f;
    float stuckRefTime;
    float retractLength;    // 收回中的舌頭長度(TonguePivot 本地單位)
    bool pausedLocomotion;
    bool tunnelForced;
    bool tunnelWasForced;
    float lockHapticUntil = -1f;
    bool pullArmed;         // 抓穩後扳機放開過一次了(才能開始拉)
    bool pullCommitted;     // Pull To End On Press:已經按下扳機,一路拉到底
    bool wasHandPulling;    // 用手:上一幀是否在雙手往後拉(只用來印 log)
    bool hapticOn;
    TonguePullRing ring;
    AudioSource audioSource;
    float nextSearch;
    readonly RaycastHit[] hits = new RaycastHit[16];

    float SizeScale => pivot != null ? Mathf.Max(0.0001f, pivot.lossyScale.z) : 1f;
    Vector3 Mouth => pivot.position;

    void Start()
    {
        FindRefs(true);
        Material mat = ringMaterial;
        if (mat == null)
        {
            var sh = Shader.Find("Sprites/Default");
            if (sh != null) mat = new Material(sh);
        }
        ring = TonguePullRing.Create(mat);
        audioSource = gameObject.AddComponent<AudioSource>();
        audioSource.playOnAwake = false;
        audioSource.spatialBlend = 0f;
    }

    void FindRefs(bool logMissing)
    {
        if (tongue == null) tongue = FindFirstObjectByType<TongueTrigger>();
        if (locomotion == null) locomotion = FindFirstObjectByType<LizardLocomotion>();
        if (controller == null && locomotion != null) controller = locomotion.GetComponent<CharacterController>();
        if (mic == null && tongue != null) mic = tongue.micInput;
        if (mic == null) mic = FindFirstObjectByType<BlowMicDetector>();
        if (expansion == null && tongue != null) expansion = tongue.expansion;
        if (tunnel == null) tunnel = FindFirstObjectByType<LateralTunnel>();
        if (tongue != null && pivot == null) pivot = tongue.transform;
        if (logMissing && (tongue == null || locomotion == null || controller == null))
            Debug.LogError($"[TonguePull] 缺少 {(tongue == null ? "TongueTrigger " : "")}{(locomotion == null ? "LizardLocomotion " : "")}{(controller == null ? "CharacterController" : "")},舌頭拉動不會運作。", this);
    }

    void OnDisable()
    {
        if (state != State.Idle)
        {
            if (tongue != null) tongue.ReleaseOverride(this);
            EndPullSideEffects();
            RestorePivot();
            if (ring != null) ring.Hide();
            state = State.Idle;
        }
        StopHaptics();
    }

    void OnDestroy()
    {
        if (ring != null) Destroy(ring.gameObject);
    }

    // ---------- 每幀 ----------

    [Tooltip("這些關卡(MissionHub 關卡 id)進行中不能用舌頭黏住拉動。usb = 天敵關")]
    public string[] disabledDuringLevels = { "usb" };

    bool DisabledThisLevel()
    {
        string cur = MissionHub.CurrentLevel;
        if (string.IsNullOrEmpty(cur) || disabledDuringLevels == null) return false;
        foreach (var id in disabledDuringLevels) if (!string.IsNullOrEmpty(id) && id.Trim() == cur) return true;
        return false;
    }

    void Update()
    {
        if (tongue == null || locomotion == null || controller == null)
        {
            if (Time.unscaledTime >= nextSearch) { nextSearch = Time.unscaledTime + 1f; FindRefs(false); }
            return;
        }
        float dt = Time.deltaTime;
        if (dt <= 0f) return;   // 暫停選單(timeScale 0)

        if (mic == null && Time.unscaledTime >= nextSearch)
        {
            nextSearch = Time.unscaledTime + 1f;
            mic = tongue.micInput != null ? tongue.micInput : FindFirstObjectByType<BlowMicDetector>();
        }

        // 這幾關不能用舌頭黏住拉動(2026-12-21:天敵關 usb 先拿掉)
        if (DisabledThisLevel())
        {
            if (state != State.Idle) Abort("這一關不能用舌頭拉動");
            UpdateHaptics();
            return;
        }

        if (state != State.Idle)
        {
            // 別人拿走舌頭(噴模式、死亡)→ 中止
            tongue.ReleaseOverride(this);
            if (tongue.IsOverridden) { Abort("舌頭被其他系統接手"); return; }
            // 被凍結(地洞失溫死亡、StageManager 遊戲結束)→ 中止
            if (!locomotion.enabled || !controller.enabled) { Abort("移動被其他系統停用"); return; }
            if (locomotion.MoveBlockedBy != null) { Abort("不能移動:" + locomotion.MoveBlockedBy); return; }
        }

        switch (state)
        {
            case State.Idle: TickIdle(); break;
            case State.Holding: TickHolding(dt); break;
            case State.Locked: TickLocked(dt); break;
            case State.Retracting: TickRetracting(dt); break;
            case State.WaitTriggerUp: TickWaitTriggerUp(); break;
        }

        UpdateHaptics();
    }

    void LateUpdate()
    {
        // 舌頭指向抓點(頭轉了也一樣)。TongueTrigger 只改 Tongue/Tip 的本地 Z,不碰 TonguePivot 的旋轉
        if (pivot == null) return;
        if (state == State.Holding || state == State.Locked || state == State.Retracting)
        {
            Vector3 d = anchor - Mouth;
            if (d.sqrMagnitude > 1e-8f)
            {
                Transform head = pivot.parent;
                pivot.rotation = Quaternion.LookRotation(d, head != null ? head.up : Vector3.up);
                pivotAimed = true;
            }
        }
    }

    // ---------- 待命:偵測舌頭碰到可抓的東西 ----------

    void TickIdle()
    {
        if (tongue.IsOverridden || tongue.Caught != null) return;
        if (!locomotion.enabled || !controller.enabled) return;
        if (locomotion.MoveBlockedBy != null) return;
        if (!StickHeld()) return;   // BLOW ON:要同時按住兩個扳機;BLOW OFF:照原本的吹氣/右扳機
        if (tongue.Extension < minExtension) return;

        float s = SizeScale;
        float len = tongue.CurrentLength * s;
        if (len <= 1e-4f) return;
        Vector3 origin = Mouth;
        Vector3 dir = pivot.forward;
        float radius = probeRadius * s;

        int count = Physics.SphereCastNonAlloc(origin, radius, dir, hits, len, grabMask, QueryTriggerInteraction.Ignore);
        float best = float.MaxValue;
        RaycastHit bestHit = default;
        bool found = false;
        for (int i = 0; i < count; i++)
        {
            var h = hits[i];
            if (h.collider == null || h.distance >= best) continue;
            if (h.collider.transform.IsChildOf(locomotion.transform)) continue;
            // 起點就在碰撞體裡面時 distance = 0、point = 零向量,不能用
            if (h.distance <= 0f && h.point == Vector3.zero) continue;
            best = h.distance;
            bestHit = h;
            found = true;
        }
        if (!found) return;
        // 最靠近嘴巴的那個碰撞體才算(被不可抓的東西擋住就不抓)
        if (!IsGrabbable(bestHit.collider, bestHit.point, bestHit.normal, dir)) return;

        Vector3 point = bestHit.point;
        float dist = Vector3.Distance(origin, point);
        if (IsArrived(point, dist)) return;   // 太近不抓(一抓就到達)
        if (dist > tongue.maxLength * s) return;

        // 嘴巴到抓點之間有能吃的東西 → 先讓 TongueTrigger 吃
        if (EdibleAlong(origin, point + dir * edibleCheckBeyond * s)) return;   // 碰地點後面一小段有螞蟻也算

        StartHolding(point, bestHit.collider);
    }

    bool IsGrabbable(Collider c, Vector3 point, Vector3 normal, Vector3 dir)
    {
        // 礦石等標記不能黏的、可以吃的東西:不黏(2026-12-22 地洞礦石被黏住)
        if (c.GetComponentInParent<TongueNoGrab>() != null || c.GetComponentInParent<TongueFood>() != null) return false;
        if (grabAnyCollider) return true;
        if (TongueGrabZone.OnTabletop(point, normal, dir, grabMask, locomotion.transform)) return false;   // 實驗室桌面不黏
        if (TongueGrabZone.AnyContains(c, point)) return true;   // 範圍標記(實驗室:桌椅牆面都能抓)
        var g = c.GetComponentInParent<TongueGrabSurface>();
        return g != null && g.grabbable;
    }

    bool EdibleAlong(Vector3 from, Vector3 to)
    {
        float step = Mathf.Max(0.005f, tongue.catchStep * SizeScale);
        float len = Vector3.Distance(from, to);
        int n = Mathf.Max(1, Mathf.CeilToInt(len / step));
        float reach = 2f * Mathf.Max(tongue.catchLength, tongue.catchWidth, tongue.catchHeight) * SizeScale;
        var seg = new Bounds(from, Vector3.zero);
        seg.Encapsulate(to);
        seg.Expand(reach);

        foreach (var a in AntWander.All)
            if (a != null && seg.Contains(a.transform.position) && NearLine(a, from, to, n)) return true;
        foreach (var f in TongueFood.All)
            if (f != null && seg.Intersects(f.WorldBounds()) && NearLine(f, from, to, n)) return true;
        return false;
    }

    bool NearLine(ITongueEdible e, Vector3 from, Vector3 to, int n)
    {
        if (!e.CanBeCaught) return false;
        for (int i = 0; i <= n; i++)
            if (e.CatchValue(tongue, Vector3.Lerp(from, to, (float)i / n)) < 1f) return true;
        return false;
    }

    // ---------- 抓住中 ----------

    void StartHolding(Vector3 point, Collider col)
    {
        anchor = point;
        anchorCollider = col;
        holdProgress = 0f;
        lastBlowTime = Time.time;
        pivotRestRotation = pivot.localRotation;
        pivotAimed = false;
        state = State.Holding;
        SetTongueLength(Vector3.Distance(Mouth, anchor));
        ShowRing();
        Log($"舌尖黏住 {Describe(col)},距離 {Vector3.Distance(Mouth, anchor) / SizeScale:F2} m(真實),開始累積");
    }

    void TickHolding(float dt)
    {
        float dist = Vector3.Distance(Mouth, anchor);
        if (dist > tongue.maxLength * SizeScale || anchorCollider == null || !anchorCollider.enabled)
        {
            Release(ReleaseReason.Failed, "離抓點太遠或抓點消失");
            return;
        }
        SetTongueLength(dist);

        if (StickHeld())
        {
            lastBlowTime = Time.time;
            holdProgress += dt;
            if (ring != null) ring.SetProgress(HoldProgress01);
            if (holdProgress >= holdSeconds) { Lock(); return; }
        }
        else if (Time.time - lastBlowTime > dropoutTolerance)
        {
            Release(ReleaseReason.Failed, $"黏住的輸入(吹氣/扳機)中斷超過 {dropoutTolerance:F2} 秒");
            return;
        }
        // 中斷容許期間:進度、圓環都停住
    }

    void Lock()
    {
        state = State.Locked;
        lockTime = Time.time;
        lastTriggerTime = Time.time;
        speed = 0f;
        pulledDistance = 0f;
        stuckRefDistance = -1f;
        bool hands = UsingHands();
        if (ring != null)
        {
            ring.flashSeconds = hands ? handLockFlashSeconds : ringFlashSeconds;
            ring.Flash();
        }
        if (lockSound != null) audioSource.PlayOneShot(lockSound, lockVolume);
        else if (hands && generateLockClickForHands) audioSource.PlayOneShot(LockClick(), handLockClickVolume);
        SetHaptics(lockHapticFrequency, lockHapticAmplitude);
        lockHapticUntil = Time.time + lockHapticSeconds;
        // 抓穩那一刻扳機還按著(用扳機伸舌頭、累積)→ 要先放開一次才開始拉
        pullArmed = !TriggerHeld();
        pullCommitted = false;
        wasForcing = false;
        // 抓穩後掛在舌頭上:爬行、重力暫停
        locomotion.ExternalPause = true;
        pausedLocomotion = true;
        Log("抓穩");
    }

    // ---------- 抓穩:扳機拉 ----------

    void TickLocked(float dt)
    {
        if (anchorCollider == null || !anchorCollider.enabled) { Release(ReleaseReason.Failed, "抓點消失"); return; }

        float s = SizeScale;
        bool hands = UsingHands();
        bool held;
        if (hands)
        {
            // 用手:雙手同時往後拉,身體速度跟拉的速度成正比(有上限、平滑);手停就停,仍然黏著
            float handSpeed = HandInput.Instance.PullSpeed;   // 兩手中比較慢的那隻,真實公尺/秒
            bool pulling = handSpeed > handPullMinSpeed;
            float handTarget = pulling ? Mathf.Min(handSpeed * handPullGain, handPullMaxSpeed) : 0f;
            // Hand Pull To End:拉一下就一路拉到抓點(手停也不停在半空中)
            if (handPullToEnd && pulling && !pullCommitted) { pullCommitted = true; Log($"雙手往後拉 {handSpeed:F2} m/s,一路拉到抓點"); }
            bool committed = handPullToEnd && pullCommitted;
            held = pulling || committed;
            float target = (committed ? Mathf.Max(handPullToEndSpeed, handTarget) : handTarget) * s;
            float k = handPullSmoothing > 0f ? 1f - Mathf.Exp(-dt / handPullSmoothing) : 1f;
            speed = Mathf.Lerp(speed, target, k);
            if (!held && speed < 0.01f * s) speed = 0f;
            if (pulling && !wasHandPulling && !committed) Log($"雙手往後拉 {handSpeed:F2} m/s");
            wasHandPulling = pulling;
        }
        else
        {
            held = TriggerHeld();
            if (!pullArmed)
            {
                if (!held) { pullArmed = true; Log("扳機放開過,可以開始拉"); }
                held = false;   // 還沒放開過:按著也不拉(自動放開的 5 秒照算)
            }
            if (pullToEndOnPress)
            {
                if (held && !pullCommitted) { pullCommitted = true; Log("按下扳機,一路拉到抓點"); }
                held |= pullCommitted;
            }

            float full = pullSpeed * s;
            float target = held ? full : 0f;
            float rampSeconds = target > speed ? accelSeconds : decelSeconds;
            speed = rampSeconds > 0f ? Mathf.MoveTowards(speed, target, full / rampSeconds * dt) : target;
        }
        if (held) lastTriggerTime = Time.time;

        Vector3 toAnchor = anchor - Mouth;
        float dist = toAnchor.magnitude;
        if (IsArrived(anchor, dist)) { Release(ReleaseReason.Arrived, "到達抓點"); return; }

        if (speed > 0f)
        {
            float step = Mathf.Min(speed * dt, dist - arriveDistance * s * 0.5f);
            Vector3 before = controller.transform.position;
            Vector3 dirToAnchor = toAnchor / dist;
            controller.Move(dirToAnchor * Mathf.Max(0f, step));
            // 一路拉到底時被擋住(身體膠囊擦到邊角;舌頭的線本身是通的):不足的距離直接沿舌頭補上。
            // 往下的部分不補,避免被拉進地面
            if (forcePullThrough && pullCommitted && step > 0f)
            {
                float lack = step - Vector3.Dot(controller.transform.position - before, dirToAnchor);
                Vector3 push = dirToAnchor * lack;
                if (push.y < 0f) push.y = 0f;
                // 推過去之後身體會埋進岩石/牆裡就不推(2026-12-18:地洞整片可抓後,常被推進岩石裡看到內部)
                if (lack > step * 0.3f && BodyFreeAt(controller.transform.position + push))
                {
                    controller.transform.position += push;
                    Physics.SyncTransforms();
                    if (!wasForcing) Log($"被擋住,強制沿舌頭拉過去(差 {lack / s:F3} m 真實)");
                    wasForcing = true;
                }
                else wasForcing = false;
            }
            pulledDistance += (controller.transform.position - before).magnitude;
            dist = Vector3.Distance(Mouth, anchor);
            if (IsArrived(anchor, dist)) { SetTongueLength(dist); Release(ReleaseReason.Arrived, "到達抓點"); return; }
        }
        SetTongueLength(dist);
        SetTunnel(speed > 0.0001f);

        // 卡牆:按著扳機,一段時間內離抓點幾乎沒縮短
        if (held)
        {
            if (stuckRefDistance < 0f) { stuckRefDistance = dist; stuckRefTime = Time.time; }
            else if (stuckRefDistance - dist >= stuckDistance * s) { stuckRefDistance = dist; stuckRefTime = Time.time; }
            else if (Time.time - stuckRefTime >= stuckSeconds) { Release(ReleaseReason.Stuck, $"卡住 {stuckSeconds:F1} 秒沒前進"); return; }
        }
        else stuckRefDistance = -1f;

        float idle = hands ? handIdleReleaseSeconds : idleReleaseSeconds;
        if (!held && Time.time - lastTriggerTime >= idle)
            Release(ReleaseReason.Idle, $"{idle:F1} 秒沒{(hands ? "雙手往後拉" : "按扳機")}");
    }

    // ---------- 放開 / 收回 ----------

    enum ReleaseReason { Failed, Arrived, Idle, Stuck }

    void Release(ReleaseReason reason, string why)
    {
        bool wasLocked = state == State.Locked;
        float pulledReal = pulledDistance / SizeScale;
        EndPullSideEffects();
        if (ring != null && state == State.Holding) ring.Hide();
        StopHaptics();
        retractLength = tongue.CurrentLength;
        tongue.SetOverride(this, retractLength, false);   // 這一幀也要接著握住,否則 TongueTrigger 會讀一幀吹氣輸入、舌頭閃一下
        state = State.Retracting;

        bool raise = wasLocked && (reason == ReleaseReason.Arrived ? pulledDistance > 0f : pulledReal >= minPullDistance);
        // 拉到可以爬的牆面:掛在牆上,手碰到牆接成爬牆(EndPullSideEffects 已經恢復爬行)
        // 抓點本身是 Climbable 牆面、而且到達 → 一定掛住(嘴巴到了,身體膠囊可能還差一點);其他情況看身體旁邊有沒有牆
        bool held = false;
        if (wasLocked && holdWallOnRelease && locomotion != null && (reason == ReleaseReason.Arrived || reason == ReleaseReason.Stuck))
        {
            if (reason == ReleaseReason.Arrived && anchorCollider != null && anchorCollider.CompareTag("Climbable"))
                held = locomotion.HoldOnWall(anchorCollider);
            else
                held = locomotion.TryHoldOnNearbyWall(holdWallReach);
        }
        // 一定印出來(不看 Log Events):查「拉上去之後掉下來」用
        Debug.Log($"[TonguePull] 放開:{why},拉了 {pulledReal:F2} m(真實){(raise ? $",發出 {pulledEvent}" : "")}" +
                  $"{(held ? ",掛在牆上等手接手" : (wasLocked && (reason == ReleaseReason.Arrived || reason == ReleaseReason.Stuck) ? ",旁邊沒有可以爬的牆,恢復重力" : ""))}" +
                  $" 抓點 {(anchorCollider != null ? (anchorCollider.transform.parent != null ? anchorCollider.transform.parent.name + "/" : "") + anchorCollider.name + "(" + anchorCollider.tag + ")" : "-")}", this);
        if (raise) GuideEvents.Raise(pulledEvent);
    }

    void TickRetracting(float dt)
    {
        float rate = tongue.maxLength / Mathf.Max(0.01f, retractSeconds);
        retractLength = Mathf.MoveTowards(retractLength, 0f, rate * dt);
        tongue.SetOverride(this, retractLength, false);
        if (retractLength <= 0f)
        {
            RestorePivot();
            state = State.WaitTriggerUp;
        }
    }

    // 收完後,扳機還按著就先不交還(否則 TongueTrigger 讀到右扳機,舌頭馬上又彈出去)
    void TickWaitTriggerUp()
    {
        if (TriggerHeld()) { tongue.SetOverride(this, 0f, false); return; }
        tongue.ReleaseOverride(this);
        state = State.Idle;
    }

    // 被別人拿走或凍結:不碰舌頭擁有權、不發事件,只清掉自己造成的狀態
    void Abort(string why)
    {
        Log($"中止:{why}");
        EndPullSideEffects();
        RestorePivot();
        if (ring != null) ring.Hide();
        StopHaptics();
        state = State.Idle;
    }

    void EndPullSideEffects()
    {
        if (pausedLocomotion && locomotion != null) locomotion.ExternalPause = false;
        pausedLocomotion = false;
        SetTunnel(false);
        speed = 0f;
    }

    void RestorePivot()
    {
        if (pivot != null && pivotAimed) pivot.localRotation = pivotRestRotation;
        pivotAimed = false;
    }

    // ---------- 小工具 ----------

    // 到達:嘴巴離抓點 ≤ 到達距離,或抓點離身體(碰撞膠囊表面)≤ 到達距離。
    // 只看嘴巴的話,抓地板時身體被地板擋住、嘴巴離地還有真實 0.24~0.27 m,永遠到不了;抓牆時嘴巴在膠囊裡,離牆也還有約 0.17 m。
    bool IsArrived(Vector3 point, float mouthDistance)
    {
        float limit = arriveDistance * SizeScale;
        return mouthDistance <= limit || BodyDistance(point) <= limit;
    }

    // 點到 CharacterController 膠囊表面的距離(在膠囊裡面 = 0)
    float BodyDistance(Vector3 point)
    {
        Transform t = controller.transform;
        Vector3 ls = t.lossyScale;
        float radius = controller.radius * Mathf.Max(Mathf.Abs(ls.x), Mathf.Abs(ls.z));
        float half = Mathf.Max(0f, controller.height * Mathf.Abs(ls.y) * 0.5f - radius);
        Vector3 c = t.TransformPoint(controller.center);
        Vector3 up = t.up;
        Vector3 a = c - up * half, b = c + up * half;
        Vector3 ab = b - a;
        float k = ab.sqrMagnitude > 1e-10f ? Mathf.Clamp01(Vector3.Dot(point - a, ab) / ab.sqrMagnitude) : 0f;
        return Mathf.Max(0f, Vector3.Distance(point, a + ab * k) - radius);
    }

    // 世界距離 → TonguePivot 本地長度
    void SetTongueLength(float worldDistance)
    {
        tongue.SetOverride(this, worldDistance / SizeScale, false);
    }

    bool IsBlowing()
    {
        if (DebugInput.Active) return DebugInput.Blow01 > 0.1f;
        if (tongue.useDepth && mic != null && mic.isActiveAndEnabled && mic.IsBlowing) return true;
        return triggerCountsAsBlow && RightTriggerExtendsTongue()
            && OVRInput.Get(OVRInput.Axis1D.PrimaryIndexTrigger, OVRInput.Controller.RTouch) >= triggerThreshold;
    }

    // 黏住、累積抓穩用的輸入。
    // BLOW ON(右扳機不會伸舌頭)而且 Both Triggers To Stick:左右扳機都按住才算;只吹氣不算,吃螞蟻時不會黏到地面。
    // BLOW OFF、鍵盤測試、或關掉 Both Triggers To Stick:照原本的 IsBlowing(吹氣或右扳機)。
    bool StickHeld()
    {
        if (DebugInput.Active || !bothTriggersToStick || RightTriggerExtendsTongue()) return IsBlowing();
        if (expansion != null && expansion.IsCalibrating) return false;
        return OVRInput.Get(OVRInput.Axis1D.PrimaryIndexTrigger, OVRInput.Controller.LTouch) >= triggerThreshold
            && OVRInput.Get(OVRInput.Axis1D.PrimaryIndexTrigger, OVRInput.Controller.RTouch) >= triggerThreshold;
    }

    // 和 TongueTrigger.ReadInput 一樣的條件:這時候右扳機真的會伸舌頭
    bool RightTriggerExtendsTongue()
    {
        if (expansion != null && expansion.IsCalibrating) return false;
        return tongue.triggerAlsoWorks || !tongue.useDepth;
    }

    bool TriggerHeld()
    {
        if (DebugInput.Active)
        {
#if ENABLE_INPUT_SYSTEM
            var kb = Keyboard.current;
            if (kb != null && kb.gKey.isPressed) return true;
#endif
        }
        float l = OVRInput.Get(OVRInput.Axis1D.PrimaryIndexTrigger, OVRInput.Controller.LTouch);
        float r = (expansion != null && expansion.IsCalibrating) ? 0f
            : OVRInput.Get(OVRInput.Axis1D.PrimaryIndexTrigger, OVRInput.Controller.RTouch);
        return Mathf.Max(l, r) >= triggerThreshold;
    }

    void SetTunnel(bool on)
    {
        if (tunnel == null || on == tunnelForced) return;
        if (on) { tunnelWasForced = tunnel.forceOn; tunnel.forceOn = true; }
        else tunnel.forceOn = tunnelWasForced;
        tunnelForced = on;
    }

    void ShowRing()
    {
        if (ring == null) return;
        ring.angularSizeDeg = ringAngularSize;
        ring.widthRatio = ringWidthRatio;
        ring.towardCamera = ringTowardCamera;
        ring.sizeScale = SizeScale;
        ring.baseColor = ringBaseColor;
        ring.fillColor = ringFillColor;
        ring.flashColor = ringFlashColor;
        ring.flashSeconds = ringFlashSeconds;
        ring.Show(anchor);
    }

    void UpdateHaptics()
    {
        if (lockHapticUntil > 0f)
        {
            if (Time.time < lockHapticUntil) return;
            lockHapticUntil = -1f;
            StopHaptics();
        }
        // 抓住中、而且這一幀真的在累積(不在中斷容許期間)才輕微震動
        bool light = state == State.Holding && Time.time - lastBlowTime < 0.05f;
        if (light) SetHaptics(holdHapticFrequency, holdHapticAmplitude);
        else if (hapticOn) StopHaptics();
    }

    void SetHaptics(float freq, float amp)
    {
        if (DebugInput.Active) return;
        OVRInput.SetControllerVibration(freq, amp, OVRInput.Controller.LTouch);
        OVRInput.SetControllerVibration(freq, amp, OVRInput.Controller.RTouch);
        hapticOn = amp > 0f;
    }

    void StopHaptics()
    {
        if (!hapticOn) return;
        OVRInput.SetControllerVibration(0f, 0f, OVRInput.Controller.LTouch);
        OVRInput.SetControllerVibration(0f, 0f, OVRInput.Controller.RTouch);
        hapticOn = false;
    }

    static bool UsingHands()
    {
        var hi = HandInput.Instance;
        return hi != null && hi.UsingHands;
    }

    // 程式產生的「喀」:短促的噪音 + 高音,60 毫秒內衰減完
    static AudioClip lockClick;
    static AudioClip LockClick()
    {
        if (lockClick != null) return lockClick;
        const int rate = 44100;
        int n = rate * 60 / 1000;
        var data = new float[n];
        var rng = new System.Random(7);
        for (int i = 0; i < n; i++)
        {
            float t = (float)i / rate;
            float env = Mathf.Exp(-t * 90f);
            float noise = (float)(rng.NextDouble() * 2.0 - 1.0);
            data[i] = env * (0.55f * noise + 0.45f * Mathf.Sin(2f * Mathf.PI * 1800f * t));
        }
        lockClick = AudioClip.Create("TongueLockClick", n, 1, rate, false);
        lockClick.SetData(data, 0);
        return lockClick;
    }

    static string Describe(Collider c)
    {
        if (c == null) return "?";
        return c.transform.parent != null ? c.transform.parent.name + "/" + c.name : c.name;
    }

    void Log(string msg)
    {
        if (logEvents) Debug.Log("[TonguePull] " + msg, this);
    }

    // 身體膠囊放在 pos 時,有沒有和場景的實體碰撞器重疊(半徑稍微縮一點,擦邊不算)
    static readonly Collider[] overlapBuf = new Collider[16];
    bool BodyFreeAt(Vector3 pos)
    {
        Transform t = controller.transform;
        float sc = Mathf.Max(t.lossyScale.x, t.lossyScale.z);
        float r = controller.radius * sc * 0.85f;
        float half = Mathf.Max(0f, controller.height * t.lossyScale.y * 0.5f - controller.radius * sc);
        Vector3 c = pos + t.rotation * Vector3.Scale(controller.center, t.lossyScale);
        int n = Physics.OverlapCapsuleNonAlloc(c - Vector3.up * half, c + Vector3.up * half, r, overlapBuf, ~0, QueryTriggerInteraction.Ignore);
        for (int i = 0; i < n; i++)
        {
            var col = overlapBuf[i];
            if (col == null || col == controller || col.transform.IsChildOf(t)) continue;
            return false;
        }
        return true;
    }
}
