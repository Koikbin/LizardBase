using UnityEngine;

// 讓蜥蜴身體跟著玩家:掛在 Player 底下的空物件上。
// 每幀把這個物件放到頭的正下方(地面高度),身體方向慢慢轉向頭的水平朝向。
// 底下的模型要先擺正:頭朝 +Z、腳底在 y=0,原點(= 鏡頭正下方)放在肩膀上方,
// 低頭才看得到前腳和胸口;背部要比鏡頭低,鏡頭才不會在模型裡面。
public class LizardBodyFollow : MonoBehaviour
{
    public Transform head;     // CenterEyeAnchor
    public Transform ground;   // Player(CharacterController 底部大約在這裡)
    public float groundOffset = 0f;

    [Tooltip("頭和身體方向差超過這個角度,身體才開始轉;低頭看自己時身體不會跟著晃")]
    public float yawDeadZone = 60f;
    [Tooltip("身體追上頭方向的速度,越大越快")]
    public float turnSharpness = 6f;

    [Header("身體中軸跟著真實的上半身(2026-12-22)")]
    [Tooltip("打勾 = 用兩隻手的位置估計胸口朝向(兩手中點在頭的哪個方向、兩手連線的垂直方向),和頭的方向混合當身體中軸;" +
             "身體轉向右邊時蜥蜴跟著轉,不用等頭轉超過 Yaw Dead Zone。手追蹤不到、手在身後或兩手太近時只看頭")]
    public bool followTorso = true;
    [Tooltip("讀手的位置(留空 = 自動找)")]
    public LizardLocomotion locomotion;
    [Tooltip("胸口朝向裡手佔幾成(其餘看頭)")]
    [Range(0f, 1f)] public float handsWeight = 0.7f;
    [Tooltip("身體中軸和估計的胸口朝向差超過幾度才轉")]
    public float torsoDeadZone = 8f;
    [Tooltip("跟上胸口朝向的速度")]
    public float torsoTurnSharpness = 5f;
    [Tooltip("胸口朝向的平滑時間(秒),爬行時兩手一前一後會晃,越大越穩")]
    public float torsoSmoothTime = 0.35f;
    [Tooltip("兩手至少要分開幾公尺(實際公尺)才用手估計")]
    public float minHandsApart = 0.15f;

    [Tooltip("執行時縮到 0 的骨頭(例如頭),避免鏡頭在模型裡面擋住視線;編輯器裡不受影響")]
    public Transform[] hideBones;

    float bodyYaw;
    bool initialized;
    float handsYaw, handsYawVel, handsBlend;
    bool hasHandsYaw;
    Vector3[] savedScales;

    void OnEnable()
    {
        if (hideBones == null) return;
        savedScales = new Vector3[hideBones.Length];
        for (int i = 0; i < hideBones.Length; i++)
        {
            if (hideBones[i] == null) continue;
            savedScales[i] = hideBones[i].localScale;
            hideBones[i].localScale = Vector3.one * 0.001f;
        }
    }

    void OnDisable()
    {
        if (hideBones == null || savedScales == null) return;
        for (int i = 0; i < hideBones.Length && i < savedScales.Length; i++)
            if (hideBones[i] != null) hideBones[i].localScale = savedScales[i];
    }

    void LateUpdate()
    {
        if (head == null || ground == null) return;

        float headYaw = HeadYaw();
        if (!initialized) { bodyYaw = headYaw; initialized = true; }

        if (followTorso)
        {
            // 胸口朝向 = 頭和兩手估計的混合;手不可靠時慢慢退回只看頭
            bool ok = TryHandsYaw(headYaw, out float raw);
            if (ok)
            {
                if (!hasHandsYaw) { handsYaw = raw; handsYawVel = 0f; hasHandsYaw = true; }
                handsYaw = Mathf.SmoothDampAngle(handsYaw, raw, ref handsYawVel, torsoSmoothTime);
            }
            handsBlend = Mathf.MoveTowards(handsBlend, ok ? 1f : 0f, Time.deltaTime * 2f);
            float torsoYaw = hasHandsYaw ? Mathf.LerpAngle(headYaw, handsYaw, handsWeight * handsBlend) : headYaw;
            float dT = Mathf.DeltaAngle(bodyYaw, torsoYaw);
            if (Mathf.Abs(dT) > torsoDeadZone)
                bodyYaw = Mathf.LerpAngle(bodyYaw, torsoYaw - Mathf.Sign(dT) * torsoDeadZone, 1f - Mathf.Exp(-torsoTurnSharpness * Time.deltaTime));
        }

        // 不管怎麼估,身體和頭最多差 Yaw Dead Zone(低頭還看得到前腳)
        float diff = Mathf.DeltaAngle(bodyYaw, headYaw);
        if (Mathf.Abs(diff) > yawDeadZone)
        {
            float target = headYaw - Mathf.Sign(diff) * yawDeadZone;
            bodyYaw = Mathf.LerpAngle(bodyYaw, target, 1f - Mathf.Exp(-turnSharpness * Time.deltaTime));
        }

        Vector3 p = head.position;
        transform.SetPositionAndRotation(
            new Vector3(p.x, ground.position.y + groundOffset, p.z),
            Quaternion.Euler(0f, bodyYaw, 0f));
    }

    // 用兩隻手估計胸口水平朝向:兩手中點在頭的哪個方向 + 兩手連線的垂直方向(往前那一邊)
    bool TryHandsYaw(float headYaw, out float yaw)
    {
        yaw = headYaw;
        if (locomotion == null) locomotion = FindFirstObjectByType<LizardLocomotion>();
        if (locomotion == null) return false;
        if (!locomotion.TryGetHand(true, out Vector3 l, out bool lt, out _) || !locomotion.TryGetHand(false, out Vector3 r, out bool rt, out _)) return false;
        if (!lt || !rt) return false;
        float s = head.parent != null ? head.parent.lossyScale.x : 1f;   // TrackingSpace 縮放:實際公尺 → 世界
        Vector3 headFwd = Quaternion.Euler(0f, headYaw, 0f) * Vector3.forward;

        Vector3 across = r - l; across.y = 0f;
        if (across.magnitude < minHandsApart * s) return false;
        Vector3 f2 = Vector3.Cross(across, Vector3.up).normalized;      // 兩手連線的垂直方向(右手在右 → 朝前)
        if (Vector3.Dot(f2, headFwd) < 0f) f2 = -f2;                     // 手交叉時以頭的方向為準

        Vector3 f1 = (l + r) * 0.5f - head.position; f1.y = 0f;          // 兩手中點的方向
        Vector3 f = f2;
        if (f1.magnitude > 0.1f * s && Vector3.Dot(f1.normalized, headFwd) > 0f) f = (f1.normalized + f2).normalized;
        if (Vector3.Dot(f, headFwd) < 0.2f) return false;                // 和頭差太多(超過約 78°),不採用
        yaw = Mathf.Atan2(f.x, f.z) * Mathf.Rad2Deg;
        return true;
    }

    // 頭的水平朝向。正低頭(或正抬頭)時 forward 幾乎垂直,改用頭的 up 方向判斷。
    float HeadYaw()
    {
        Vector3 f = Vector3.ProjectOnPlane(head.forward, Vector3.up);
        if (f.sqrMagnitude < 0.04f)
        {
            Vector3 u = Vector3.ProjectOnPlane(head.up, Vector3.up);
            f = head.forward.y < 0f ? u : -u;
        }
        return Mathf.Atan2(f.x, f.z) * Mathf.Rad2Deg;
    }
}
