using UnityEngine;

// 蜥蜴後腿對角步伐(2026-12-22)
// - 後腳平常踩在地上不動。身體往前爬、轉向,讓腳離「站好的位置」太遠時,抬腳往前踩一步。
// - 對角配對:前腳(玩家的手)放開地面往前伸時,對角的後腳跟著踩一步(左前 ↔ 右後),像蜥蜴爬行。
// - 兩隻後腳不會同時抬起。爬牆、貼牆、在空中時,後腿收在身體下面;回到地面再踩回站姿。
// - 腳掌:小腿骨頭(最後一根)包含小腿和一整片平的腳掌。IK 讓「腳掌中心」踩在地上(不是腳趾尖),小腿直立、腳底朝下;
//   腳趾方向維持原始姿勢(踩著時不跟身體轉)。腳往後推到快要踩步時腳跟抬起,抬腳時腳底轉成朝後,落地再放平。
//   (2026-12-22 第一版用腳趾尖當 IK 終點,整片腳掌被立起來,腳底朝前)
// 掛在 LizardBody(和 LizardPoseDriver 同一個物件)。執行順序:LizardPoseDriver(50)之後、鏡子分身 LizardMirrorWalls(100)之前,
// 鏡子裡的蜥蜴會跟著動(本體網格是關掉的,只有鏡子看得到)。
// 長度都用「腿長」(大腿 + 膝蓋到腳掌中心)當單位,不受玩家縮放影響。
[DefaultExecutionOrder(60)]
public class LizardHindLegs : MonoBehaviour
{
    [Header("骨頭(大腿、小腿;小腿是最後一根,含腳掌,腳掌位置從模型頂點算)")]
    [Tooltip("實驗室的蜥蜴:左 骨骼.011 / 骨骼.012")]
    public Transform leftUpper, leftLower;
    [Tooltip("實驗室的蜥蜴:右 骨骼.020 / 骨骼.021")]
    public Transform rightUpper, rightLower;
    [Tooltip("蜥蜴的 SkinnedMeshRenderer(找腳掌用)。留空 = 用 LizardPoseDriver 的")]
    public SkinnedMeshRenderer skin;
    [Tooltip("原始姿勢右後腿比左邊高(一隻腳抬著):轉動髖骨(大腿的父骨頭)讓左右對稱")]
    public bool symmetrizeHips = true;

    [Header("玩家(留空 = 自動找)")]
    public LizardLocomotion locomotion;

    [Header("站姿(腿長倍數)")]
    [Tooltip("腳掌站好的位置:從髖關節往外多少")]
    public float homeOutward = 0.22f;
    [Tooltip("腳掌站好的位置:從髖關節往前(正)或往後(負)多少")]
    public float homeForward = 0.05f;
    [Tooltip("腳底再離地面多高(0 = 腳底貼地)")]
    public float footLift = 0f;
    [Tooltip("腳掌最遠伸到腿長的幾成(髖關節離地高,腿太直時往外伸不出去)")]
    [Range(0.6f, 0.99f)] public float maxReachFraction = 0.92f;

    [Header("踩步(2026-12-22:跟前腳次數一致)")]
    [Tooltip("真實的手每划一次(對角前腳踩一步),後腳就踩一步,不管遊戲裡走了多遠。0 = 一定踩;大於 0 = 離站好的位置超過這麼多(腿長倍數)才踩")]
    public float pairedStepDistance = 0f;
    [Tooltip("對角那隻手超過幾秒沒划(例如只轉頭轉身)時,後腳才自己看距離補步。0 = 不補步(後腳只跟著手的次數動)")]
    public float fallbackAfterSeconds = 2f;
    [Tooltip("自己踩步的距離(腿長倍數),只在對角前腳沒動時用")]
    public float stepDistance = 0.2f;
    [Tooltip("一步花幾秒")]
    [Min(0.05f)] public float stepSeconds = 0.22f;
    [Tooltip("抬腳最高多高(腿長倍數)")]
    public float stepHeight = 0.3f;
    [Tooltip("落點往移動方向多踩多少:0 = 剛好踩在站好的位置,1 = 多踩一整步的移動量")]
    [Range(0f, 1.5f)] public float overshoot = 0.5f;
    [Tooltip("腳離站好的位置超過多少(腿長倍數,例如被瞬移、重生)就直接放過去")]
    public float snapDistance = 3f;

