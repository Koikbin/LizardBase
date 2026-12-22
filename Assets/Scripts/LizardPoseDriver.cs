using UnityEngine;

// 讓蜥蜴模型跟著玩家動:頭跟著頭盔轉,前腳(兩段 IK)跟著手把伸。
// 掛在 LizardBody 上。在 LizardBodyFollow 擺好身體之後、LizardMirrorWalls 同步鏡像之前執行。
// 玩家手臂比蜥蜴前腳長很多,所以手的位置會換算:
//   水平:相對肩膀的偏移乘上(腳長 / 手臂長)
//   垂直:手在地面 → 腳在地面;手在肩膀高度 → 腳在蜥蜴肩膀高度
[DefaultExecutionOrder(50)]
public class LizardPoseDriver : MonoBehaviour
{
    [Header("玩家")]
    public Transform head;        // CenterEyeAnchor
    public Transform leftHand;    // LeftHandAnchor
    public Transform rightHand;   // RightHandAnchor
    public Transform rig;         // OVRCameraRig(讀縮放,把真實公尺換成場景單位)

    [Header("頭")]
    public Transform neckBone;
    public Transform headBone;
    [Range(0f, 1f), Tooltip("轉頭時脖子負責的比例,其餘由頭負責")]
    public float neckShare = 0.4f;
    public float maxYaw = 70f;
    public float maxPitchUp = 35f;
    public float maxPitchDown = 45f;
    [Tooltip("左右歪頭最多幾度")]
    public float maxRoll = 40f;
    [Tooltip("中立修正:原始姿勢的頭不是朝正前方時,補多少度才會朝正前方(左右,往右為正)")]
    public float headYawOffset = 0f;
    [Tooltip("中立修正:上下,往下為正")]
    public float headPitchOffset = 0f;
    [Tooltip("中立修正:歪頭,往左歪為正(Unity z 軸)")]
    public float headRollOffset = 0f;
    [Tooltip("中立轉正(身體座標的旋轉,歐拉角)。有設定時取代上面三個修正值:\n由頭部網格的形狀算出,把頭的前後軸轉到正前方、上下軸轉到正上方")]
    public Vector3 headNeutralEuler = Vector3.zero;
    public bool useHeadNeutralEuler = false;

    [Header("前腳(上臂、前臂;腳掌尖)")]
    [Tooltip("上臂 = 從肩膀開始的那根骨頭(不是從胸口中心出發的鎖骨)")]
    public Transform leftUpper, leftLower;
    public Transform rightUpper, rightLower;
    [Tooltip("腳掌尖的骨頭;前臂是最後一根骨頭時留空,會從網格找出腳掌最遠的一端")]
    public Transform leftEnd, rightEnd;
    [Tooltip("用來找腳掌尖的網格")]
    public SkinnedMeshRenderer skin;

    [Header("真實身體的估計(公尺)")]
    public float realArmLength = 0.6f;
    public float realShoulderHalfWidth = 0.18f;
    public float realShoulderBelowEye = 0.22f;

    [Header("換算")]
    [Tooltip("水平方向放大倍率:1 = 依腳長/手臂長換算;想讓腳伸更遠就調大")]
    public float reachGain = 1.2f;
    [Tooltip("腳掌離地至少多高(場景單位),避免穿進地板")]
    public float footMinHeight = 0.005f;
    [Tooltip("跟上目標的速度,越大越快")]
    public float sharpness = 20f;

    [Tooltip("手掌的角度跟著手把轉(第一人稱的手是 1:1 跟著手把,倒影要一致)")]
    public bool followControllerRotation = true;

    [Header("自然範圍限制")]
    [Tooltip("手掌以「手掌朝下」為中心,左右最多扭幾度(蜥蜴沒有手腕,不能整圈轉)")]
    public float maxPalmTwist = 60f;
    [Tooltip("手掌角度跟上的速度,越大越快")]
    public float palmSharpness = 15f;
    [Tooltip("腳掌最多越過身體中線多少(腳長的比例);0 = 不能越過")]
    public float maxCrossMidline = 0.15f;
    [Tooltip("腳掌最高到肩膀上方多少(腳長的比例)")]
    public float maxRaiseAboveShoulder = 0.3f;
    [Tooltip("腳掌最多到肩膀後方多少(腳長的比例)")]
    public float maxBehindShoulder = 0.7f;
    [Tooltip("開始時把左右肩膀轉成對稱(原始姿勢一隻腳抬著,兩邊肩膀高度不同)")]
    public bool symmetrizeShoulders = true;

