using UnityEngine;

/// 掛在手模型上(例如 FP_Hand_L / FP_Hand_R,它們是控制器 Anchor 的子物件)。
/// 控制器穿進 Tag = Climbable 的牆時,手模型停在牆面上,不跟著穿進去;
/// 控制器回到牆外,手模型就回到原本跟著控制器的位置。
/// 只改看得到的手模型,不影響 LizardLocomotion 的抓牆判斷。
public class HandSurfaceStop : MonoBehaviour
{
    [Tooltip("從哪裡往手的方向檢查(留空 = 自動找 CenterEyeAnchor)")]
    public Transform from;
    [Tooltip("只停在這個 Tag 的表面上")]
    public string surfaceTag = "Climbable";
    [Tooltip("偵測哪些圖層。預設 = 全部,但不含 Ignore Raycast(玩家在這層)")]
    public LayerMask mask = ~(1 << 2);
    [Tooltip("停在牆面外多遠(公尺,真實;會乘上玩家大小)")]
    [Min(0f)] public float surfaceOffset = 0.03f;
    [Tooltip("手模型移到停住位置 / 回到控制器的平滑時間(秒,0 = 立刻)")]
    [Min(0f)] public float smoothTime = 0.03f;

    Vector3 restLocalPos;
    Quaternion restLocalRot;
    Transform root;            // 玩家(檢查時跳過自己的碰撞體)
    Vector3 shownPos;
    Vector3 velocity;
    bool started;
    readonly RaycastHit[] hits = new RaycastHit[16];

    void Awake()
    {
        restLocalPos = transform.localPosition;
        restLocalRot = transform.localRotation;
        var loco = GetComponentInParent<LizardLocomotion>();
        root = loco != null ? loco.transform : transform.root;
    }

    // 用手(手部追蹤)時,LizardHandPose 每幀把手模型該在的位置交給這裡(取代「跟著手把錨點」),穿牆時一樣停在牆面
    bool hasOverride;
    Vector3 overridePos;
    Quaternion overrideRot;
    public void SetPoseOverride(Vector3 worldPos, Quaternion worldRot) { hasOverride = true; overridePos = worldPos; overrideRot = worldRot; }
    public void ClearPoseOverride() { hasOverride = false; }

    void OnDisable()
    {
        transform.localPosition = restLocalPos;
        transform.localRotation = restLocalRot;
        started = false;
    }

    void LateUpdate()
    {
        if (from == null)
        {
            var rig = GuideRigUtil.FindRig();
            if (rig != null) from = rig.centerEyeAnchor;
            if (from == null) return;
        }

        Transform anchor = transform.parent;
        Vector3 target = hasOverride ? overridePos : anchor != null ? anchor.TransformPoint(restLocalPos) : transform.position;
        float rigScale = from.parent != null ? from.parent.lossyScale.x : 1f;   // TrackingSpace 縮放 = 玩家大小(含膨脹)

        Vector3 origin = from.position;
        Vector3 delta = target - origin;
        float dist = delta.magnitude;
        if (dist > 1e-4f)
        {
            Vector3 dir = delta / dist;
            int count = Physics.RaycastNonAlloc(origin, dir, hits, dist, mask, QueryTriggerInteraction.Ignore);
            float best = float.MaxValue;
            for (int i = 0; i < count; i++)
            {
                var h = hits[i];
                if (h.collider == null || h.distance >= best) continue;
                if (root != null && h.collider.transform.IsChildOf(root)) continue;
                if (!h.collider.CompareTag(surfaceTag)) continue;
                best = h.distance;
                target = h.point + h.normal * (surfaceOffset * rigScale);
            }
        }

        if (!started) { shownPos = target; velocity = Vector3.zero; started = true; }
        // 用真實時間:選單打開時遊戲暫停(Time.timeScale = 0),用遊戲時間的話手會停在原地,跟真實的手對不上(2026-12-22)
        shownPos = smoothTime > 0f ? Vector3.SmoothDamp(shownPos, target, ref velocity, smoothTime, Mathf.Infinity, Time.unscaledDeltaTime) : target;
        transform.position = shownPos;
        if (hasOverride) transform.rotation = overrideRot;
        else if (anchor != null) transform.rotation = anchor.rotation * restLocalRot;
    }
}