    [Header("腳掌角度")]
    [Tooltip("腳踩在後面、快要踩步時,腳跟抬起幾度(推地)")]
    [Range(0f, 45f)] public float pushOffHeelDegrees = 15f;
    [Tooltip("抬腳時腳底轉成朝後幾度(0 = 一直朝下)")]
    [Range(0f, 90f)] public float swingSoleBackDegrees = 60f;
    [Tooltip("抬腳時腳趾轉回原本方向的速度")]
    public float toeTurnSharpness = 12f;

    [Header("膝蓋方向(身體座標,x 依左右自動變號):往外、往上")]
    public Vector3 kneeDirection = new Vector3(1f, 0.7f, 0f);
    [Tooltip("膝蓋彎曲平面每秒最多轉幾度,避免膝蓋突然翻面")]
    public float maxBendPlaneTurnSpeed = 540f;

    [Header("爬牆、貼牆、在空中")]
    public bool tuckWhenNotGrounded = true;
    [Tooltip("收腿時腳掌的位置(從髖關節算,腿長倍數;x 往外、y 往上、z 往前)")]
    public Vector3 tuckOffset = new Vector3(0.45f, -0.45f, -0.55f);
    [Tooltip("收腿/放腿的速度")]
    public float tuckSharpness = 10f;

    [Header("除錯")]
    public bool logSteps = false;
    // Editor 模擬用(不 Play 時 Time.deltaTime 是 0);平常 0 = 用 Time.deltaTime
    [System.NonSerialized] public float simulateDeltaTime = 0f;

    struct Leg
    {
        public Transform upper, lower;
        public float side;               // 左 -1、右 +1
        public float l1, l2;
        public Vector3 footLocal;         // 腳掌中心在小腿座標裡的位置(IK 終點)
        public Vector3 toeLocal;          // 腳趾方向(腳掌中心 → 腳趾尖)在小腿座標裡
        public Vector3 restToeBody;       // 原始姿勢腳趾方向(身體座標,水平)
        public float soleBelowCenter;     // 腳掌中心比腳底高多少(世界單位)
        public Vector3 upperAlongLocal, upperNormalLocal;
        public Vector3 lowerAlongLocal, lowerNormalLocal;
        public Vector3 bendNormal;
        public bool hasNormal;

        public Vector3 foot;              // 腳掌中心現在的位置(世界)
        public Vector3 toeWorld;          // 腳趾現在朝哪(世界,水平)
        public bool planted;              // 腳掌踩在地上(不是收腿)
        public bool stepping;
        public float stepT;
        public Vector3 stepFrom;
        public float curl;                // 腳掌往後翻幾度(腳跟抬起 / 腳底朝後)
        public float curlAtStepStart;
        public bool pairRequest;          // 對角前腳剛擺動:等另一隻後腳落地就踩(一次擺動只踩一步)
        public float lastPairAt;          // 對角前腳上次擺動的時間
    }

    // 腳掌形狀:位置存成小腿座標(之後轉動髖骨也不受影響);腳趾方向存身體座標(原始姿勢)
    struct FootShape { public Vector3 centerLocal, toeLocal, restToeBody; public float soleBelowCenter; public bool ok; }

    Leg left, right;
    bool ready;
    float reach = 0.04f;
    Vector3 lastBodyPos;
    Vector3 velocity;                     // 身體水平速度(平滑過)
    bool prevLeftFrontGrab, prevRightFrontGrab;
    LizardPoseDriver front;
    int prevLeftSwing, prevRightSwing;

    void Start()
    {
        if (locomotion == null) locomotion = FindFirstObjectByType<LizardLocomotion>();
        if (skin == null)
        {
            var pd = GetComponent<LizardPoseDriver>();
            if (pd != null) skin = pd.skin;
        }
        if (leftUpper == null || leftLower == null || rightUpper == null || rightLower == null)
        {
            Debug.LogWarning("[HindLegs] 後腿骨頭沒有指定,不驅動後腿", this);
            return;
        }
        // 腳掌形狀要在轉動髖骨之前量(原始姿勢腳底朝下、腳趾方向是模型原本的方向)
        MeasureFeet(out FootShape fl, out FootShape fr);
        if (symmetrizeHips) SymmetrizeHips();
        left = MakeLeg(leftUpper, leftLower, -1f, fl);
        right = MakeLeg(rightUpper, rightLower, 1f, fr);
        reach = Mathf.Max(1e-4f, (left.l1 + left.l2 + right.l1 + right.l2) * 0.5f);
        InitFoot(ref left);
        InitFoot(ref right);
        lastBodyPos = transform.position;
        front = GetComponent<LizardPoseDriver>();
        if (front != null) { prevLeftSwing = front.LeftSwingCount; prevRightSwing = front.RightSwingCount; }
        left.lastPairAt = right.lastPairAt = Time.time;
        ready = true;
        Debug.Log($"[HindLegs] 後腿啟動:腿長 {reach:F4}(左 {left.l1:F4}+{left.l2:F4},右 {right.l1:F4}+{right.l2:F4})," +
                  $"腳掌中心離腳底 {left.soleBelowCenter:F4}/{right.soleBelowCenter:F4},腳趾方向 左{left.restToeBody:F2} 右{right.restToeBody:F2}", this);
    }

