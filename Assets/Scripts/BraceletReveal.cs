using UnityEngine;

// 蜥蜴右手的手環:玩家把手抬到眼前看時,兩個外環轉正(露出進度條);放下手就轉回去。
// 轉的角度和時間取自隊友 Blender 檔(LUV手.fbx)的動畫:1.625 秒,外環 A 轉 85.4°、外環 B 轉 150.4°,都繞環的中心軸(本地 Z)。
// 放在 LizardHand_R 上;手的位置用頭的本地座標判斷(會自動扣掉 OVRCameraRig 的縮放,單位等於頭盔追蹤的公尺)。
public class BraceletReveal : MonoBehaviour
{
    [Header("手環")]
    public Transform ringA;
    public Transform ringB;
    [Tooltip("轉正時外環 A 繞中心軸轉幾度(Blender:85.4)")]
    public float ringAAngle = 85.4f;
    [Tooltip("轉正時外環 B 繞中心軸轉幾度(Blender:150.4)")]
    public float ringBAngle = 150.4f;
    [Tooltip("轉正要幾秒(Blender:1.625)")]
    public float duration = 1.625f;

    [Header("抬手判定")]
    [Tooltip("頭(Main Camera);空白 = 自動找")]
    public Transform head;
    [Tooltip("手在視線中心幾度以內算「在看手」")]
    public float lookAngle = 40f;
    [Tooltip("放下的判定比抬起寬鬆多少度,避免在邊界來回抖")]
    public float lookAngleHysteresis = 10f;
    [Tooltip("手最多可以比頭低幾公尺(頭盔追蹤的公尺)")]
    public float maxBelowHead = 0.45f;
    [Tooltip("手離頭至少幾公尺,太近(貼臉)不算")]
    public float minDistance = 0.12f;

    [Header("目前狀態(唯讀)")]
    [Range(0f, 1f)] public float progress;   // 0 = 原位,1 = 轉正
    public bool raised;

    Quaternion restA, restB;

    void Awake()
    {
        if (ringA != null) restA = ringA.localRotation;
        if (ringB != null) restB = ringB.localRotation;
    }

    void Update()
    {
        if (head == null && Camera.main != null) head = Camera.main.transform;
        if (head != null) raised = IsLookingAtHand();

        float speed = duration > 0f ? 1f / duration : 100f;
        progress = Mathf.MoveTowards(progress, raised ? 1f : 0f, speed * Time.deltaTime);
        float eased = Mathf.SmoothStep(0f, 1f, progress);   // 跟 Blender 一樣慢慢起步、慢慢停

        if (ringA != null) ringA.localRotation = restA * Quaternion.AngleAxis(eased * ringAAngle, Vector3.forward);
        if (ringB != null) ringB.localRotation = restB * Quaternion.AngleAxis(eased * ringBAngle, Vector3.forward);
    }

    bool IsLookingAtHand()
    {
        Vector3 p = head.InverseTransformPoint(transform.position);   // 頭的本地座標 = 追蹤空間的公尺
        float dist = p.magnitude;
        if (dist < minDistance || p.z <= 0f) return false;
        if (p.y < -maxBelowHead) return false;
        float angle = Vector3.Angle(Vector3.forward, p);
        return angle < (raised ? lookAngle + lookAngleHysteresis : lookAngle);
    }
}