    [Header("踩地")]
    [Tooltip("讀手有沒有抓住地面:抓住時腳掌釘在地上,身體往前、手臂往後擺")]
    public LizardLocomotion locomotion;
    [Tooltip("踩地時腳最多伸到腳長的多少比例,超過就讓腳掌在地上被拖著走")]
    [Range(0.5f, 1f)] public float plantMaxReach = 0.97f;

    [Header("前腳踩步(2026-12-22:比照後腳,不在地上滑)")]
    [Tooltip("打勾 = 真實的手每碰一次地面(划一次),前腳就踩一步(畫弧線踩到手碰地的位置),整個划動期間腳掌釘著不滑、不再踩第二步。" +
             "不打勾 = 舊做法(腳掌跟著手在地上滑)")]
    public bool stepInsteadOfSlide = true;
    [Tooltip("一步花幾秒")]
    [Min(0.05f)] public float frontStepSeconds = 0.2f;
    [Tooltip("抬腳最高多高(前腳長倍數)")]
    public float frontStepHeight = 0.25f;

    // 真實的手每碰一次地面(划一次)就加 1。後腿(LizardHindLegs)看這個讓對角後腳跟著踩一步
    public int LeftSwingCount { get; private set; }
    public int RightSwingCount { get; private set; }
    void CountSwing(float side) { if (side < 0f) LeftSwingCount++; else RightSwingCount++; }

    [Header("跟著左前腳的飾品(手環)")]
    [Tooltip("2026-12-22:模型的手環(圓柱體.006、圓柱體.008)沒有綁骨頭,前腳動時留在原地。列在這裡的物件開始時記下和左前臂骨頭的相對位置,之後每幀跟著前臂")]
    public Transform[] leftForearmAttachments;
    Vector3[] attachPos;
    Quaternion[] attachRot;

    [Header("前腳左右開闊角度(2026-12-22:前腳不要朝後翻)")]
    [Tooltip("從肩膀看下去,腳掌的水平方向限制在「正前方」到「正側邊」之間。這是往側邊最多幾度(0 = 正前方,90 = 正側邊,超過 90 = 可以到後面)")]
    [Range(30f, 150f)] public float maxOutwardDegrees = 90f;
    [Tooltip("往身體內側最多幾度(負的方向,0 = 不能往內)")]
    [Range(0f, 60f)] public float maxInwardDegrees = 15f;

    [Header("手肘方向")]
    [Tooltip("手肘往哪裡彎(身體座標,x 會依左右自動變號):預設往外、稍微往上、往後,像蜥蜴前腳")]
    public Vector3 elbowDirection = new Vector3(1f, 0.3f, -0.5f);
    [Tooltip("彎曲平面每秒最多轉幾度,避免手肘突然翻到另一邊")]
    public float maxBendPlaneTurnSpeed = 540f;

    struct Leg
    {
        public Transform upper, lower, end;
        public Vector3 tipLocal;     // 沒有 end 骨頭時:腳掌尖在前臂座標裡的位置
        public float side;           // 左 -1、右 +1
        public float l1, l2;
        // 鎖住扭轉用:原始姿勢下「沿著骨頭的方向」和「彎曲平面的法線」在各自骨頭座標裡的方向
        public Vector3 upperAlongLocal, upperNormalLocal;
        public Vector3 lowerAlongLocal, lowerNormalLocal;
        public Vector3 lowerPalmUpLocal; // 原始姿勢下「手背朝上」在前臂座標裡的方向(前臂和手掌是同一根骨頭)
        public Vector3 bendNormal;   // 上一幀的彎曲平面法線(世界座標)
        public bool hasNormal;
        public Vector3 smoothTarget;
        public bool hasTarget;
        public bool planted;         // 腳掌釘在地上
        public Vector3 plantPos;     // 釘住的位置(世界座標)
        public Vector3 prevHandRel;  // 上一幀手相對身體的位置(身體座標)
        public Vector3 palmUp;       // 平滑過的手背方向(世界座標)
        public bool hasPalm;
        public bool stepping;        // 抓著地面時抬腳踩一步中
        public float stepT;
        public Vector3 stepFrom, stepTo;
    }