    void InitFoot(ref Leg leg)
    {
        leg.foot = Home(ref leg);
        leg.toeWorld = transform.rotation * leg.restToeBody;
        leg.planted = true;
    }

    // 和 LizardPoseDriver 的肩膀對稱一樣:兩邊髖關節以身體中線左右對稱,高度、前後取平均
    void SymmetrizeHips()
    {
        Transform lp = leftUpper.parent, rp = rightUpper.parent;
        if (lp == null || rp == null) return;
        Vector3 l = transform.InverseTransformPoint(leftUpper.position);
        Vector3 r = transform.InverseTransformPoint(rightUpper.position);
        float cx = (transform.InverseTransformPoint(lp.position).x + transform.InverseTransformPoint(rp.position).x) * 0.5f;
        float halfW = (Mathf.Abs(l.x - cx) + Mathf.Abs(r.x - cx)) * 0.5f;
        float y = (l.y + r.y) * 0.5f, z = (l.z + r.z) * 0.5f;
        RotateParent(lp, leftUpper, transform.TransformPoint(new Vector3(cx - halfW, y, z)));
        RotateParent(rp, rightUpper, transform.TransformPoint(new Vector3(cx + halfW, y, z)));
    }

    static void RotateParent(Transform parent, Transform child, Vector3 target)
    {
        Vector3 from = child.position - parent.position;
        Vector3 to = target - parent.position;
        if (from.sqrMagnitude < 1e-12f || to.sqrMagnitude < 1e-12f) return;
        parent.rotation = Quaternion.FromToRotation(from, to) * parent.rotation;
    }

    // 量兩隻腳掌(轉成小腿座標存起來,之後轉動髖骨也不受影響)
    void MeasureFeet(out FootShape fl, out FootShape fr)
    {
        fl = fr = default;
        if (skin == null || skin.sharedMesh == null) return;
        var baked = new Mesh();
        skin.BakeMesh(baked, true);
        var verts = baked.vertices;
        var weights = skin.sharedMesh.boneWeights;
        Matrix4x4 m = skin.transform.localToWorldMatrix;
        fl = MeasureFoot(leftLower, verts, weights, m);
        fr = MeasureFoot(rightLower, verts, weights, m);
        Destroy(baked);
    }

    // 主要綁在小腿骨頭上的頂點:離骨頭起點 45% 以外 = 腳掌(平均 = 腳掌中心),85% 以外 = 腳趾尖
    FootShape MeasureFoot(Transform bone, Vector3[] verts, BoneWeight[] weights, Matrix4x4 m)
    {
        var f = new FootShape();
        int idx = System.Array.IndexOf(skin.bones, bone);
        if (idx < 0) return f;
        Vector3 origin = bone.position;
        float maxD = 0f;
        for (int i = 0; i < verts.Length; i++)
            if (weights[i].boneIndex0 == idx && weights[i].weight0 > 0.5f)
                maxD = Mathf.Max(maxD, (m.MultiplyPoint3x4(verts[i]) - origin).magnitude);
        if (maxD <= 0f) return f;
        Vector3 sumC = Vector3.zero, sumT = Vector3.zero; int nC = 0, nT = 0;
        float minUp = float.MaxValue;
        Vector3 up = transform.up;
        for (int i = 0; i < verts.Length; i++)
        {
            if (weights[i].boneIndex0 != idx || weights[i].weight0 <= 0.5f) continue;
            Vector3 w = m.MultiplyPoint3x4(verts[i]);
            float d = (w - origin).magnitude;
            if (d >= maxD * 0.45f) { sumC += w; nC++; minUp = Mathf.Min(minUp, Vector3.Dot(w, up)); }
            if (d >= maxD * 0.85f) { sumT += w; nT++; }
        }
        if (nC == 0 || nT == 0) return f;
        Vector3 center = sumC / nC, toe = sumT / nT;
        f.centerLocal = bone.InverseTransformPoint(center);
        f.toeLocal = bone.InverseTransformPoint(toe);
        Vector3 dir = transform.InverseTransformDirection(toe - center);
        dir.y = 0f;
        f.restToeBody = dir.sqrMagnitude > 1e-10f ? dir.normalized : Vector3.forward;
        f.soleBelowCenter = Mathf.Max(0f, Vector3.Dot(center, up) - minUp);
        f.ok = true;
        return f;
    }

