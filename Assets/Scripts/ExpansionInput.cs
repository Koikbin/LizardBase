using UnityEngine;
using TMPro;

public class ExpansionInput : MonoBehaviour
{
    public Transform head;            // CenterEyeAnchor
    public Transform leftHand;        // LeftHandAnchor
    public Transform rightHand;       // RightHandAnchor
    public TextMeshProUGUI display;   // 視野內的文字
    public Transform displayRoot;     // Canvas
    public Transform rig;             // OVRCameraRig
    public Camera cam;                // CenterEyeAnchor 上的 Camera

    [Tooltip("玩家的基本大小(OVRCameraRig 的縮放)。0.25 = 世界看起來大 4 倍;膨脹是在這個大小上再乘 1~Max Scale")]
    public float baseScale = 1f;
    public float maxScale = 3.5f;
    [Tooltip("在視野裡顯示膨脹的數值(除錯用)。關掉時只有校準中(或按左手 X 重新校準)才顯示提示")]
    public bool showDisplay = false;
    public float deadZone = 0.05f;
    public float smoothTime = 0.08f;
    public float followSpeed = 6f;

    public float distance;
    public float scale = 1f;

    // ---- 中指按鈕當開關:雙手都按著中指按鈕時,張開雙手和手肘才算膨脹;不校準,直接用預設值 ----
    [Tooltip("打勾 = 雙手都按著中指按鈕(握把)時,原本的手勢(雙手距離 + 手肘)才算數;放開 = 膨脹 0。" +
             "不校準,一開始就用 ExpansionCalibration 的預設值,左手 X 也不會重新校準。預設關閉,FullTest 不受影響")]
    [UnityEngine.Serialization.FormerlySerializedAs("useGripButtons")]
    public bool requireGripButtons = false;
    [Tooltip("中指按鈕按超過這個深度算按著(0~1)")]
    [Range(0.05f, 0.95f)] public float gripPressAt = 0.5f;
    public float gripLeft, gripRight;   // 目前兩隻手中指按鈕的深度 0~1
    public bool gripsHeld;              // 兩隻手都按著

    // ---- 手部追蹤(用手時;拿手把時完全照上面原本的設定)----
    [Tooltip("用手時:雙手都握拳,原本的手勢(雙手距離 + 手肘)才算數;放開拳頭 = 膨脹 0。" +
             "上面的 Require Grip Buttons 打勾時,用手一律改成握拳(不用另外勾這個)。預設關 = 用手時只要張開手臂")]
    public bool requireFistWithHands = false;
    [Tooltip("用手時:兩手的握拳程度(0~1)各到這個值,膨脹就算有握拳(比 HandInput 的 0.7 寬鬆,不影響握拳轉向)。" +
             "握住後要鬆到 HandInput 的 Fist Open Threshold(0.3)以下才算放開")]
    [Range(0.1f, 1f)] public float expansionFistAt = 0.3f;   // 2026-12-16 實測:手臂張開時左手握拳只讀到 0.37~0.53,0.6 整口都沒過
    bool leftFistHeld, rightFistHeld;
    public bool fistsHeld;              // 用手時兩手都握拳(給 Inspector 看)

    // 目前是用手(不是手把)
    public static bool UsingHands => HandInput.Instance != null && HandInput.Instance.UsingHands;
    // 這一幀膨脹要不要「兩手都按著/握著」才算數
    // 偵錯:最近一幀膨脹被哪些條件壓住(空的 = 沒有被壓住)。只是紀錄,不影響行為
    public string BlockReason { get; private set; } = "";
    readonly System.Text.StringBuilder reasonSb = new System.Text.StringBuilder();

    bool NeedHold =>UsingHands ? (requireGripButtons || requireFistWithHands) : requireGripButtons;

    // ---- 關卡暫時不允許膨脹(天敵關:只有天敵要戳的時候才放開)----
    [Tooltip("打勾 = 暫時不允許膨脹,張開手臂膨脹一律是 0(校準、衰退的收手判定照常)。由天敵關控制器在關卡進行時打開,平常不勾")]
    public bool expansionBlocked = false;
    [Tooltip("擋住膨脹時,身體從最大(Max Scale)縮回原本大小要幾秒(等速縮回)。0 = 照平常的平滑速度(約 0.2~0.3 秒,幾乎瞬間)")]
    [Min(0f)] public float blockedShrinkSeconds = 1.5f;