    Leg left, right;
    Quaternion neckRest, headRest;
    Quaternion smoothHeadDelta = Quaternion.identity;
    bool ready;

    void Start()
    {
        if (neckBone != null) neckRest = neckBone.localRotation;
        if (headBone != null) headRest = headBone.localRotation;
        RecordAttachments();   // 要在轉動鎖骨之前:記原始姿勢的相對位置
        if (symmetrizeShoulders) SymmetrizeShoulders();
        left = MakeLeg(leftUpper, leftLower, leftEnd, -1f);
        right = MakeLeg(rightUpper, rightLower, rightEnd, 1f);
        ready = true;
    }

    // 原始姿勢左右肩膀高度不同(一隻腳抬著),腳在地上能涵蓋的範圍就不同。
    // 轉動鎖骨(上臂的父骨頭),讓兩邊肩膀以身體中線左右對稱,高度、前後取兩邊平均
    void SymmetrizeShoulders()
    {
        if (leftUpper == null || rightUpper == null) return;
        Transform lc = leftUpper.parent, rc = rightUpper.parent;
        if (lc == null || rc == null) return;
        Vector3 l = transform.InverseTransformPoint(leftUpper.position);
        Vector3 r = transform.InverseTransformPoint(rightUpper.position);
        float cx = (transform.InverseTransformPoint(lc.position).x + transform.InverseTransformPoint(rc.position).x) * 0.5f;
        float halfW = (Mathf.Abs(l.x - cx) + Mathf.Abs(r.x - cx)) * 0.5f;
        float y = (l.y + r.y) * 0.5f, z = (l.z + r.z) * 0.5f;
        RotateClavicle(lc, leftUpper, transform.TransformPoint(new Vector3(cx - halfW, y, z)));
        RotateClavicle(rc, rightUpper, transform.TransformPoint(new Vector3(cx + halfW, y, z)));
    }

    static void RotateClavicle(Transform clavicle, Transform shoulder, Vector3 target)
    {
        Vector3 from = shoulder.position - clavicle.position;
        Vector3 to = target - clavicle.position;
        if (from.sqrMagnitude < 1e-12f || to.sqrMagnitude < 1e-12f) return;
        clavicle.rotation = Quaternion.FromToRotation(from, to) * clavicle.rotation;
    }

    Leg MakeLeg(Transform u, Transform l, Transform e, float side)
    {
        var leg = new Leg { upper = u, lower = l, end = e, side = side };
        if (u == null || l == null) return leg;
        Vector3 tip = e != null ? e.position : FindTip(l);
        leg.tipLocal = l.InverseTransformPoint(tip);
        leg.l1 = Vector3.Distance(u.position, l.position);
        leg.l2 = Vector3.Distance(l.position, tip);

        // 原始姿勢的彎曲平面:肩膀、手肘、腳掌尖三點
        Vector3 ab = l.position - u.position;
        Vector3 bc = tip - l.position;
        Vector3 ac = tip - u.position;
        Vector3 restPole = ab - Vector3.Project(ab, ac);
        Vector3 n = Vector3.Cross(ac, restPole);
        if (n.sqrMagnitude < 1e-12f) n = Vector3.Cross(ac, Vector3.up);
        n.Normalize();
        leg.upperAlongLocal = u.InverseTransformDirection(ab.normalized);
        leg.upperNormalLocal = u.InverseTransformDirection(n);
        leg.lowerAlongLocal = l.InverseTransformDirection(bc.normalized);
        leg.lowerNormalLocal = l.InverseTransformDirection(n);
        // 原始姿勢假設手掌朝下:手背朝上 = 身體的上方,扣掉沿著前臂的分量
        Vector3 up = transform.up - Vector3.Project(transform.up, bc);
        if (up.sqrMagnitude < 1e-10f) up = n;
        leg.lowerPalmUpLocal = l.InverseTransformDirection(up.normalized);
        return leg;
    }

