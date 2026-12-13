using System.Text;
using TMPro;
using UnityEngine;

// 統一的手部輸入(redesign/hand-input 階段 0)。掛在 Player 底下,每個場景一個;其他腳本用 HandInput.Instance 讀。
// 判斷方式沿用 probe/hand-tracking 的 HandProbe(2026-12-10 頭盔實測:WMM 開時膝蓋高度追蹤 100%、爬行捏合誤判 0%、
// 雙手往後拉 10/10 且爬行不會誤觸)。
//
// 提供:
//   - 每隻手:追蹤到 / 推算(Wide Motion Mode)/ 高信心、手腕與手掌中心位置(世界、TrackingSpace = 真實公尺)、
//     掌心方向、食指指尖、食指捏合、握拳(門檻 0.7 / 0.3,維持 Fist Hold Seconds 才算,避免多數)、往後速度
//   - 雙手同時往後拉:速度(兩手中比較慢的那隻)與事件(兩手都超過門檻 → 一次;都降到門檻 × Rearm Ratio 以下才能再一次)
//   - 手肘:抬起角度(ElbowTracker 的算法)與彎曲角度(上臂和前臂夾角,180 = 打直)
//   - UsingControllers / UsingHands:目前用的是手把還是手(OVRInput.GetActiveController)。
//     手把備用:偵測到手把在用時各功能照舊用手把,沒有手把時才用手。
//
// 座標:TrackingSpace 的本地單位 = 真實公尺(OVRCameraRig 的縮放、膨脹、坐姿位移都不影響)。
// 速度用 TrackingSpace 座標算:玩家被舌頭拉動、爬行移動時,不會被算成手在動。
//
// Instance:OnEnable 時指向自己(最後啟用的贏),OnDisable 時如果還是自己才清掉。
// 實驗室換到場景 1:舊場景的 HandInput 被銷毀,Instance 改指向新場景那一個;讀到被銷毀的物件時會重新搜尋。
[DefaultExecutionOrder(-60)]   // 比讀它的遊戲腳本早;ElbowTracker 是 -50,手肘資料晚一幀沒關係
public class HandInput : MonoBehaviour
{
    static HandInput instance;
    public static HandInput Instance
    {
        get
        {
            if (instance == null) instance = FindFirstObjectByType<HandInput>();   // 被銷毀的物件 == null 也成立
            return instance;
        }
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics() { instance = null; }

    [Header("參考(留空會自動找)")]
    public OVRCameraRig rig;
    public OVRManager manager;
    [Tooltip("左手 OVRHand(要有 OVRSkeleton,Skeleton Type = XR Hand Left)。留空 = 在 rig 底下找")]
    public OVRHand leftHand;
    public OVRHand rightHand;
    public OVRSkeleton leftSkeleton;
    public OVRSkeleton rightSkeleton;
    [Tooltip("上半身追蹤(手肘)。留空 = 找場景裡的 ElbowTracker,手肘資料從它的 OVRBody 讀")]
    public ElbowTracker elbowTracker;

    [Header("握拳(四指彎曲平均 0~1)")]
    [Tooltip("四指每根的彎曲角度(掌骨→近節→中節→遠節→指尖,相鄰兩段夾角加總)到這個值 = 1")]
    public float fullCurlDegrees = 230f;
    [Tooltip("超過這個值算握拳")]
    [Range(0f, 1f)] public float fistCloseThreshold = 0.7f;
    [Tooltip("低於這個值算張開")]
    [Range(0f, 1f)] public float fistOpenThreshold = 0.3f;
    [Tooltip("超過門檻要維持這麼久(秒)才算握拳 / 張開,避免一次動作數成兩次")]
    [Min(0f)] public float fistHoldSeconds = 0.15f;

    [Header("食指捏合")]
    [Tooltip("捏合強度超過這個值算捏住(另外 Meta 自己判定的 IsPinching 也算)")]
    [Range(0f, 1f)] public float pinchOnThreshold = 0.8f;
    [Tooltip("捏住後強度低於這個值才算放開")]
    [Range(0f, 1f)] public float pinchOffThreshold = 0.5f;

    [Header("雙手同時往後拉(爬行是左右輪流,不會觸發)")]
    [Tooltip("兩手沿頭部前方(水平)往後的速度都超過這個值(真實公尺/秒)才算一次")]
    public float pullSpeedThreshold = 0.4f;
    [Tooltip("算一次之後,兩手速度都要降到門檻的這個比例以下才能再算下一次")]
    [Range(0f, 1f)] public float pullRearmRatio = 0.5f;
    [Tooltip("打勾 = 有手抓著地面或牆(爬行中)時不算往後拉;放開後要等 Crawl Block Seconds 才會算")]
    public bool blockPullWhileCrawling = true;
    [Min(0f)] public float crawlBlockSeconds = 0.3f;
    [Tooltip("留空 = 找場景裡第一個 LizardLocomotion")]
    public LizardLocomotion locomotion;
    [Tooltip("速度平滑(秒)")]
    [Min(0f)] public float velocitySmoothSeconds = 0.05f;

    [Header("上半身追蹤")]
    [Tooltip("上半身追蹤啟動後,要求 High 精度(執行時要求,不改專案的 OculusRuntimeSettings)")]
    public bool requestHighBodyFidelity = true;

    [Header("偵錯面板(頭盔上確認數值用)")]
    [Tooltip("頭前方的手部數值面板。場景1/實驗室目前開著(測試用),正式版取消勾選。執行中切換也有效")]
    public bool showDebugPanel = false;
    public TMP_FontAsset debugFont;
    [Tooltip("面板在頭部座標的位置(真實公尺):x 左右、y 上下、z 前方")]
    public Vector3 debugPanelOffset = new Vector3(-0.12f, -0.05f, 0.55f);
    public float debugFontSize = 0.12f;
    public bool logEvents = true;

    public enum Side { Left, Right }

    public class Hand
    {
        public Side side;
        public bool tracked, highConfidence, inferred, valid;   // valid = 追蹤到而且骨架有資料
        public Vector3 wrist, palm, indexTip;                   // 世界座標
        public Vector3 wristLocal, palmLocal, indexTipLocal;    // TrackingSpace(真實公尺)
        public Vector3 palmNormal;                              // 世界座標,掌心朝外的方向
        public readonly Vector3[] fingerPoints = new Vector3[10];  // 世界座標:五根指尖 + 五根手指中段(抓牆判定用)
        public int fingerPointCount;
        public Quaternion palmRotation = Quaternion.identity;   // 手掌座標系(世界):前 = 手掌→中指根部,上 = 手背(和 ControllerHandProbe 量第一人稱手時的定義一樣)
        public float pinchStrength;
        public bool pinching;
        public bool pinchDown, pinchUp;                         // 這一幀開始 / 結束捏合
        public float fist01;
        public bool isFist;                                     // 維持 fistHoldSeconds 後才切換
        public bool fistDown, fistUp;                           // 這一幀變成握拳 / 張開
        public float backSpeed;                                 // 沿頭部前方往後的速度(真實公尺/秒,往後為正)
        public bool elbowValid;
        public float elbowLiftDeg, elbowFlexDeg;
        internal float fistPendingSince = -1f;
        internal Vector3 lastPalmLocal;
        internal bool hasLast;
        internal readonly float[] curl = new float[4];
    }

    public readonly Hand left = new Hand { side = Side.Left };
    public readonly Hand right = new Hand { side = Side.Right };
    public Hand Get(Side s) => s == Side.Left ? left : right;

    public bool UsingControllers { get; private set; }
    public bool UsingHands { get; private set; }
    bool stickyHands, wasNone;
    int noneCount;   // 用手模式中兩手同時追蹤不到的次數(偵錯面板)
    public bool WideMotionMode => manager != null && manager.wideMotionModeHandPosesEnabled;
    public bool BodyRunning => elbowTracker != null && elbowTracker.started;
    public bool BodyFidelityRequested { get; private set; }
    public bool BodyFidelityRequestOk { get; private set; }

    public float PullSpeed { get; private set; }   // 兩手往後速度中比較慢的那隻(兩手都追蹤到才有值)
    public bool PullArmed { get; private set; } = true;
    public bool PullThisFrame { get; private set; }
    public int PullCount { get; private set; }
    public event System.Action<float> Pulled;      // 參數 = 觸發時的 PullSpeed
    public event System.Action<Side> FistClosed;
    public event System.Action<Side> FistOpened;
    public event System.Action<Side> PinchStarted;

    // 抓牆判定用的手指點:五根指尖 + 五根手指中段
    static readonly OVRSkeleton.BoneId[] FingerGrabBones =
    {
        OVRSkeleton.BoneId.XRHand_ThumbTip, OVRSkeleton.BoneId.XRHand_IndexTip, OVRSkeleton.BoneId.XRHand_MiddleTip,
        OVRSkeleton.BoneId.XRHand_RingTip, OVRSkeleton.BoneId.XRHand_LittleTip,
        OVRSkeleton.BoneId.XRHand_ThumbDistal, OVRSkeleton.BoneId.XRHand_IndexIntermediate, OVRSkeleton.BoneId.XRHand_MiddleIntermediate,
        OVRSkeleton.BoneId.XRHand_RingIntermediate, OVRSkeleton.BoneId.XRHand_LittleIntermediate,
    };

    static readonly OVRSkeleton.BoneId[][] FingerChains =
    {
        new[] { OVRSkeleton.BoneId.XRHand_IndexMetacarpal, OVRSkeleton.BoneId.XRHand_IndexProximal, OVRSkeleton.BoneId.XRHand_IndexIntermediate, OVRSkeleton.BoneId.XRHand_IndexDistal, OVRSkeleton.BoneId.XRHand_IndexTip },
        new[] { OVRSkeleton.BoneId.XRHand_MiddleMetacarpal, OVRSkeleton.BoneId.XRHand_MiddleProximal, OVRSkeleton.BoneId.XRHand_MiddleIntermediate, OVRSkeleton.BoneId.XRHand_MiddleDistal, OVRSkeleton.BoneId.XRHand_MiddleTip },
        new[] { OVRSkeleton.BoneId.XRHand_RingMetacarpal, OVRSkeleton.BoneId.XRHand_RingProximal, OVRSkeleton.BoneId.XRHand_RingIntermediate, OVRSkeleton.BoneId.XRHand_RingDistal, OVRSkeleton.BoneId.XRHand_RingTip },
        new[] { OVRSkeleton.BoneId.XRHand_LittleMetacarpal, OVRSkeleton.BoneId.XRHand_LittleProximal, OVRSkeleton.BoneId.XRHand_LittleIntermediate, OVRSkeleton.BoneId.XRHand_LittleDistal, OVRSkeleton.BoneId.XRHand_LittleTip },
    };

    TextMeshPro debugText;
    readonly StringBuilder sb = new StringBuilder(512);
    string lastActiveController = "";

    void OnEnable()
    {
        instance = this;
    }

    void OnDisable()
    {
        if (instance == this) instance = null;
        if (debugText != null) debugText.gameObject.SetActive(false);
    }

    void Start()
    {
        FindRefs();
        if (manager != null && (manager.SimultaneousHandsAndControllersEnabled || manager.launchSimultaneousHandsControllersOnStartup))
            Debug.LogWarning("[HandInput] OVRManager 開著手和手把同時追蹤(Multimodal):上半身追蹤和 Wide Motion Mode 不能和它一起用", this);
        if (logEvents)
            Debug.Log($"[HandInput] 啟動:WMM={WideMotionMode} 左手骨架={(leftSkeleton != null)} 右手骨架={(rightSkeleton != null)} 手肘={(elbowTracker != null)}", this);
    }

    void FindRefs()
    {
        if (rig == null) rig = FindFirstObjectByType<OVRCameraRig>();
        if (manager == null) manager = FindFirstObjectByType<OVRManager>();
        if (elbowTracker == null) elbowTracker = FindFirstObjectByType<ElbowTracker>();
        if (locomotion == null) locomotion = FindFirstObjectByType<LizardLocomotion>();
        if (rig != null && (leftHand == null || rightHand == null))
        {
            // 只要有 OVRSkeleton 的(Interaction SDK 的 OVRHandDataSource 沒有骨架,不能用)
            foreach (var h in rig.GetComponentsInChildren<OVRHand>(true))
            {
                if (h.GetComponent<OVRSkeleton>() == null) continue;
                var t = h.GetHand();
                if (t == OVRPlugin.Hand.HandLeft && leftHand == null) leftHand = h;
                if (t == OVRPlugin.Hand.HandRight && rightHand == null) rightHand = h;
            }
        }
        if (leftSkeleton == null && leftHand != null) leftSkeleton = leftHand.GetComponent<OVRSkeleton>();
        if (rightSkeleton == null && rightHand != null) rightSkeleton = rightHand.GetComponent<OVRSkeleton>();
    }

    void Update()
    {
        var active = OVRInput.GetActiveController();
        UsingControllers = (active & (OVRInput.Controller.LTouch | OVRInput.Controller.RTouch)) != 0;
        // 兩隻手都追蹤不到時 active 會短暫變成 None(手放低、出視野、Link 上很常見):
        // 不要因此跳出用手模式(爬行、轉向的狀態會全部重設),一直維持到真的拿起手把
        bool handsNow = (active & (OVRInput.Controller.LHand | OVRInput.Controller.RHand)) != 0;
        if (UsingControllers) stickyHands = false;
        else if (handsNow) stickyHands = true;
        UsingHands = !UsingControllers && (handsNow || stickyHands);
        if (!handsNow && UsingHands && !wasNone) noneCount++;
        wasNone = !handsNow && UsingHands;
        if (logEvents)
        {
            string a = active.ToString();
            if (a != lastActiveController) { lastActiveController = a; Debug.Log($"[HandInput] 目前輸入 = {a}(手把={UsingControllers} 手={UsingHands})"); }
        }

        var head = rig != null ? rig.centerEyeAnchor : null;
        var ts = rig != null ? rig.trackingSpace : null;
        PullThisFrame = false;
        if (head == null || ts == null) { FindRefs(); return; }

        // 往後 = 頭部前方的水平反方向(TrackingSpace 座標)
        Vector3 fwd = ts.InverseTransformDirection(head.forward);
        fwd.y = 0f;
        Vector3 back = fwd.sqrMagnitude > 1e-6f ? -fwd.normalized : Vector3.back;

        UpdateHand(left, leftHand, leftSkeleton, ts, back);
        UpdateHand(right, rightHand, rightSkeleton, ts, back);
        UpdatePull();
        UpdateBody();
        if (showDebugPanel) UpdateDebugPanel(head);
        else if (debugText != null && debugText.gameObject.activeSelf) debugText.gameObject.SetActive(false);
    }

    // ---------- 手 ----------

    void UpdateHand(Hand d, OVRHand hand, OVRSkeleton sk, Transform ts, Vector3 back)
    {
        d.pinchDown = d.pinchUp = d.fistDown = d.fistUp = false;
        d.tracked = hand != null && hand.IsTracked;
        d.highConfidence = hand != null && hand.IsDataHighConfidence;
        d.inferred = hand != null && hand.PoseSourceInferred;

        Transform wrist = Bone(sk, OVRSkeleton.BoneId.XRHand_Wrist);
        Transform palm = Bone(sk, OVRSkeleton.BoneId.XRHand_Palm);
        Transform tip = Bone(sk, OVRSkeleton.BoneId.XRHand_IndexTip);
        Transform indexProx = Bone(sk, OVRSkeleton.BoneId.XRHand_IndexProximal);
        Transform littleProx = Bone(sk, OVRSkeleton.BoneId.XRHand_LittleProximal);
        Transform middleProx = Bone(sk, OVRSkeleton.BoneId.XRHand_MiddleProximal);
        Transform indexMeta = Bone(sk, OVRSkeleton.BoneId.XRHand_IndexMetacarpal);
        Transform littleMeta = Bone(sk, OVRSkeleton.BoneId.XRHand_LittleMetacarpal);
        d.valid = d.tracked && wrist != null && palm != null && tip != null;

        if (!d.valid)
        {
            d.backSpeed = 0f;
            d.hasLast = false;
            d.fist01 = 0f;
            d.pinchStrength = 0f;
            if (d.pinching) { d.pinching = false; d.pinchUp = true; }
            SetFist(d, false, 0f, force: true);
            return;
        }

        d.wrist = wrist.position;
        d.palm = palm.position;
        d.indexTip = tip.position;
        d.wristLocal = ts.InverseTransformPoint(d.wrist);
        d.palmLocal = ts.InverseTransformPoint(d.palm);
        d.indexTipLocal = ts.InverseTransformPoint(d.indexTip);
        d.fingerPointCount = 0;
        foreach (var id in FingerGrabBones)
        {
            Transform b = Bone(sk, id);
            if (b != null && d.fingerPointCount < d.fingerPoints.Length) d.fingerPoints[d.fingerPointCount++] = b.position;
        }

        // 掌心方向:手腕→食指根 × 手腕→小指根。左手掌心朝下時這個外積朝下;右手相反。
        if (indexProx != null && littleProx != null)
        {
            Vector3 n = Vector3.Cross(indexProx.position - d.wrist, littleProx.position - d.wrist);
            if (d.side == Side.Right) n = -n;
            if (n.sqrMagnitude > 1e-10f) d.palmNormal = n.normalized;
        }
        if (middleProx != null && indexMeta != null && littleMeta != null)
        {
            Vector3 fwd = middleProx.position - d.palm;
            Vector3 up = Vector3.Cross(fwd, indexMeta.position - littleMeta.position) * (d.side == Side.Left ? 1f : -1f);
            if (fwd.sqrMagnitude > 1e-10f && up.sqrMagnitude > 1e-10f) d.palmRotation = Quaternion.LookRotation(fwd, up);
        }

        // 往後速度(TrackingSpace 座標 = 真實公尺,身體被拉動不算)
        float dt = Time.deltaTime;
        if (d.hasLast && dt > 0f)
        {
            float v = Vector3.Dot((d.palmLocal - d.lastPalmLocal) / dt, back);
            float k = velocitySmoothSeconds <= 0f ? 1f : 1f - Mathf.Exp(-dt / velocitySmoothSeconds);
            d.backSpeed = Mathf.Lerp(d.backSpeed, v, k);
        }
        d.lastPalmLocal = d.palmLocal;
        d.hasLast = true;

        // 食指捏合(有遲滯)
        d.pinchStrength = hand.GetFingerPinchStrength(OVRHand.HandFinger.Index);
        bool metaPinch = hand.GetFingerIsPinching(OVRHand.HandFinger.Index);
        bool pinch = d.pinching ? (metaPinch || d.pinchStrength >= pinchOffThreshold) : (metaPinch || d.pinchStrength >= pinchOnThreshold);
        if (pinch != d.pinching)
        {
            d.pinching = pinch;
            if (pinch) { d.pinchDown = true; PinchStarted?.Invoke(d.side); }
            else d.pinchUp = true;
        }

        // 握拳
        float sum = 0f;
        for (int f = 0; f < 4; f++)
        {
            d.curl[f] = Curl(sk, FingerChains[f]);
            sum += Mathf.Clamp01(d.curl[f] / Mathf.Max(1f, fullCurlDegrees));
        }
        d.fist01 = sum / 4f;
        bool want = d.isFist ? d.fist01 > fistOpenThreshold : d.fist01 >= fistCloseThreshold;
        SetFist(d, want, Time.time, force: false);
    }

    // 狀態要和目前不同、而且維持 fistHoldSeconds 才切換
    void SetFist(Hand d, bool want, float now, bool force)
    {
        if (want == d.isFist) { d.fistPendingSince = -1f; return; }
        if (!force)
        {
            if (d.fistPendingSince < 0f) { d.fistPendingSince = now; return; }
            if (now - d.fistPendingSince < fistHoldSeconds) return;
        }
        d.fistPendingSince = -1f;
        d.isFist = want;
        if (want) { d.fistDown = true; FistClosed?.Invoke(d.side); }
        else { d.fistUp = true; FistOpened?.Invoke(d.side); }
        if (logEvents && !force) Debug.Log($"[HandInput] {(d.side == Side.Left ? "左" : "右")}手 {(want ? "握拳" : "張開")}(fist {d.fist01:F2})");
    }

    static float Curl(OVRSkeleton sk, OVRSkeleton.BoneId[] chain)
    {
        float total = 0f;
        Vector3 prev = Vector3.zero;
        for (int i = 0; i < chain.Length - 1; i++)
        {
            var a = Bone(sk, chain[i]);
            var b = Bone(sk, chain[i + 1]);
            if (a == null || b == null) return 0f;
            Vector3 dir = b.position - a.position;
            if (i > 0) total += Vector3.Angle(prev, dir);
            prev = dir;
        }
        return total;
    }

    static Transform Bone(OVRSkeleton sk, OVRSkeleton.BoneId id)
    {
        if (sk == null || !sk.IsInitialized || sk.Bones == null) return null;
        var bones = sk.Bones;
        for (int i = 0; i < bones.Count; i++) if (bones[i].Id == id) return bones[i].Transform;
        return null;
    }

    // ---------- 雙手往後拉 ----------

    float lastCrawlTime = -10f;
    public bool PullBlockedByCrawl { get; private set; }

    void UpdatePull()
    {
        bool both = left.valid && right.valid;
        PullSpeed = both ? Mathf.Min(left.backSpeed, right.backSpeed) : 0f;
        float maxSpeed = both ? Mathf.Max(left.backSpeed, right.backSpeed) : 0f;
        // 爬行中(手抓著地面或牆)不算:爬行一手一手拖,偶爾兩手同時往後也不能觸發舌頭拉動
        if (locomotion != null && locomotion.isActiveAndEnabled && (locomotion.IsLeftGrabbing || locomotion.IsRightGrabbing)) lastCrawlTime = Time.time;
        PullBlockedByCrawl = blockPullWhileCrawling && Time.time - lastCrawlTime < crawlBlockSeconds;
        if (PullBlockedByCrawl)
        {
            if (both && PullSpeed > pullSpeedThreshold) PullArmed = false;   // 爬行中已經在拉的這一下不算,放慢後才重新算
        }
        else if (PullArmed)
        {
            if (both && PullSpeed > pullSpeedThreshold)
            {
                PullArmed = false;
                PullThisFrame = true;
                PullCount++;
                if (logEvents) Debug.Log($"[HandInput] 雙手往後拉 第 {PullCount} 次(左 {left.backSpeed:F2} 右 {right.backSpeed:F2} m/s)");
                Pulled?.Invoke(PullSpeed);
            }
        }
        else if (maxSpeed < pullSpeedThreshold * pullRearmRatio) PullArmed = true;
    }

    // ---------- 手肘(讀 ElbowTracker 的 OVRBody,不另外建) ----------

    void UpdateBody()
    {
        var body = elbowTracker != null ? elbowTracker.body : null;
        bool running = body != null && body.isActiveAndEnabled;
        if (running && requestHighBodyFidelity && !BodyFidelityRequested)
        {
            BodyFidelityRequested = true;
            BodyFidelityRequestOk = OVRPlugin.RequestBodyTrackingFidelity(OVRPlugin.BodyTrackingFidelity2.High);
            if (logEvents) Debug.Log($"[HandInput] 要求上半身追蹤 High 精度:{(BodyFidelityRequestOk ? "成功" : "失敗")}");
        }
        var maybe = running ? body.BodyState : null;
        if (!maybe.HasValue) { left.elbowValid = right.elbowValid = false; return; }
        var j = maybe.Value.JointLocations;
        Elbow(left, j, OVRPlugin.BoneId.Body_LeftArmUpper, OVRPlugin.BoneId.Body_LeftArmLower, OVRPlugin.BoneId.Body_LeftHandWrist);
        Elbow(right, j, OVRPlugin.BoneId.Body_RightArmUpper, OVRPlugin.BoneId.Body_RightArmLower, OVRPlugin.BoneId.Body_RightHandWrist);
    }

    static void Elbow(Hand d, OVRPlugin.BodyJointLocation[] j, OVRPlugin.BoneId upper, OVRPlugin.BoneId lower, OVRPlugin.BoneId wrist)
    {
        d.elbowValid = Ok(j, OVRPlugin.BoneId.Body_Hips) && Ok(j, OVRPlugin.BoneId.Body_Chest) && Ok(j, upper) && Ok(j, lower) && Ok(j, wrist);
        if (!d.elbowValid) return;
        Vector3 down = P(j, OVRPlugin.BoneId.Body_Hips) - P(j, OVRPlugin.BoneId.Body_Chest);
        Vector3 u = P(j, upper), l = P(j, lower), w = P(j, wrist);
        d.elbowLiftDeg = Vector3.Angle(l - u, down);
        d.elbowFlexDeg = Vector3.Angle(u - l, w - l);
    }

    static bool Ok(OVRPlugin.BodyJointLocation[] j, OVRPlugin.BoneId id)
    {
        int i = (int)id;
        return j != null && i < j.Length && j[i].PositionValid;
    }

    static Vector3 P(OVRPlugin.BodyJointLocation[] j, OVRPlugin.BoneId id) => j[(int)id].Pose.Position.FromFlippedZVector3f();

    // ---------- 偵錯面板 ----------

    void UpdateDebugPanel(Transform head)
    {
        if (debugText == null)
        {
            var go = new GameObject("HandInput 偵錯面板");
            go.transform.SetParent(head, false);
            debugText = go.AddComponent<TextMeshPro>();
            if (debugFont != null) debugText.font = debugFont;
            debugText.alignment = TextAlignmentOptions.TopLeft;
            debugText.enableWordWrapping = false;
            debugText.color = new Color(0.85f, 1f, 0.85f, 1f);
            debugText.rectTransform.sizeDelta = new Vector2(0.4f, 0.3f);
        }
        if (!debugText.gameObject.activeSelf) debugText.gameObject.SetActive(true);
        // 面板掛在頭底下:頭的本地單位就是真實公尺(rig 縮放對眼睛和面板一樣,看起來的距離不變)
        var t = debugText.transform;
        t.localPosition = debugPanelOffset;
        t.localRotation = Quaternion.identity;
        t.localScale = Vector3.one;
        debugText.fontSize = debugFontSize;

        sb.Clear();
        sb.Append("<b>HandInput</b>  ").Append(UsingControllers ? "手把" : UsingHands ? "手" : "-")
          .Append(UsingHands ? "  兩手都丟 " + noneCount + "次" + (wasNone ? "(現在)" : "") : "")
          .Append("  WMM ").Append(WideMotionMode ? "開" : "關")
          .Append("  身體 ").Append(BodyRunning ? "跑" : "停")
          .Append(BodyFidelityRequested ? (BodyFidelityRequestOk ? " High" : " High失敗") : "").Append('\n');
        AppendHand("左", left);
        AppendHand("右", right);
        sb.Append("拉 ").Append(PullSpeed.ToString("F2")).Append(" m/s  次數 ").Append(PullCount)
          .Append(PullBlockedByCrawl ? " (爬行中不算)" : PullArmed ? "" : " (等放慢)");
        if (locomotion != null)
            sb.Append("\n抓地 ").Append(locomotion.IsLeftGrabbing ? "左" : "－").Append(locomotion.IsRightGrabbing ? "右" : "－")
              .Append(locomotion.IsClimbing ? " 爬牆" : "").Append("  地面高 ").Append(locomotion.GroundHeight.ToString("F2"))
              .Append("  轉向 ").Append(!locomotion.HandSnapTurnEnabled ? "關"
                  : Time.time - locomotion.LastSnapTurnTime < 1f ? (locomotion.LastSnapTurnDirection < 0 ? "←" : "→") : "－")
              .Append(locomotion.HandTurning ? " 轉中" : locomotion.HandTurnLocked ? " 鎖(手回起點解鎖)" : "");
        debugText.text = sb.ToString();
    }

    void AppendHand(string name, Hand d)
    {
        sb.Append(name).Append(' ');
        if (!d.tracked) { sb.Append("沒追蹤到\n"); return; }
        sb.Append(d.inferred ? "推算 " : "").Append(d.highConfidence ? "" : "低信心 ")
          .Append("高 ").Append(d.palmLocal.y.ToString("F2"))
          .Append(" 掌心下 ").Append(Vector3.Angle(d.palmNormal, Vector3.down).ToString("F0")).Append("°")
          .Append(" 捏 ").Append(d.pinching ? "●" : "○").Append(d.pinchStrength.ToString("F1"))
          .Append(" 拳 ").Append(d.isFist ? "●" : "○").Append(d.fist01.ToString("F2"))
          .Append(" 後 ").Append(d.backSpeed.ToString("F2"));
        if (d.elbowValid) sb.Append(" 肘 ").Append(d.elbowLiftDeg.ToString("F0")).Append('/').Append(d.elbowFlexDeg.ToString("F0"));
        sb.Append('\n');
    }
}
