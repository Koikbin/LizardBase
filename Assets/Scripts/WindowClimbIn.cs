using UnityEngine;

// 窗戶爬進去輔助:窗洞很窄(南窗只比身體高 8 公分)、窗台又不能抓,玩家很難自己擠進去。
// 做法:玩家爬到窗戶旁(腳離窗洞夠近),手伸進「窗洞範圍」停一下 → 身體沿著弧線被帶進窗戶、落到室內的落點。
// 移動中關掉碰撞和移動(不會卡在窗框),到了再打開;不轉頭、不晃鏡頭,只平移。
// 窗戶旁也會印位置紀錄(腳、頭、手、有沒有在爬、離窗洞多遠),方便查玩家卡在哪。
// 每一扇窗 = Windows 的一格:窗洞範圍(GameZone,盒子要包住窗洞,往外往內各多一點)+ 室內落點(+ 室外落點)。
// 兩個方向:人在窗戶外側 → 帶進室內落點;人在室內側(從實驗室裡面爬到窗戶)→ 帶到室外落點。
// 哪一側用「腳在窗洞中心的哪一邊」判斷(室內落點那一邊 = 室內)。
public class WindowClimbIn : MonoBehaviour
{
    [System.Serializable]
    public class Window
    {
        public string name = "窗戶";
        [Tooltip("窗洞範圍:手伸進這個盒子 = 要爬進去")]
        public GameZone opening;
        [Tooltip("爬進去後落在哪裡(室內地面,箭頭方向 = 落地後面向哪邊;只用水平方向)")]
        public Transform landing;
        [Tooltip("從室內爬出去後落在哪裡(室外地面)。留空 = 這扇窗不能往外爬")]
        public Transform outsideLanding;
    }

    [Header("連結(留空 = 自動找)")]
    public LizardLocomotion locomotion;
    public CharacterController body;
    public HeronLevel level;

    [Header("窗戶")]
    public Window[] windows = new Window[0];

    [Header("什麼時候可以用")]
    [Tooltip("勾選 = 只在天敵關「標靶填滿、要逃到窗戶」那段可以用;不勾 = 一直可以用")]
    public bool onlyDuringHeronWindowPhase = true;
    [Tooltip("勾選 = 從室內往外爬隨時都可以用(實驗室教學要從窗戶爬出去);上面那個只限制往內爬")]
    public bool climbOutAnytime = true;

    [Header("觸發條件")]
    [Tooltip("手要在窗洞範圍裡停多久(秒)才開始爬進去;太短會一碰就被吸進去")]
    [Min(0f)] public float handHoldSeconds = 0.2f;
    [Tooltip("腳離窗洞範圍最多多遠(世界單位;玩家 0.25 倍大,0.3 ≈ 真實 1.2 公尺)。太遠 = 手伸不到,不算")]
    [Min(0f)] public float maxFeetDistance = 0.3f;