    // 前臂是最後一根骨頭時,Unity 沒有骨頭末端的位置:
    // 取主要綁在這根骨頭上的頂點,離骨頭起點最遠的那一群的平均 = 腳掌尖
    Vector3 FindTip(Transform bone)
    {
        if (skin == null || skin.sharedMesh == null) return bone.position + bone.up * 0.02f;
        int idx = System.Array.IndexOf(skin.bones, bone);
        if (idx < 0) return bone.position + bone.up * 0.02f;
        var baked = new Mesh();
        skin.BakeMesh(baked, true);
        var verts = baked.vertices;
        var weights = skin.sharedMesh.boneWeights;
        Matrix4x4 m = skin.transform.localToWorldMatrix;
        Vector3 origin = bone.position;
        float maxD = 0f;
        for (int i = 0; i < verts.Length; i++)
            if (weights[i].boneIndex0 == idx && weights[i].weight0 > 0.5f)
                maxD = Mathf.Max(maxD, (m.MultiplyPoint3x4(verts[i]) - origin).magnitude);
        Vector3 sum = Vector3.zero; int n = 0;
        for (int i = 0; i < verts.Length; i++)
        {
            if (weights[i].boneIndex0 != idx || weights[i].weight0 <= 0.5f) continue;
            Vector3 w = m.MultiplyPoint3x4(verts[i]);
            if ((w - origin).magnitude >= maxD * 0.85f) { sum += w; n++; }
        }
        Destroy(baked);
        return n > 0 ? sum / n : bone.position + bone.up * 0.02f;
    }

    Vector3 TipPosition(Leg leg)
    {
        return leg.end != null ? leg.end.position : leg.lower.TransformPoint(leg.tipLocal);
    }

    void LateUpdate()
    {
        if (!ready || head == null) return;
        float t = 1f - Mathf.Exp(-sharpness * Time.deltaTime);
        DriveHead(t);
        float s = rig != null ? rig.lossyScale.x : 1f;
        DriveLeg(ref left, leftHand, -1f, s, t);
        DriveLeg(ref right, rightHand, 1f, s, t);
        FollowAttachments();
    }

    void RecordAttachments()
    {
        if (leftForearmAttachments == null || leftLower == null) return;
        int n = leftForearmAttachments.Length;
        attachPos = new Vector3[n];
        attachRot = new Quaternion[n];
        for (int i = 0; i < n; i++)
        {
            var a = leftForearmAttachments[i];
            if (a == null) continue;
            attachPos[i] = leftLower.InverseTransformPoint(a.position);
            attachRot[i] = Quaternion.Inverse(leftLower.rotation) * a.rotation;
        }
    }

    void FollowAttachments()
    {
        if (attachPos == null || leftLower == null) return;
        for (int i = 0; i < attachPos.Length; i++)
        {
            var a = leftForearmAttachments[i];
            if (a == null) continue;
            a.SetPositionAndRotation(leftLower.TransformPoint(attachPos[i]), leftLower.rotation * attachRot[i]);
        }
    }