    Leg MakeLeg(Transform u, Transform l, float side, FootShape shape)
    {
        var leg = new Leg { upper = u, lower = l, side = side };
        if (shape.ok)
        {
            leg.footLocal = shape.centerLocal;
            leg.toeLocal = shape.toeLocal - shape.centerLocal;
            leg.restToeBody = shape.restToeBody;
            leg.soleBelowCenter = shape.soleBelowCenter;
        }
        else
        {
            Debug.LogWarning($"[HindLegs] 量不到 {l.name} 的腳掌,改用骨頭方向", this);
            leg.footLocal = l.InverseTransformPoint(l.position + l.up * 0.02f);
            leg.toeLocal = l.InverseTransformDirection(transform.forward);
            leg.restToeBody = Vector3.forward;
        }
        Vector3 foot = l.TransformPoint(leg.footLocal);
        leg.l1 = Vector3.Distance(u.position, l.position);
        leg.l2 = Vector3.Distance(l.position, foot);

        Vector3 ab = l.position - u.position;
        Vector3 bc = foot - l.position;
        Vector3 ac = foot - u.position;
        Vector3 restPole = ab - Vector3.Project(ab, ac);
        Vector3 n = Vector3.Cross(ac, restPole);
        if (n.sqrMagnitude < 1e-12f) n = Vector3.Cross(ac, Vector3.up);
        n.Normalize();
        leg.upperAlongLocal = u.InverseTransformDirection(ab.normalized);
        leg.upperNormalLocal = u.InverseTransformDirection(n);
        leg.lowerAlongLocal = l.InverseTransformDirection(bc.normalized);
        leg.lowerNormalLocal = l.InverseTransformDirection(n);
        return leg;
    }

    // 腳掌中心站好的位置(世界):髖關節往外、往前一點,高度 = 腳底貼地
    Vector3 Home(ref Leg leg)
    {
        Vector3 hip = transform.InverseTransformPoint(leg.upper.position);
        var local = new Vector3(hip.x + leg.side * homeOutward * reach, FootY(ref leg), hip.z + homeForward * reach);
        return ClampToReach(leg.upper.position, transform.TransformPoint(local));
    }

    // 腳掌中心的高度(身體座標;身體原點 y = 地面)
    float FootY(ref Leg leg)
    {
        float s = Mathf.Max(1e-6f, transform.lossyScale.y);
        return leg.soleBelowCenter / s + footLift * reach / s;
    }

    // 高度不變,水平方向拉回到腿伸得到的範圍
    Vector3 ClampToReach(Vector3 hip, Vector3 p)
    {
        float r = reach * maxReachFraction;
        Vector3 up = transform.up;
        float dy = Vector3.Dot(p - hip, up);
        Vector3 h = (p - hip) - up * dy;
        float maxH = Mathf.Sqrt(Mathf.Max(r * r - dy * dy, 0f));
        if (h.magnitude > maxH) p = hip + up * dy + (h.sqrMagnitude > 1e-12f ? h.normalized * maxH : Vector3.zero);
        return p;
    }

    Vector3 Tuck(ref Leg leg)
    {
        Vector3 hip = transform.InverseTransformPoint(leg.upper.position);
        var local = hip + new Vector3(leg.side * tuckOffset.x, tuckOffset.y, tuckOffset.z) * reach;
        local.y = Mathf.Max(local.y, FootY(ref leg));
        return transform.TransformPoint(local);
    }

    bool Grounded()
    {
        if (!tuckWhenNotGrounded || locomotion == null) return true;
        return !(locomotion.IsClimbing || locomotion.IsWallHolding || locomotion.IsAirborne);
    }