    [Header("從室內爬出去:放寬手要伸到的範圍")]
    [Tooltip("勾選 = 吃到硬碟後,在室內側抓著牆時,手伸到窗洞「下方、靠室內」一段範圍內也算(不用擠進窗洞)。" +
             "2026-12-16 實測:東北窗下有架子和儀器,頭頂一直撞到,手搆不到窗洞,爬了一分多鐘才出去")]
    public bool easyClimbOut = true;
    [Tooltip("窗洞往下延伸多少(世界單位;0.5 ≈ 真實 2 公尺)")]
    [Min(0f)] public float climbOutReachDown = 0.5f;
    [Tooltip("窗洞往室內延伸多少(世界單位)")]
    [Min(0f)] public float climbOutReachInward = 0.45f;
    [Tooltip("左右多放寬多少(世界單位)")]
    [Min(0f)] public float climbOutReachSide = 0.05f;
    [Tooltip("用放寬範圍時,腳離窗洞最多多遠(世界單位)")]
    [Min(0f)] public float climbOutMaxFeet = 0.8f;
    [Tooltip("用放寬範圍時,手要停多久(秒)")]
    [Min(0f)] public float climbOutHoldSeconds = 0.35f;
    [Header("從室外爬進來:放寬手要伸到的範圍")]
    [Tooltip("2026-12-22:勾選 = 可以爬進實驗室時,在室外側抓著牆、手伸到窗洞「下方、靠室外」一段範圍內也算。" +
             "實測南窗下有凸出的窗台,身體和手都被擋在窗台下面(手最高 16.88、窗洞 17.21),爬了 15 秒進不去")]
    public bool easyClimbIn = true;
    [Tooltip("用放寬範圍爬進來時,窗洞往下延伸多少(世界單位)")]
    [Min(0f)] public float climbInReachDown = 0.6f;
    [Tooltip("用放寬範圍爬進來時,窗洞往室外延伸多少(世界單位)")]
    [Min(0f)] public float climbInReachOutward = 0.3f;
    [Tooltip("用放寬範圍爬進來時,腳離窗洞最多多遠(世界單位)")]
    [Min(0f)] public float climbInMaxFeet = 0.8f;
    [Tooltip("硬碟(留空 = 自動找)。吃到之前不放寬,避免還沒拿到就被帶出去")]
    public DataDriveEat drive;

    [Header("移動")]
    [Tooltip("爬進去要幾秒(真實)")]
    [Min(0.05f)] public float climbSeconds = 0.9f;
    [Tooltip("經過窗洞時,腳要比窗洞範圍底部高多少(世界單位),避免擦到窗台")]
    public float sillClearance = 0.01f;
    [Tooltip("落地點往上抬多少(世界單位),避免陷進地面")]
    [Min(0f)] public float landingLift = 0.02f;
    [Tooltip("爬進去後,視角也轉向落點的箭頭方向")]
    public bool faceLandingDirection = false;

    [Header("紀錄")]
    [Tooltip("腳離任何窗洞這麼近(世界單位)就每隔一段時間印一行位置紀錄。0 = 不印")]
    [Min(0f)] public float logRadius = 1.0f;
    [Min(0.05f)] public float logInterval = 0.5f;

    [Header("目前(唯讀)")]
    [SerializeField] string state = "";
    [SerializeField] float handInSeconds;

    bool climbing;
    float climbStart;
    Vector3 p0, p1, p2, p3;
    Window current;
    bool goingOutNow;
    float nextLog;

    void Awake()
    {
        if (locomotion == null) locomotion = FindFirstObjectByType<LizardLocomotion>();
        if (body == null && locomotion != null) body = locomotion.GetComponent<CharacterController>();
        if (body == null) body = FindFirstObjectByType<CharacterController>();
        if (level == null) level = FindFirstObjectByType<HeronLevel>();
        if (drive == null) drive = FindFirstObjectByType<DataDriveEat>();
    }

    bool DriveDone => drive == null || drive.CurrentState == DataDriveEat.State.WaitTriggerUp || drive.CurrentState == DataDriveEat.State.Done;

    // 手在「窗洞往下、往室內延伸」的範圍裡(用窗洞盒子自己的座標:X = 沿牆、Y = 上下、Z = 垂直牆面)
    bool InClimbOutReach(Window w, Vector3 p) => InReach(w, p, 1f, climbOutReachDown, climbOutReachInward);
    bool InClimbInReach(Window w, Vector3 p) => InReach(w, p, -1f, climbInReachDown, climbInReachOutward);