    void DriveHead(float t)
    {
        if (neckBone == null || headBone == null) return;
        Quaternion body = transform.rotation;
        // 頭盔相對身體的方向 → 只取左右、上下
        Vector3 f = Quaternion.Inverse(body) * head.forward;
        float yaw = Mathf.Atan2(f.x, f.z) * Mathf.Rad2Deg;
        float pitch = -Mathf.Asin(Mathf.Clamp(f.y, -1f, 1f)) * Mathf.Rad2Deg; // 往下看為正
        yaw = Mathf.Clamp(yaw, -maxYaw, maxYaw);
        pitch = Mathf.Clamp(pitch, -maxPitchUp, maxPitchDown);
        // 歪頭:頭盔的右方往下 = 往右歪(Unity 的 z 軸轉動往右歪是負的)
        Vector3 r = Quaternion.Inverse(body) * head.right;
        float roll = Mathf.Clamp(Mathf.Asin(Mathf.Clamp(r.y, -1f, 1f)) * Mathf.Rad2Deg, -maxRoll, maxRoll);
        // 先套中立修正讓頭朝正前方,再套玩家的轉頭/點頭/歪頭 → 歪頭會繞著頭實際的前後軸
        Quaternion neutral = useHeadNeutralEuler
            ? Quaternion.Euler(headNeutralEuler)
            : Quaternion.Euler(0f, 0f, headRollOffset) * Quaternion.Euler(headPitchOffset, headYawOffset, 0f);
        Quaternion target = Quaternion.Euler(pitch, yaw, roll) * neutral;
        smoothHeadDelta = Quaternion.Slerp(smoothHeadDelta, target, t);

        // 先回到原本姿勢,再在身體座標裡加上轉動(脖子一部分,頭補剩下的)
        neckBone.localRotation = neckRest;
        headBone.localRotation = headRest;
        Quaternion neckDelta = Quaternion.Slerp(Quaternion.identity, smoothHeadDelta, neckShare);
        Quaternion headDelta = Quaternion.Slerp(Quaternion.identity, smoothHeadDelta, 1f - neckShare);
        neckBone.rotation = body * neckDelta * Quaternion.Inverse(body) * neckBone.rotation;
        headBone.rotation = body * headDelta * Quaternion.Inverse(body) * headBone.rotation;
    }

    void DriveLeg(ref Leg leg, Transform hand, float side, float s, float t)
    {
        if (leg.upper == null || hand == null) return;

        Quaternion body = transform.rotation;
        float groundY = transform.position.y;
        Vector3 shoulder = leg.upper.position;

        // 估計真實肩膀在場景裡的位置(跟著身體方向)
        Vector3 realShoulder = head.position + body * new Vector3(side * realShoulderHalfWidth, -realShoulderBelowEye, 0f) * s;
        Vector3 off = hand.position - realShoulder;

        float k = (leg.l1 + leg.l2) / Mathf.Max(realArmLength * s, 1e-4f) * reachGain;
        Vector3 target = shoulder + new Vector3(off.x, 0f, off.z) * k;

        // 垂直:地面對地面、肩膀對肩膀
        float realShoulderH = Mathf.Max(realShoulder.y - groundY, 1e-4f);
        float handH = hand.position.y - groundY;
        target.y = groundY + handH * ((shoulder.y - groundY) / realShoulderH);
        target.y = Mathf.Max(target.y, groundY + footMinHeight);

        // 踩地:手抓著地面時,腳掌在地上。
        //   手相對身體往後(在拉、身體往前)→ 腳掌不動,手臂以肩膀為軸往後擺
        //   手相對身體往前或往旁邊(手貼地滑回來)→ 腳掌跟著滑(依比例縮小)
        bool grabbing = locomotion != null && (side < 0f ? locomotion.IsLeftGrabbing : locomotion.IsRightGrabbing);
        Vector3 handRel = Quaternion.Inverse(body) * (hand.position - transform.position);
        float lift = 0f;
        if (grabbing)
        {
            Vector3 want = new Vector3(target.x, groundY + footMinHeight, target.z);
            float legLen = leg.l1 + leg.l2;
            if (!leg.planted)
            {
                leg.planted = true;
                Vector3 p = leg.hasTarget ? leg.smoothTarget : target;
                leg.plantPos = new Vector3(p.x, groundY + footMinHeight, p.z);
                if (stepInsteadOfSlide)
                {
                    // 真實的手每碰一次地面(划一次)= 前腳踩一步:從現在的位置畫弧線踩到手碰地的位置,之後整個划動都釘著不動
                    leg.stepping = true;
                    leg.stepT = 0f;
                    leg.stepFrom = leg.plantPos;
                    leg.stepTo = want;
                    CountSwing(side);
                }
            }
            else if (stepInsteadOfSlide)
            {
                if (leg.stepping)
                {
                    leg.stepT += Time.deltaTime;
                    float p = Mathf.Clamp01(leg.stepT / frontStepSeconds);
                    float e = p * p * (3f - 2f * p);
                    leg.plantPos = Vector3.Lerp(leg.stepFrom, leg.stepTo, e);
                    lift = Mathf.Sin(p * Mathf.PI) * frontStepHeight * legLen;
                    if (p >= 1f) leg.stepping = false;
                }
                // 不管遊戲裡走了多遠,這次划動不再踩第二步(太遠就被拖著走,見下面)
                leg.plantPos.y = groundY + footMinHeight;
            }
            else
            {
                Vector3 dRel = handRel - leg.prevHandRel;
                dRel.y = 0f;
                if (dRel.z < 0f) dRel.z = 0f;   // 往後拉的部分不動腳
                leg.plantPos += body * (dRel * k);
                leg.plantPos.y = groundY + footMinHeight;
            }
            // 身體走得比腳長還遠:腳掌在地上被拖著走,維持在伸直的極限
            float reach = (leg.l1 + leg.l2) * plantMaxReach;
            float dy = leg.plantPos.y - shoulder.y;
            float maxH = Mathf.Sqrt(Mathf.Max(reach * reach - dy * dy, 0f));
            Vector3 h = new Vector3(leg.plantPos.x - shoulder.x, 0f, leg.plantPos.z - shoulder.z);
            if (h.magnitude > maxH)
            {
                h = h.normalized * maxH;
                leg.plantPos = new Vector3(shoulder.x + h.x, leg.plantPos.y, shoulder.z + h.z);
            }
            target = leg.plantPos + Vector3.up * lift;
        }
        else
        {
            leg.planted = false;
            leg.stepping = false;
        }
        leg.prevHandRel = handRel;

        target = ClampToNaturalRange(target, shoulder, side, leg.l1 + leg.l2);
        // 踩著的腳掌被角度限制拉到側邊時,釘住的位置也跟著改,之後不會一直被拉回去
        if (leg.planted && !leg.stepping) leg.plantPos = new Vector3(target.x, leg.plantPos.y, target.z);

        if (!leg.hasTarget) { leg.smoothTarget = target; leg.hasTarget = true; }
        // 踩地時直接用釘住的位置(不平滑,腳才不會滑);抬腳時平滑移動
        leg.smoothTarget = leg.planted ? target : Vector3.Lerp(leg.smoothTarget, target, t);
        Vector3 pole = body * new Vector3(elbowDirection.x * side, elbowDirection.y, elbowDirection.z);
        SolveTwoBone(ref leg, leg.smoothTarget, pole, hand);
    }