    [Tooltip("左手 X 重新校準。取消勾選 = 一律用預設值(或開場時的校準),左手 X 留給別的功能(場景 1:扳機開關)")]
    public bool allowRecalibrate = true;

    // ---- 手肘外展（取消勾選 useElbow 就完全等於原本只用手把距離）----
    public bool useElbow = true;
    [Tooltip("手肘為必要條件:沒校準或追蹤中斷時膨脹一律為 0,不退回只看手把。")]
    public bool requireElbow = true;
    public ElbowTracker elbow;        // 留空會自動找場景裡的 ElbowTracker
    public float blendTime = 0.25f;   // 手肘有效/無效切換的淡入淡出時間
    public float minElbowRange = 20f; // 校準時併攏和張開的角度差至少要這麼多度，否則不存手肘校準

    // ---- 靜止才能膨脹（走動或爬行時膨脹歸零）----
    [Tooltip("勾選後只有靜止時才能膨脹,走動或爬行時膨脹會歸零。")]
    public bool requireStill = true;
    [Tooltip("頭部水平速度超過這個值(公尺/秒)就算在走動。太容易被取消就調高。")]
    public float moveSpeedLimit = 0.35f;
    [Tooltip("速度降下來後,要維持這麼多秒才算靜止。")]
    public float stillSeconds = 0.2f;
    public float headSpeed;           // 目前頭部水平速度,可在 Inspector 看著調門檻
    public bool isStill;              // 目前是否算靜止

    // ---- 爬牆時不膨脹(2026-12-09:爬牆時兩手一上一下、手臂伸直,剛好符合膨脹手勢;膨脹會把手推離牆面而鬆手)----
    [Tooltip("勾選 = 有手抓著牆或地面時膨脹大小停在目前的值不變,兩手都放開一小段時間後才恢復")]
    public bool freezeWhileClimbing = true;
    [Tooltip("兩手都放開後,再等這麼多秒才恢復膨脹(換手的空檔不要突然膨脹)")]
    public float climbFreezeHoldSeconds = 1.5f;
    [Tooltip("留空會自動找")]
    public LizardLocomotion locomotion;
    float lastClimbTime = -10f;

    // ---- 膨脹要兩手對稱張開(爬牆換手是一高一低,不算)----
    [Tooltip("左右手肘外展角度差超過這個值(度)就不算膨脹手勢(爬牆換手一高一低)。0 = 不檢查。手肘追蹤無效時不檢查")]
    public float maxElbowAngleDiff = 35f;
    [Tooltip("兩手高低差超過這個值(真實公尺)就不算膨脹手勢。0 = 不檢查")]
    public float maxHandHeightDiff = 0.25f;
    [Tooltip("膨脹被上面兩個條件擋掉時印 log(每 0.5 秒最多一行),用來調門檻")]
    public bool logAsymmetryBlock = true;
    float lastAsymmetryLog = -10f;

    // ---- 膨脹衰退（撐太久會自己縮小,要收手再張開才能重新膨脹）----
    public enum ChargeState { Ready, Holding, Decaying, Spent }
    [Tooltip("膨脹是否會隨時間衰退。預設關閉,由 HeronThreat 在有天敵的場景開啟。")]
    public bool useDecay = false;
    [Tooltip("手勢達到 decayStartAt 後,維持幾秒才開始縮小。")]
    public float holdSeconds = 2.5f;
    [Tooltip("開始縮小後,幾秒縮到 0。")]
    public float decaySeconds = 2.5f;
    [Tooltip("手勢量(0~1)達到這個值時開始計時。")]
    public float decayStartAt = 0.6f;
    [Tooltip("手勢量低於這個值才算收手,才能重新膨脹。")]
    public float rearmGestureBelow = 0.3f;
    public ChargeState charge = ChargeState.Ready;
    public float gestureT;            // 雙手與手肘的手勢量 0~1,不含衰退和靜止條件
    public float capacity = 1f;       // 剩餘容量 0~1,實際膨脹不會超過它

    // 量測用，給顯示腳本讀
    public float distanceT;           // 手把距離換算的 0~1
    public float elbowT;              // 手肘角換算的 0~1（最後一次有效值）
    public float elbowWeight;         // 0 = 只用手把，1 = 取兩者較小值
    public bool elbowCalibrated;
    public float minA, maxA;          // 手肘校準角度（度）

