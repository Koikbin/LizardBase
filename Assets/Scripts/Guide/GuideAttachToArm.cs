using UnityEngine;

// 讓按鈕浮在手臂上方(像手錶):每幀放在手把錨點的正上方、往手肘方向挪一點,正面朝向眼睛。
// 用 GuidePokeButton 的 Manual 擺位;同一隻手的碰觸要關掉(GuidePokeButton.Accept Left/Right Hand),
// 不然戴著按鈕的那隻手永遠在按鈕旁邊。
// 位置用 TrackingSpace 本地座標(實際公尺),玩家縮放 / 膨脹時自動跟著變大。
[DefaultExecutionOrder(-50)]   // 比 GuidePokeButton 早:這一幀先擺好位置,再判斷有沒有碰到
public class GuideAttachToArm : MonoBehaviour
{
    public enum Arm { Left, Right }

    public Arm arm = Arm.Left;
    [Tooltip("在手把錨點正上方幾公尺(世界的上方,手腕怎麼轉都一樣)")]
    public float upMeters = 0.07f;
    [Tooltip("往手肘方向挪幾公尺(沿手把的反方向、水平)")]
    public float towardElbowMeters = 0.1f;
    [Tooltip("位置跟隨的平滑時間(秒),0 = 完全貼著")]
    [Min(0f)] public float smoothTime = 0.05f;

    [Header("留空 = 從場景裡的 OVRCameraRig 讀")]
    public OVRCameraRig rig;

    Vector3 velocity;
    bool placed;

    void OnEnable() { placed = false; }

    void Update()
    {
        if (rig == null) rig = GuideRigUtil.FindRig();
        var space = GuideRigUtil.ResolveTrackingSpace(null, rig);
        var head = GuideRigUtil.ResolveHead(null, rig);
        var hand = GuideRigUtil.ResolveHand(null, rig, arm == Arm.Left);
        if (space == null || head == null || hand == null) return;

        if (transform.parent != space)
        {
            transform.SetParent(space, false);
            placed = false;
        }

        // 全部在 TrackingSpace 本地(實際公尺)
        Vector3 handPos = space.InverseTransformPoint(hand.position);
        Vector3 fwd = space.InverseTransformDirection(hand.forward);
        fwd.y = 0f;
        fwd = fwd.sqrMagnitude > 1e-6f ? fwd.normalized : Vector3.forward;
        Vector3 goal = handPos + Vector3.up * upMeters - fwd * towardElbowMeters;

        Vector3 pos = !placed || smoothTime <= 0f ? goal : Vector3.SmoothDamp(transform.localPosition, goal, ref velocity, smoothTime);
        placed = true;
        transform.localPosition = pos;

        // 正面(-Z)朝眼睛
        Vector3 headPos = space.InverseTransformPoint(head.position);
        Vector3 toButton = pos - headPos;
        if (toButton.sqrMagnitude > 1e-6f) transform.localRotation = Quaternion.LookRotation(toButton, Vector3.up);
        transform.localScale = Vector3.one;
    }
}