    void SolveTwoBone(ref Leg leg, Vector3 target, Vector3 pole, Transform hand)
    {
        Vector3 a = leg.upper.position;
        float l1 = leg.l1, l2 = leg.l2;
        Vector3 toT = target - a;
        float d = Mathf.Clamp(toT.magnitude, Mathf.Abs(l1 - l2) + 1e-4f, (l1 + l2) * 0.999f);
        Vector3 dir = toT.sqrMagnitude > 1e-12f ? toT.normalized : transform.forward;

        // 彎曲平面的法線 = 伸出方向 × 手肘方向。伸出方向剛好對著手肘方向時算不出來 → 沿用上一幀
        Vector3 n = Vector3.Cross(dir, pole);
        if (n.sqrMagnitude < 1e-8f) n = leg.hasNormal ? leg.bendNormal : Vector3.Cross(dir, transform.up);
        n.Normalize();
        // 連續性:每幀只能轉一點點,手肘不會突然翻到另一邊
        if (leg.hasNormal)
            n = Vector3.RotateTowards(leg.bendNormal, n, maxBendPlaneTurnSpeed * Mathf.Deg2Rad * Time.deltaTime, 0f).normalized;
        // 法線要跟伸出方向垂直
        n = (n - Vector3.Project(n, dir)).normalized;
        leg.bendNormal = n;
        leg.hasNormal = true;

        // 手肘位置:在彎曲平面上,往手肘方向那一側
        Vector3 perp = Vector3.Cross(n, dir);
        float cosA = Mathf.Clamp((l1 * l1 + d * d - l2 * l2) / (2f * l1 * d), -1f, 1f);
        float sinA = Mathf.Sqrt(1f - cosA * cosA);
        Vector3 elbow = a + (dir * cosA + perp * sinA) * l1;
        Vector3 end = a + dir * d;

        // 直接指定骨頭方向:「沿著骨頭」對齊新方向,同時「彎曲平面法線」對齊 n → 扭轉固定,不會繞軸亂轉
        leg.upper.rotation = Quaternion.LookRotation(elbow - a, n)
                           * Quaternion.Inverse(Quaternion.LookRotation(leg.upperAlongLocal, leg.upperNormalLocal));
        // 前臂(含手掌):手背朝向跟著手把(和第一人稱的手一致);
        // 手把的手背方向剛好跟前臂平行、算不出來時,才用「手掌朝下」的規則
        Vector3 along = (end - elbow).normalized;
        Vector3 natural = PalmUp(along);
        Vector3 palmUp = natural;
        if (followControllerRotation && hand != null)
        {
            Vector3 hu = hand.up - Vector3.Project(hand.up, along);
            if (hu.sqrMagnitude > 1e-6f)
            {
                // 以「手掌朝下」為中心,扭轉角度限制在 ±maxPalmTwist
                float twist = Vector3.SignedAngle(natural, hu.normalized, along);
                twist = Mathf.Clamp(twist, -maxPalmTwist, maxPalmTwist);
                float w = Mathf.InverseLerp(0.05f, 0.3f, hu.magnitude);   // 手背方向跟前臂快平行時,少跟一點
                palmUp = Quaternion.AngleAxis(twist * w, along) * natural;
            }
        }
        // 平滑:手掌角度不會瞬間跳
        if (!leg.hasPalm) { leg.palmUp = palmUp; leg.hasPalm = true; }
        leg.palmUp = Vector3.Slerp(leg.palmUp, palmUp, 1f - Mathf.Exp(-palmSharpness * Time.deltaTime));
        palmUp = leg.palmUp - Vector3.Project(leg.palmUp, along);
        if (palmUp.sqrMagnitude < 1e-8f) palmUp = natural;
        leg.lower.rotation = Quaternion.LookRotation(along, palmUp.normalized)
                           * Quaternion.Inverse(Quaternion.LookRotation(leg.lowerAlongLocal, leg.lowerPalmUpLocal));
    }