    // side = 1:窗洞往室內延伸;-1:往室外延伸
    bool InReach(Window w, Vector3 p, float side, float reachDown, float reachSide)
    {
        var box = w.opening.GetComponent<BoxCollider>();
        if (box == null || w.landing == null) return false;
        Transform t = box.transform;
        Vector3 size = Vector3.Scale(box.size, t.lossyScale);
        Vector3 d = p - t.TransformPoint(box.center);
        float x = Vector3.Dot(d, t.right), y = Vector3.Dot(d, t.up), z = Vector3.Dot(d, t.forward);
        // 室內在 Z 的哪一邊
        float inSign = Mathf.Sign(Vector3.Dot(w.landing.position - t.TransformPoint(box.center), t.forward));
        float zIn = z * inSign * side;
        return Mathf.Abs(x) <= size.x * 0.5f + climbOutReachSide
            && y <= size.y * 0.5f && y >= -size.y * 0.5f - reachDown
            && zIn >= -size.z * 0.5f && zIn <= size.z * 0.5f + reachSide;
    }

    bool InAllowed => !onlyDuringHeronWindowPhase || (level != null && level.CanEnterLab);   // 窗戶倒數,或第一次防禦後(Enter Lab After First Defend)
    bool Allowed => InAllowed || climbOutAnytime;

    // 腳在室內那一側(室內落點那邊)
    static bool IsInsideSide(Window w, Vector3 feet)
    {
        if (w.landing == null) return false;
        var box = w.opening.GetComponent<BoxCollider>();
        Vector3 c = box != null ? box.transform.TransformPoint(box.center) : w.opening.transform.position;
        Vector3 toIn = w.landing.position - c; toIn.y = 0f;
        Vector3 toFeet = feet - c; toFeet.y = 0f;
        // 只看「垂直於牆面」的方向(窗洞盒子的 Z 軸)。室內落點不在窗戶正後方,直接拿它當方向會斜掉:
        // 2026-12-16 實測,人在南窗外側靠旁邊一點就被當成室內,手伸進窗洞反而被往外送
        Vector3 n = w.opening.transform.forward; n.y = 0f;
        if (Mathf.Abs(Vector3.Dot(toIn, n)) > 0.01f) return Vector3.Dot(toIn, n) * Vector3.Dot(toFeet, n) > 0f;
        return Vector3.Dot(toIn, toFeet) > 0f;
    }

    bool CanUse(Window w, Vector3 feet, out bool goingOut, out string why)
    {
        goingOut = IsInsideSide(w, feet);
        if (goingOut)
        {
            if (w.outsideLanding == null) { why = "這扇窗沒有室外落點"; return false; }
            if (!climbOutAnytime && !InAllowed) { why = "現在不能往外爬"; return false; }
        }
        else
        {
            if (w.landing == null) { why = "沒有室內落點"; return false; }
            if (!InAllowed) { why = "現在不能往內爬(天敵關還沒開始,或還沒成功防禦過)"; return false; }
        }
        why = "";
        return true;
    }