    void LateUpdate()
    {
        if (!ready) return;
        float dt = simulateDeltaTime > 0f ? simulateDeltaTime : Mathf.Max(Time.deltaTime, 1e-5f);

        // 身體水平速度(落點預測用)
        Vector3 v = (transform.position - lastBodyPos) / dt;
        v.y = 0f;
        lastBodyPos = transform.position;
        velocity = Vector3.Lerp(velocity, v, 1f - Mathf.Exp(-10f * dt));

        // 對角配對:前腳每擺動一次 → 對角後腳踩一步(左前 ↔ 右後)
        if (front != null && front.isActiveAndEnabled)
        {
            if (front.LeftSwingCount != prevLeftSwing) { prevLeftSwing = front.LeftSwingCount; right.pairRequest = true; right.lastPairAt = Time.time; }
            if (front.RightSwingCount != prevRightSwing) { prevRightSwing = front.RightSwingCount; left.pairRequest = true; left.lastPairAt = Time.time; }
        }
        else if (locomotion != null)
        {
            bool lf = locomotion.IsLeftGrabbing, rf = locomotion.IsRightGrabbing;
            if (prevLeftFrontGrab && !lf) { right.pairRequest = true; right.lastPairAt = Time.time; }
            if (prevRightFrontGrab && !rf) { left.pairRequest = true; left.lastPairAt = Time.time; }
            prevLeftFrontGrab = lf; prevRightFrontGrab = rf;
        }

        bool grounded = Grounded();
        UpdateLeg(ref left, right.stepping, grounded, dt);
        UpdateLeg(ref right, left.stepping, grounded, dt);

        Solve(ref left, dt);
        Solve(ref right, dt);
    }

    void UpdateLeg(ref Leg leg, bool otherStepping, bool grounded, float dt)
    {
        Vector3 bodyToe = transform.rotation * leg.restToeBody;
        if (!grounded)
        {
            // 收腿:平滑移到身體下面;落地後從這裡踩回站姿
            leg.stepping = false;
            leg.planted = false;
            leg.pairRequest = false;
            float k = 1f - Mathf.Exp(-tuckSharpness * dt);
            leg.foot = Vector3.Lerp(leg.foot, Tuck(ref leg), k);
            leg.toeWorld = Vector3.Slerp(leg.toeWorld, bodyToe, k);
            leg.curl = Mathf.Lerp(leg.curl, swingSoleBackDegrees * 0.5f, k);
            return;
        }

        Vector3 home = Home(ref leg);
        Vector3 d = leg.foot - home; d.y = 0f;
        float dist = d.magnitude / reach;

        if (dist > snapDistance)
        {
            leg.foot = home; leg.toeWorld = bodyToe; leg.curl = 0f;
            leg.planted = true; leg.stepping = false; leg.pairRequest = false;
            return;
        }

        if (!leg.stepping)
        {
            bool fallback = fallbackAfterSeconds > 0f && Time.time - leg.lastPairAt > fallbackAfterSeconds;   // 對角前腳一陣子沒動:自己看距離
            bool need = !leg.planted                                  // 剛從爬牆/空中回到地面
                     || (leg.pairRequest && dist >= pairedStepDistance)
                     || (fallback && dist > stepDistance);
            if (leg.pairRequest && pairedStepDistance > 0f && dist < pairedStepDistance) leg.pairRequest = false;   // 已經在站位上,這次不用踩
            // 一次只抬一隻後腳(要踩的那步先留著,等另一隻落地)
            if (need && !otherStepping)
            {
                leg.stepping = true;
                leg.stepT = 0f;
                leg.stepFrom = leg.foot;
                leg.curlAtStepStart = leg.curl;
                if (logSteps) Debug.Log($"[HindLegs] {(leg.side < 0 ? "左" : "右")}後腳踩步 離站位 {dist:F2} 腿長{(leg.pairRequest ? "(對角前腳擺動)" : "(自己補步)")}", this);
                leg.pairRequest = false;
            }
        }

        if (leg.stepping)
        {
            leg.stepT += dt;
            float p = Mathf.Clamp01(leg.stepT / stepSeconds);
            // 落點跟著身體移動重算:站好的位置 + 往移動方向多踩一點,但不超過腿伸得到的範圍
            Vector3 to = ClampToReach(leg.upper.position, home + velocity * (stepSeconds * overshoot));

            float e = p * p * (3f - 2f * p);
            Vector3 pos = Vector3.Lerp(leg.stepFrom, to, e);
            pos += transform.up * (Mathf.Sin(p * Mathf.PI) * stepHeight * reach);
            leg.foot = pos;
            // 腳底:抬起時轉成朝後(前 35% 轉過去),往前擺時慢慢放平,落地時朝下
            float bump = p < 0.35f ? Mathf.SmoothStep(0f, 1f, p / 0.35f) : 1f - Mathf.SmoothStep(0f, 1f, (p - 0.35f) / 0.65f);
            leg.curl = Mathf.Lerp(leg.curlAtStepStart, 0f, p) + swingSoleBackDegrees * bump;
            // 腳趾:擺到前面時轉回原本的方向(相對身體)
            leg.toeWorld = Vector3.Slerp(leg.toeWorld, bodyToe, 1f - Mathf.Exp(-toeTurnSharpness * dt));
            if (p >= 1f) { leg.stepping = false; leg.planted = true; leg.foot = to; leg.curl = 0f; }
        }
        else
        {
            // 踩著不動;身體高度變了(上下坡)時腳掌高度跟著地面
            Vector3 local = transform.InverseTransformPoint(leg.foot);
            local.y = FootY(ref leg);
            // 身體走得比腳長還遠:腳掌在地上被拖著走,維持在伸直的極限(和前腳一樣),等對角前腳擺動才踩
            leg.foot = ClampToReach(leg.upper.position, transform.TransformPoint(local));
            // 推地:腳在站好的位置後面越遠,腳跟抬得越高
            float behind = Vector3.Dot(home - leg.foot, transform.forward) / (stepDistance * reach);
            leg.curl = pushOffHeelDegrees * Mathf.Clamp01(behind);
        }
    }