    // 腳掌只能在蜥蜴前腳做得到的範圍裡:不越過身體中線、不舉過頭、不往後翻到背上
    Vector3 ClampToNaturalRange(Vector3 target, Vector3 shoulder, float side, float reach)
    {
        Vector3 t = transform.InverseTransformPoint(target);
        Vector3 sh = transform.InverseTransformPoint(shoulder);
        float minSideX = -maxCrossMidline * reach;            // 往自己這一側為正
        if (t.x * side < minSideX) t.x = minSideX * side;
        // 水平角度:0 = 正前方、90 = 正側邊(往外)、負 = 往內。限制在 -maxInward ~ maxOutward,腳掌不會跑到肩膀後面讓手臂往後翻
        float hx = (t.x - sh.x) * side, hz = t.z - sh.z;
        float hr = Mathf.Sqrt(hx * hx + hz * hz);
        if (hr > 1e-5f)
        {
            float ang = Mathf.Atan2(hx, hz) * Mathf.Rad2Deg;
            float clamped = Mathf.Clamp(ang, -maxInwardDegrees, maxOutwardDegrees);
            if (!Mathf.Approximately(clamped, ang))
            {
                float a = clamped * Mathf.Deg2Rad;
                t.x = sh.x + side * hr * Mathf.Sin(a);
                t.z = sh.z + hr * Mathf.Cos(a);
            }
        }
        t.y = Mathf.Min(t.y, sh.y + maxRaiseAboveShoulder * reach);
        t.z = Mathf.Max(t.z, sh.z - maxBehindShoulder * reach);
        return transform.TransformPoint(t);
    }

    // 手背應該朝哪裡:平常朝上;前臂快要垂直時,改成手掌朝前(往上舉)或朝後(往下垂),避免算不出來
    Vector3 PalmUp(Vector3 along)
    {
        Vector3 up = transform.up;
        float v = Vector3.Dot(along, up);
        Vector3 vertical = -transform.forward * Mathf.Sign(v);
        float w = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.7f, 0.95f, Mathf.Abs(v)));
        Vector3 desired = Vector3.Lerp(up, vertical, w);
        desired -= Vector3.Project(desired, along);
        if (desired.sqrMagnitude < 1e-8f) desired = transform.right;
        return desired.normalized;
    }
}
