using UnityEngine;

// 引導系統共用:找玩家的 OVRCameraRig、頭、TrackingSpace、左右手把錨點。
// 各元件在 Inspector 手動指定的優先;沒指定才從場景裡的 OVRCameraRig 讀。
public static class GuideRigUtil
{
    static OVRCameraRig cachedRig;

    public static OVRCameraRig FindRig()
    {
        if (cachedRig == null) cachedRig = Object.FindFirstObjectByType<OVRCameraRig>();
        return cachedRig;
    }

    // TrackingSpace:頭和手把的父物件,lossyScale 就是 rig 縮放(實驗室是 0.25)
    public static Transform ResolveTrackingSpace(Transform manual, OVRCameraRig rig)
    {
        if (manual != null) return manual;
        if (rig == null) rig = FindRig();
        return rig != null ? rig.trackingSpace : null;
    }

    public static Transform ResolveHead(Transform manual, OVRCameraRig rig)
    {
        if (manual != null) return manual;
        if (rig == null) rig = FindRig();
        if (rig != null && rig.centerEyeAnchor != null) return rig.centerEyeAnchor;
        return Camera.main != null ? Camera.main.transform : null;
    }

    public static Transform ResolveHand(Transform manual, OVRCameraRig rig, bool left)
    {
        if (manual != null) return manual;
        if (rig == null) rig = FindRig();
        if (rig == null) return null;
        return left ? rig.leftHandAnchor : rig.rightHandAnchor;
    }

    // 只取水平方向(yaw),用在 TrackingSpace 的本地座標
    public static float LocalYaw(Transform t, Transform space)
    {
        Quaternion q = space != null ? Quaternion.Inverse(space.rotation) * t.rotation : t.rotation;
        Vector3 f = q * Vector3.forward;
        f.y = 0f;
        if (f.sqrMagnitude < 1e-6f) f = q * Vector3.up;   // 正上/正下看時用頭頂方向
        f.y = 0f;
        return f.sqrMagnitude < 1e-6f ? 0f : Mathf.Atan2(f.x, f.z) * Mathf.Rad2Deg;
    }

    public static Vector3 ToLocal(Transform space, Vector3 world) => space != null ? space.InverseTransformPoint(world) : world;

    public static void WarnIfNonUniform(Transform space, Object context, string who)
    {
        if (space == null) return;
        Vector3 s = space.lossyScale;
        if (Mathf.Abs(s.x - s.y) > 1e-4f || Mathf.Abs(s.x - s.z) > 1e-4f)
            Debug.LogWarning($"[Guide] {who}:TrackingSpace 的縮放不是等比例 {s},大小可能不對。", context);
    }
}