    void Update()
    {
        if (body == null || locomotion == null) return;
        if (climbing) { TickClimb(); return; }

        Vector3 feet = body.transform.position;
        locomotion.TryGetHand(true, out Vector3 lp, out bool lt, out bool lc);
        locomotion.TryGetHand(false, out Vector3 rp, out bool rt, out bool rc);

        Window near = null;
        float nearDist = float.MaxValue;
        foreach (var w in windows)
        {
            if (w == null || w.opening == null) continue;
            float d = DistanceToZone(w.opening, feet);
            if (d < nearDist) { nearDist = d; near = w; }
        }

        bool handIn = false;
        string whichHand = "";
        if (near != null)
        {
            if (lt && near.opening.Contains(lp)) { handIn = true; whichHand = "左手"; }
            if (rt && near.opening.Contains(rp)) { handIn = true; whichHand += (whichHand.Length > 0 ? "+" : "") + "右手"; }
        }

        bool goingOut = false;
        string why = "";
        bool usable = near != null && CanUse(near, feet, out goingOut, out why);
        // 從室內爬出去、吃到硬碟、抓著牆:手伸到窗洞下方的放寬範圍也算
        bool easy = false;
        if (!handIn && usable && goingOut && easyClimbOut && DriveDone && locomotion.IsClimbing && nearDist <= climbOutMaxFeet)
        {
            if (lt && InClimbOutReach(near, lp)) { easy = true; whichHand = "左手"; }
            if (rt && InClimbOutReach(near, rp)) { easy = true; whichHand += (whichHand.Length > 0 ? "+" : "") + "右手"; }
            handIn = easy;
        }
        // 從室外爬進來、抓著牆:手伸到窗洞下方靠室外的放寬範圍也算(窗台凸出擋住時手伸不進窗洞)
        if (!handIn && usable && !goingOut && easyClimbIn && locomotion.IsClimbing && nearDist <= climbInMaxFeet)
        {
            if (lt && InClimbInReach(near, lp)) { easy = true; whichHand = "左手"; }
            if (rt && InClimbInReach(near, rp)) { easy = true; whichHand += (whichHand.Length > 0 ? "+" : "") + "右手"; }
            handIn = easy;
        }
        bool canUse = usable && nearDist <= (easy ? (goingOut ? climbOutMaxFeet : climbInMaxFeet) : maxFeetDistance)
            && locomotion.MoveBlockedBy == null;   // 被天敵定住時不能爬窗
        if (handIn && canUse) handInSeconds += Time.deltaTime;
        else handInSeconds = 0f;
        state = near == null ? "" : $"{near.name} {(goingOut ? "室內側(往外)" : "室外側(往內)")} 腳距 {nearDist:F2} 手{(handIn ? "在窗洞(" + whichHand + ")" : "不在窗洞")} {why}";

        if (logRadius > 0f && near != null && nearDist <= logRadius && Time.time >= nextLog)
        {
            nextLog = Time.time + logInterval;
            Vector3 head = Camera.main != null ? Camera.main.transform.position : feet;
            Debug.Log($"[WindowClimbIn] {near.name}:腳 {feet:F2} 頭 {head:F2} 腳到窗洞 {nearDist:F2}(要 ≤ {maxFeetDistance:F2})"
                + $" | 左手 {(lt ? lp.ToString("F2") : "沒追蹤")}{(lc ? " 抓牆" : "")}{(lt && near.opening.Contains(lp) ? " 在窗洞" : "")}"
                + $" | 右手 {(rt ? rp.ToString("F2") : "沒追蹤")}{(rc ? " 抓牆" : "")}{(rt && near.opening.Contains(rp) ? " 在窗洞" : "")}"
                + $" | 爬牆={locomotion.IsClimbing} 著地={body.isGrounded} | {(goingOut ? "室內側→往外" : "室外側→往內")}{(why.Length > 0 ? " | " + why : "")}", this);
        }

        if (canUse && handIn && handInSeconds >= (easy ? climbOutHoldSeconds : handHoldSeconds)) BeginClimb(near, whichHand + (easy ? "(放寬範圍)" : ""), goingOut);
    }

    static float DistanceToZone(GameZone z, Vector3 p)
    {
        var box = z.GetComponent<BoxCollider>();
        if (box == null) return Vector3.Distance(z.transform.position, p);
        Vector3 c = box.ClosestPoint(p);
        return Vector3.Distance(c, p);
    }

