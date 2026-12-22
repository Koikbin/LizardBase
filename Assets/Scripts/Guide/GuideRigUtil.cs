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

    // ---------- 避開地面和牆(面板、按鈕不要埋進地裡或牆裡)----------

    static Transform playerRoot;

    public static bool IsPlayer(Collider c)
    {
        if (playerRoot == null)
        {
            var loco = Object.FindFirstObjectByType<LizardLocomotion>();
            if (loco != null) playerRoot = loco.transform.root;
        }
        var rig = FindRig();
        Transform t = c.transform;
        return (playerRoot != null && t.IsChildOf(playerRoot)) || (rig != null && t.IsChildOf(rig.transform.root));
    }

    // 從 from 往 dir 看,最近的牆/地(不含玩家自己、不含 Trigger)多遠;沒擋到 = maxDistance
    public static float ClearDistance(Vector3 from, Vector3 dir, float maxDistance)
    {
        if (dir.sqrMagnitude < 1e-8f || maxDistance <= 0f) return maxDistance;
        float best = maxDistance;
        var hits = Physics.RaycastAll(from, dir.normalized, maxDistance, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
        foreach (var h in hits)
            if (h.distance < best && !IsPlayer(h.collider)) best = h.distance;
        return best;
    }

    // 從 (point.x, fromY, point.z) 往下找地面高度;找不到 = false
    public static bool GroundHeight(Vector3 point, float fromY, float searchDown, out float groundY)
    {
        groundY = 0f;
        Vector3 start = new Vector3(point.x, fromY, point.z);
        float best = float.MaxValue;
        var hits = Physics.RaycastAll(start, Vector3.down, searchDown, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
        foreach (var h in hits)
            if (h.distance < best && !IsPlayer(h.collider)) { best = h.distance; groundY = h.point.y; }
        return best < float.MaxValue;
    }

    // 把世界座標的點往上抬,讓它離下方地面至少 clearance(世界公尺)。從 eyeY 高度往下找地面。
    // radius > 0 = 地面凹凸不平:在點周圍一圈(半徑 radius)多取幾個點,取最高的地面
    public static Vector3 KeepAboveGround(Vector3 point, float eyeY, float clearance, float radius = 0f)
    {
        // 從眼睛上方一點開始找:前面是上坡時,點正上方的地面可能比眼睛還高(原本從眼睛高度往下找會穿過地面,找到下一層或找不到)
        float fromY = Mathf.Max(point.y, eyeY) + Mathf.Max(0.01f, clearance * 2f);
        float search = fromY - point.y + clearance + 1f;
        float top = float.MinValue;
        int n = radius > 0f ? 9 : 1;
        for (int i = 0; i < n; i++)
        {
            Vector3 q = point;
            if (i > 0)
            {
                float a = (i - 1) * Mathf.PI * 0.25f;
                q += new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a)) * radius;
            }
            if (GroundHeight(q, fromY, search, out float gy) && gy > top) top = gy;
        }
        if (top > float.MinValue && point.y < top + clearance) point.y = top + clearance;
        return point;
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