    ExpansionCalibration calibration;
    float velocity;
    bool placed;
    Vector3 displayBaseScale;
    bool displayScales;               // Canvas 不在 rig 底下時,要自己跟著玩家大小縮放
    float chargeTimer;
    float decayRate;

    // 校準中右扳機是「確認」鍵,TongueTrigger 會參考這個值,避免校準時誤伸舌頭
    public bool IsCalibrating => isActiveAndEnabled && !requireGripButtons && !ExpansionCalibration.IsDone;

    public float RigScale => baseScale * scale;

    void Start()
    {
        if (displayRoot != null)
        {
            displayBaseScale = displayRoot.localScale;
            displayScales = rig == null || !displayRoot.IsChildOf(rig);
        }
        if (rig != null && head != null) ApplyRigScale(scale);

        if (useElbow && elbow == null) elbow = FindAnyObjectByType<ElbowTracker>();

        calibration = GetComponent<ExpansionCalibration>();
        if (calibration == null) calibration = gameObject.AddComponent<ExpansionCalibration>();
        calibration.Init(this);
        if (requireGripButtons)
        {
            calibration.ForceDefaults();
            Debug.Log($"[Expansion] 中指按鈕模式:雙手按著中指按鈕時張開雙手和手肘才膨脹;不校準,用預設值 " +
                      $"距離 {ExpansionCalibration.MinD:F2}→{ExpansionCalibration.MaxD:F2} m、手肘 {ExpansionCalibration.MinA:F0}→{ExpansionCalibration.MaxA:F0}°");
        }
        SyncCalibration();
    }

    public bool ElbowReady => useElbow && elbow != null && elbow.isValid;
    public bool Required => useElbow && requireElbow;

    // 收手判定用:手肘必要時,追蹤中斷造成的手勢量下降不算收手
    bool Tracked => !Required || (ElbowReady && elbowCalibrated);

    void SyncCalibration()
    {
        elbowCalibrated = ExpansionCalibration.IsDone && ExpansionCalibration.HasElbow;
        minA = ExpansionCalibration.MinA;
        maxA = ExpansionCalibration.MaxA;
    }

    string ElbowStatus()
    {
        if (!useElbow) return "";
        return ElbowReady ? "\nelbow " + elbow.Angle.ToString("F0") : "\nelbow lost";
    }

    // 手把 0~1 和手肘 0~1 取較小值；手肘無效時在 blendTime 內淡回只用手把
    float Combine(float tCtrl)
    {
        if (!useElbow)
        {
            elbowWeight = 0f;
            return tCtrl;
        }

        bool ok = ElbowReady && elbowCalibrated;
        if (ok) elbowT = Mathf.Clamp01(Mathf.InverseLerp(minA, maxA, elbow.Angle));

        float step = blendTime > 0f ? Time.deltaTime / blendTime : 1f;

        // 必要條件:追蹤中斷時手肘值淡到 0,不退回只看手把
        if (Required)
        {
            if (!ok) elbowT = Mathf.MoveTowards(elbowT, 0f, step);
            elbowWeight = 1f;
            return Mathf.Min(tCtrl, elbowT);
        }

        elbowWeight = Mathf.MoveTowards(elbowWeight, ok ? 1f : 0f, step);

        // 淡出期間用最後一次有效的 elbowT，不讀無效的角度
        return Mathf.Lerp(tCtrl, Mathf.Min(tCtrl, elbowT), elbowWeight);
    }

    // ================= 膨脹衰退 =================

    void BeginDecay(float seconds)
    {
        charge = ChargeState.Decaying;
        decayRate = seconds > 0f ? 1f / seconds : float.MaxValue;
    }

    void ResetCharge()
    {
        charge = ChargeState.Ready;
        capacity = 1f;
        chargeTimer = 0f;
    }