    void Solve(ref Leg leg, float dt)
    {
        Vector3 a = leg.upper.position;
        float l1 = leg.l1, l2 = leg.l2;
        Vector3 toT = leg.foot - a;
        float d = Mathf.Clamp(toT.magnitude, Mathf.Abs(l1 - l2) + 1e-5f, (l1 + l2) * 0.999f);
        Vector3 dir = toT.sqrMagnitude > 1e-12f ? toT.normalized : -transform.up;

        Vector3 pole = transform.rotation * new Vector3(kneeDirection.x * leg.side, kneeDirection.y, kneeDirection.z);
        Vector3 n = Vector3.Cross(dir, pole);
        if (n.sqrMagnitude < 1e-8f) n = leg.hasNormal ? leg.bendNormal : Vector3.Cross(dir, transform.forward);
        n.Normalize();
        if (leg.hasNormal)
            n = Vector3.RotateTowards(leg.bendNormal, n, maxBendPlaneTurnSpeed * Mathf.Deg2Rad * dt, 0f).normalized;
        n = (n - Vector3.Project(n, dir)).normalized;
        leg.bendNormal = n;
        leg.hasNormal = true;

        Vector3 perp = Vector3.Cross(n, dir);
        float cosA = Mathf.Clamp((l1 * l1 + d * d - l2 * l2) / (2f * l1 * d), -1f, 1f);
        float sinA = Mathf.Sqrt(1f - cosA * cosA);
        Vector3 knee = a + (dir * cosA + perp * sinA) * l1;
        Vector3 end = a + dir * d;

        leg.upper.rotation = Quaternion.LookRotation(knee - a, n)
                           * Quaternion.Inverse(Quaternion.LookRotation(leg.upperAlongLocal, leg.upperNormalLocal));

        // 小腿 + 腳掌:膝蓋 → 腳掌中心對齊,再繞這條線轉,讓腳趾朝 toeWorld
        Vector3 along = (end - knee).normalized;
        Quaternion r = Quaternion.LookRotation(along, n)
                     * Quaternion.Inverse(Quaternion.LookRotation(leg.lowerAlongLocal, leg.lowerNormalLocal));
        Vector3 curToe = Vector3.ProjectOnPlane(r * leg.toeLocal, along);
        Vector3 wantToe = Vector3.ProjectOnPlane(leg.toeWorld, along);
        if (curToe.sqrMagnitude > 1e-8f && wantToe.sqrMagnitude > 1e-8f)
            r = Quaternion.AngleAxis(Vector3.SignedAngle(curToe, wantToe, along), along) * r;
        // 腳跟抬起 / 腳底朝後:繞膝蓋往後翻(轉軸 = 身體右方,腳底的下方轉向後方)
        if (Mathf.Abs(leg.curl) > 0.01f)
        {
            r = Quaternion.AngleAxis(leg.curl, transform.right) * r;
        }
        leg.lower.rotation = r;
    }
}