    void BeginClimb(Window w, string hand, bool goingOut)
    {
        current = w;
        goingOutNow = goingOut;
        climbing = true;
        climbStart = Time.time;
        handInSeconds = 0f;

        var box = w.opening.GetComponent<BoxCollider>();
        Bounds b = box.bounds;
        Vector3 openingCenter = box.transform.TransformPoint(box.center);
        float bottom = b.min.y;

        p0 = body.transform.position;
        Vector3 landing = (goingOut ? w.outsideLanding.position : w.landing.position) + Vector3.up * landingLift;
        // 經過窗洞時腳的高度:窗洞底部 + 一點點(身體膠囊底部在腳的位置)
        float passY = bottom + sillClearance;
        Vector3 outward = p0 - openingCenter; outward.y = 0f;
        outward = outward.sqrMagnitude > 1e-6f ? outward.normalized : -(landing - openingCenter).normalized;
        p1 = new Vector3(p0.x, Mathf.Max(p0.y, passY), p0.z);                                       // 先往上到窗台高度
        p2 = new Vector3(openingCenter.x, passY, openingCenter.z);                                   // 穿過窗洞
        p3 = landing;                                                                                // 落到室內

        if (body.enabled) body.enabled = false;
        locomotion.enabled = false;
        Debug.Log($"[WindowClimbIn] {hand}伸進「{w.name}」窗洞 → {(goingOut ? "爬出去" : "爬進去")}:{p0:F2} → 窗洞 {p2:F2} → 落點 {p3:F2}({climbSeconds:F1} 秒)", this);
    }

    [Header("穿過窗洞後往下掉(2026-12-22)")]
    [Tooltip("穿過窗洞後往下落的速度上限(世界單位/秒)。原本 0.27 秒就從窗台落到地上,像瞬間移動;改成先慢後快、一段一段掉下去")]
    [Min(0.05f)] public float dropSpeed = 0.55f;
    [Tooltip("往下落最少幾秒")]
    [Min(0f)] public float dropMinSeconds = 0.6f;

    void TickClimb()
    {
        // 前段:上升 + 穿過窗洞(climbSeconds 的 70%);後段:從窗台慢慢掉到落點(時間看高度)
        float upTime = climbSeconds * 0.7f;
        float t = Time.time - climbStart;
        Vector3 pos;
        if (t < upTime)
        {
            float s = Mathf.SmoothStep(0f, 1f, t / upTime);
            pos = s < 0.5f ? Vector3.Lerp(p0, p1, s / 0.5f) : Vector3.Lerp(p1, p2, (s - 0.5f) / 0.5f);
            body.transform.position = pos;
            return;
        }
        float h = Mathf.Max(0f, p2.y - p3.y);
        float dropTime = Mathf.Max(dropMinSeconds, h / dropSpeed);
        float v = Mathf.Clamp01((t - upTime) / dropTime);
        // 水平:前 40% 往室內挪到落點上方;垂直:先慢後快(像抓著窗台滑下去再放手)
        float hz = Mathf.SmoothStep(0f, 1f, Mathf.Min(1f, v / 0.4f));
        float vy = v * v;   // 加速往下
        pos = new Vector3(Mathf.Lerp(p2.x, p3.x, hz), Mathf.Lerp(p2.y, p3.y, vy), Mathf.Lerp(p2.z, p3.z, hz));
        body.transform.position = pos;

        if (v >= 1f) EndClimb();
    }

    void EndClimb()
    {
        climbing = false;
        Physics.SyncTransforms();
        body.enabled = true;
        locomotion.SkipAutoResetOnce = true;   // 爬完窗戶不要自動重設視角(視角會突然轉)
        locomotion.enabled = true;
        locomotion.ResetMotion();
        Transform land = current == null ? null : (goingOutNow ? current.outsideLanding : current.landing);
        if (faceLandingDirection && land != null)
        {
            Vector3 f = land.forward; f.y = 0f;
            if (f.sqrMagnitude > 1e-6f) locomotion.TurnToFace(body.transform.position + f, 0.4f, 10f);
        }
        Debug.Log($"[WindowClimbIn] {(goingOutNow ? "爬出" : "爬進")}「{(current != null ? current.name : "?")}」完成,腳 {body.transform.position:F2}", this);
        current = null;
    }

    void OnDisable()
    {
        if (climbing)
        {
            climbing = false;
            if (body != null) body.enabled = true;
            if (locomotion != null) { locomotion.SkipAutoResetOnce = true; locomotion.enabled = true; }
        }
    }
}