    // 回傳目前的容量 0~1。gesture 不含靜止條件,所以走動造成的歸零不算收手
    float UpdateCharge(float gesture, float dt)
    {
        if (charge != ChargeState.Ready && gesture < rearmGestureBelow && Tracked)
        {
            ResetCharge();
            return capacity;
        }

        switch (charge)
        {
            case ChargeState.Ready:
                capacity = 1f;
                if (gesture >= decayStartAt)
                {
                    charge = ChargeState.Holding;
                    chargeTimer = 0f;
                }
                break;

            case ChargeState.Holding:
                chargeTimer += dt;
                if (chargeTimer >= holdSeconds) BeginDecay(decaySeconds);
                break;

            case ChargeState.Decaying:
                capacity = Mathf.MoveTowards(capacity, 0f, decayRate * dt);
                if (capacity <= 0f) charge = ChargeState.Spent;
                break;

            case ChargeState.Spent:
                capacity = 0f;
                break;
        }
        return capacity;
    }

    // 擋下一口後把膨脹快速洩掉,玩家要收手再張開才能再次防禦
    public void ConsumeCharge(float seconds)
    {
        BeginDecay(seconds);
    }

    // 目前的容量還能維持在 threshold 以上幾秒。沒有衰退時回傳無限大
    public float SecondsAboveThreshold(float threshold)
    {
        if (!useDecay) return float.PositiveInfinity;

        float full = Mathf.Max(0f, 1f - threshold) * decaySeconds;
        switch (charge)
        {
            case ChargeState.Ready:    return holdSeconds + full;
            case ChargeState.Holding:  return Mathf.Max(0f, holdSeconds - chargeTimer) + full;
            case ChargeState.Decaying: return decayRate > 0f ? Mathf.Max(0f, capacity - threshold) / decayRate : 0f;
            default:                   return 0f;
        }
    }

    // ================= 靜止判定 =================

    Vector3 lastHeadPos;
    bool hasLastHeadPos;
    float stillTimer;

    // 用世界座標量,真實走路和爬行(移動 rig)都算;除以 rig 縮放,膨脹時速度才不會被放大
    void UpdateStillness()
    {
        Vector3 p = head.position;
        p.y = 0f;
        float dt = Time.deltaTime;
        if (!hasLastHeadPos || dt <= 0f)
        {
            lastHeadPos = p;
            hasLastHeadPos = true;
            return;
        }

        float rigScale = rig != null ? Mathf.Max(rig.localScale.x, 0.0001f) : 1f;
        float instant = Vector3.Distance(p, lastHeadPos) / dt / rigScale;
        lastHeadPos = p;
        headSpeed = Mathf.Lerp(headSpeed, instant, 1f - Mathf.Exp(-20f * dt));

        if (headSpeed > moveSpeedLimit)
        {
            stillTimer = 0f;
            isStill = false;
        }
        else
        {
            stillTimer += dt;
            if (stillTimer >= stillSeconds) isStill = true;
        }
    }

    // ================= 手短暫追蹤不到 =================
    // 用手時,手舉太高(離開頭盔鏡頭)或被擋住會追蹤不到,錨點停在怪的位置,距離會亂跳(2026-12-21 紀錄:一不見距離就變 1.00)。
    // 追蹤不到 Hand Loss Hold Seconds 秒內:沿用最後一次兩手都追蹤到時的距離;超過:當作沒在膨脹(手勢 0)。
    [Header("手短暫追蹤不到(用手時)")]
    [Tooltip("一隻手追蹤不到時,這麼多秒內沿用不見之前的雙手距離;超過就當作沒在膨脹。0 = 不沿用(馬上當作沒在膨脹)")]
    [Min(0f)] public float handLossHoldSeconds = 0.8f;
    [Tooltip("目前是否有手追蹤不到(唯讀)")]
    public bool handLost;
    float lastValidDistance = -1f, handLostSince = -1f;
    float lastValidHeightDiff;   // 最後一次兩手都追蹤到時的高低差(真實公尺)
    bool handLostTooLong;
    /// 有手追蹤不到超過 Hand Loss Hold Seconds 秒(手勢當作 0)
    public bool HandLostTooLong => handLostTooLong;
    /// 這一幀兩手不對稱:手肘角度差太多(給示範動畫看哪裡沒做好)
    public bool AsymElbow { get; private set; }
    /// 這一幀兩手不對稱:兩手一高一低
    public bool AsymHeight { get; private set; }

