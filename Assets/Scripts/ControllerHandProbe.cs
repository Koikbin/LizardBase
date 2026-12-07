using System.Text;
using UnityEngine;

// 量測用:握著手把時,Meta 推算的真實手掌在「手把座標」裡的位置和角度。
// 需要 OVRManager 的 Controller Driven Hand Poses = Conforming To Controller,
// 以及兩個放在 TrackingSpace 底下、有 OVRHand + OVRSkeleton(Update Root Pose 開啟)的物件。
// 每秒在 Console 印一行;量完把數字寫進第一人稱手的位置,這支腳本就可以拿掉。
public class ControllerHandProbe : MonoBehaviour
{
    public OVRSkeleton leftSkeleton, rightSkeleton;
    public Transform leftAnchor, rightAnchor;   // LeftHandAnchor / RightHandAnchor
    public float interval = 1f;

    float next;

    void Update()
    {
        if (Time.time < next) return;
        next = Time.time + interval;
        var sb = new StringBuilder("[HandProbe] ");
        Append(sb, "左", leftSkeleton, leftAnchor, true);
        sb.Append(" | ");
        Append(sb, "右", rightSkeleton, rightAnchor, false);
        Debug.Log(sb.ToString());
    }

    static void Append(StringBuilder sb, string label, OVRSkeleton sk, Transform anchor, bool isLeft)
    {
        sb.Append(label).Append(": ");
        if (sk == null || anchor == null) { sb.Append("未設定"); return; }
        if (!sk.IsInitialized || !sk.IsDataValid) { sb.Append("沒有資料(initialized=").Append(sk.IsInitialized).Append(" valid=").Append(sk.IsDataValid).Append(")"); return; }

        Transform palm = null, midProx = null, index = null, little = null;
        foreach (var b in sk.Bones)
        {
            switch (b.Id)
            {
                case OVRSkeleton.BoneId.XRHand_Palm: palm = b.Transform; break;
                case OVRSkeleton.BoneId.XRHand_MiddleProximal: midProx = b.Transform; break;
                case OVRSkeleton.BoneId.XRHand_IndexMetacarpal: index = b.Transform; break;
                case OVRSkeleton.BoneId.XRHand_LittleMetacarpal: little = b.Transform; break;
            }
        }
        if (palm == null || midProx == null || index == null || little == null) { sb.Append("找不到骨頭(骨架類型不是 XRHand?)"); return; }

        // 手指方向 = 手掌中心 → 中指根部;手背方向由食指、小指掌骨的左右關係決定
        Vector3 fwd = (midProx.position - palm.position).normalized;
        Vector3 across = index.position - little.position;
        Vector3 up = Vector3.Cross(fwd, across).normalized * (isLeft ? 1f : -1f);
        Quaternion palmRot = Quaternion.LookRotation(fwd, up);

        Vector3 localPos = anchor.InverseTransformPoint(palm.position);
        Quaternion localRot = Quaternion.Inverse(anchor.rotation) * palmRot;
        sb.Append("pos=").Append(localPos.ToString("F4"))
          .Append(" rotEuler=").Append(localRot.eulerAngles.ToString("F1"))
          .Append(" rotQ=").Append(localRot.ToString("F4"));
    }
}