    void UpdateHandLossHold()
    {
        handLost = handLostTooLong = false;
        var hi = HandInput.Instance;
        if (!UsingHands || hi == null) { handLostSince = -1f; return; }
        if (hi.left.valid && hi.right.valid)
        {
            lastValidDistance = distance;
            lastValidHeightDiff = Mathf.Abs(leftHand.localPosition.y - rightHand.localPosition.y);
            handLostSince = -1f;
            return;
        }
        handLost = true;
        if (handLostSince < 0f) handLostSince = Time.time;
        if (lastValidDistance >= 0f && Time.time - handLostSince <= handLossHoldSeconds) distance = lastValidDistance;
        else handLostTooLong = true;
    }

    void Update()
    {
        // 用手相對於追蹤空間的本地座標，不受 rig 縮放影響
        distance = Vector3.Distance(leftHand.localPosition, rightHand.localPosition);
        UpdateHandLossHold();
        UpdateStillness();

        // 文字跟著頭走
        if (displayRoot != null && Time.time > 2f)
        {
            float rs = RigScale;
            if (displayScales) displayRoot.localScale = displayBaseScale * rs;
            Vector3 goalPos = head.position + (head.forward * 1.0f - head.up * 0.25f) * rs;
            if (!placed)
            {
                displayRoot.position = goalPos;
                displayRoot.rotation = head.rotation;
                placed = true;
            }
            else
            {
                float k = 1f - Mathf.Exp(-followSpeed * Time.deltaTime);
                displayRoot.position = Vector3.Lerp(displayRoot.position, goalPos, k);
                displayRoot.rotation = Quaternion.Slerp(displayRoot.rotation, head.rotation, k);
            }
        }

        bool hands = UsingHands;
        // 用手時沒有確認鍵:量測只靠 GuideExpansionRelay 的「手靜止 2 秒自動確認」
        bool trigger = !hands && OVRInput.GetDown(OVRInput.Button.PrimaryIndexTrigger, OVRInput.Controller.RTouch);
        // 按住 BlowMicDetector 的修飾鍵(左手食指扳機)時,X 是偵錯鍵,不重新校準;中指按鈕模式不校準;
        // 用手時不提供(由引導流程重新量測)
        bool recal = !hands && allowRecalibrate && !requireGripButtons && OVRInput.GetDown(OVRInput.Button.One, OVRInput.Controller.LTouch) && !BlowMicDetector.ModifierHeld;
        if (recal) calibration.Restart();

        if (!ExpansionCalibration.IsDone)
        {
            calibration.Tick(distance, trigger);
            SyncCalibration();
            ResetCharge();
            BlockReason = "還沒量測(校準)";

            // 校準中身體回到原本大小,不留著上一次的膨脹
            scale = Mathf.SmoothDamp(scale, 1f, ref velocity, smoothTime);
            ApplyRigScale(scale);

            if (!ExpansionCalibration.IsDone)
                Show(calibration.Prompt + "\nd " + distance.ToString("F2") + ElbowStatus() + calibration.Hint);
            return;
        }

        distanceT = Mathf.Clamp01(Mathf.InverseLerp(ExpansionCalibration.MinD, ExpansionCalibration.MaxD, distance));
        gestureT = Combine(distanceT);

        // 中指按鈕模式:兩隻手都按著中指按鈕,手勢才算數;放開 = 0(衰退也會把它當成收手)
        if (hands)
        {
            // 用手:握拳取代中指按鈕(門檻用自己的 expansionFistAt,比 HandInput 寬鬆)
            var hi = HandInput.Instance;
            leftFistHeld = FistHeld(hi.left, leftFistHeld, hi.fistOpenThreshold);
            rightFistHeld = FistHeld(hi.right, rightFistHeld, hi.fistOpenThreshold);
            fistsHeld = leftFistHeld && rightFistHeld;
            gripsHeld = fistsHeld;
            if (NeedHold && !fistsHeld) gestureT = 0f;
            if (handLostTooLong) gestureT = 0f;
        }
        else if (requireGripButtons)
        {
            gripLeft = OVRInput.Get(OVRInput.Axis1D.PrimaryHandTrigger, OVRInput.Controller.LTouch);
            gripRight = OVRInput.Get(OVRInput.Axis1D.PrimaryHandTrigger, OVRInput.Controller.RTouch);
            gripsHeld = gripLeft >= gripPressAt && gripRight >= gripPressAt;
            if (!gripsHeld) gestureT = 0f;
        }

        // 偵錯:這一幀膨脹被哪些條件壓住(給天敵關的預告紀錄看)
        reasonSb.Length = 0;
        if (hands && NeedHold && !fistsHeld)
        {
            var hi = HandInput.Instance;
            reasonSb.Append($"沒雙手握拳(左 {(hi.left.valid ? (leftFistHeld ? "拳" : "開") + hi.left.fist01.ToString("F2") : "追蹤不到")} 右 {(hi.right.valid ? (rightFistHeld ? "拳" : "開") + hi.right.fist01.ToString("F2") : "追蹤不到")}) ");
        }
        if (hands && handLost)
        {
            var hi = HandInput.Instance;
            string which = !hi.left.valid && !hi.right.valid ? "雙手" : !hi.left.valid ? "左手" : "右手";
            reasonSb.Append(handLostTooLong ? $"{which}追蹤不到超過 {handLossHoldSeconds:F1} 秒 " : $"{which}追蹤不到(沿用之前的距離) ");
        }
        if (useElbow && Required && !(ElbowReady && elbowCalibrated)) reasonSb.Append(ElbowReady ? "手肘沒校準 " : "手肘追蹤不到 ");

        float t = gestureT;
        if (useDecay)
        {
            float cap = UpdateCharge(gestureT, Time.deltaTime);
            if (cap < t) reasonSb.Append($"衰退({charge} 容量 {cap:F2}) ");
            t = Mathf.Min(t, cap);
        }
        if (requireStill && !isStill && !IgnoreStillness) { t = 0f; reasonSb.Append($"頭在動({headSpeed:F2} m/s) "); }
        if (expansionBlocked) { t = 0f; reasonSb.Append("關卡擋住 "); }

        // 兩手要對稱張開:手肘角度差太多、或兩手一高一低 → 不算膨脹
        AsymElbow = AsymHeight = false;
        if (t >= deadZone)
        {
            float elbowDiff = ElbowReady ? Mathf.Abs(elbow.leftAngle - elbow.rightAngle) : 0f;
            // 手追蹤不到時錨點停在舊位置(玩家爬牆移動後高低差會變成 1.3 m),改用最後一次兩手都追蹤到時的高低差
            // (2026-12-22 紀錄:左手不見的 0.8 秒寬限期內,高低差 1.37 m 照樣把手勢壓成 0)
            float heightDiff = handLost ? lastValidHeightDiff : Mathf.Abs(leftHand.localPosition.y - rightHand.localPosition.y);
            bool elbowBad = maxElbowAngleDiff > 0f && ElbowReady && elbowDiff > maxElbowAngleDiff;
            bool heightBad = maxHandHeightDiff > 0f && heightDiff > maxHandHeightDiff;
            AsymElbow = elbowBad;
            AsymHeight = heightBad;
            if (elbowBad || heightBad)
            {
                if (logAsymmetryBlock && Time.time - lastAsymmetryLog >= 0.5f)
                {
                    lastAsymmetryLog = Time.time;
                    Debug.Log($"[Expansion] 兩手不對稱,不膨脹(手勢={t:F2}):手肘 左 {(ElbowReady ? elbow.leftAngle.ToString("F0") : "-")}° 右 {(ElbowReady ? elbow.rightAngle.ToString("F0") : "-")}° 差 {(ElbowReady ? elbowDiff.ToString("F0") : "-")}°(上限 {maxElbowAngleDiff:F0})"
                            + $" | 兩手高低差 {heightDiff:F2}m(上限 {maxHandHeightDiff:F2})", this);
                }
                reasonSb.Append(elbowBad ? $"手肘不對稱(差 {elbowDiff:F0}°) " : "").Append(heightBad ? $"兩手高低差 {heightDiff:F2}m " : "");
                t = 0f;
            }
        }
        if (t < deadZone) t = 0f;

        float targetScale = Mathf.Lerp(1f, maxScale, t);

        // 手抓著牆或地面中(或剛放開):不能變大,手才不會被推離牆面;但可以慢慢縮回。
        // 2026-12-21 實測:膨脹擋下天敵後接著爬向實驗室,原本「大小完全不變」讓身體一直卡在膨脹,連進了實驗室都還是大的
        bool climbFrozen = false;
        if (freezeWhileClimbing)
        {
            if (locomotion == null) locomotion = FindFirstObjectByType<LizardLocomotion>();
            // 被定住(天敵關:天敵要啄)時身體不會動、也不會掉,不用凍住膨脹。
            // 2026-12-13 實測:貼在實驗室窗下的牆上被啄,手勢到 1.00 但手一直碰到牆(實驗室附近碰到就自動抓),膨脹卡在 0.06,連三口被啄中
            bool bodyLocked = locomotion != null && locomotion.MoveBlockedBy != null;
            if (bodyLocked || IgnoreClimbFreeze) lastClimbTime = float.NegativeInfinity;
            else if (locomotion != null && (locomotion.IsClimbing || locomotion.IsLeftGrabbing || locomotion.IsRightGrabbing)) lastClimbTime = Time.time;
            if (Time.time - lastClimbTime < climbFreezeHoldSeconds)
            {
                climbFrozen = true;
                velocity = 0f;   // 平滑的殘留速度不要讓它再往上漲
                reasonSb.Append("手抓著牆或地面(不變大,只縮回) ");
                if (targetScale > scale) targetScale = scale;
            }
        }
        BlockReason = reasonSb.ToString().Trim();

        if ((expansionBlocked || climbFrozen) && blockedShrinkSeconds > 0f && scale > targetScale)
        {
            // 擋住膨脹:等速慢慢縮回,不要瞬間歸零
            float rate = Mathf.Max(0.0001f, maxScale - 1f) / blockedShrinkSeconds;
            scale = Mathf.MoveTowards(scale, targetScale, rate * Time.deltaTime);
            velocity = 0f;
        }
        else scale = Mathf.SmoothDamp(scale, targetScale, ref velocity, smoothTime);

        ApplyRigScale(scale);

        Show((NeedHold ? (hands ? (fistsHeld ? "FIST ON" : "FIST off") : (gripsHeld ? "GRIP ON" : "GRIP off")) + "\n" : "")
            + "d " + distance.ToString("F2")
            + "\nx" + scale.ToString("F2")
            + (NeedHold ? "  " + charge + (isStill ? "" : " MOVING") : "\neyes " + RenderedSeparation().ToString("F3"))
            + ElbowStatus());
    }

    // 膨脹用的握拳:到 expansionFistAt 算握住,鬆到 openAt 以下才算放開;追蹤不到 = 沒握
    bool FistHeld(HandInput.Hand h, bool held, float openAt)
        => h.valid && (h.fist01 >= expansionFistAt || (held && h.fist01 > openAt));

    /// 天敵關:天敵預告要啄、允許膨脹的那幾秒設 true → 手靠近牆或地面也照樣膨脹,不凍住
    public bool IgnoreClimbFreeze { get; set; }

    /// 天敵關:允許膨脹的那幾秒設 true → 頭在動也不會把膨脹歸零。
    /// 2026-12-16 實測:張開手臂時頭會跟著晃(0.1~0.5 m/s),膨脹 0.69 → 0.02 → 0.97,看起來一頓一頓、觸發變慢
    public bool IgnoreStillness { get; set; }

    float RenderedSeparation()
    {
        if (cam == null) return -1f;
        Matrix4x4 l = cam.GetStereoViewMatrix(Camera.StereoscopicEye.Left).inverse;
        Matrix4x4 r = cam.GetStereoViewMatrix(Camera.StereoscopicEye.Right).inverse;
        Vector3 pl = l.GetColumn(3);
        Vector3 pr = r.GetColumn(3);
        return Vector3.Distance(pl, pr);
    }

    void ApplyRigScale(float s)
    {
        if (rig == null) return;

        // 放大前後讓頭的水平位置不變，你才不會被推開
        Vector3 before = head.position;
        rig.localScale = Vector3.one * (baseScale * s);
        Vector3 after = head.position;

        Vector3 p = rig.position;
        p.x += before.x - after.x;
        p.z += before.z - after.z;
        rig.position = p;

        // 上層的 Player 有 CharacterController,直接改 Transform 後要同步給物理系統
        Physics.SyncTransforms();
    }

    void Show(string s)
    {
        if (display == null) return;

        // 校準中一定要看得到提示;平常的數值只有 Show Display 打勾才顯示
        bool visible = IsCalibrating || showDisplay;
        if (display.gameObject.activeSelf != visible) display.gameObject.SetActive(visible);
        display.text = s;
    }
}
