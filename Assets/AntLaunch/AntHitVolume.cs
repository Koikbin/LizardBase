using System.Collections.Generic;
using UnityEngine;

// 螞蟻的受擊範圍,不用碰撞體(天敵身上不能有碰撞體,會擋到舌頭和爬行)。
// 沿著骨架:每根骨頭和它的上一層骨頭之間當成一段膠囊,半徑 radius。會跟著動畫和脖子轉動。
// AntSwarm 每幀用螞蟻的飛行線段檢查有沒有穿過任何一段膠囊;打中就呼叫 RegisterHit。
public class AntHitVolume : MonoBehaviour
{
    public static readonly List<AntHitVolume> All = new List<AntHitVolume>();

    [Tooltip("膠囊半徑(世界單位)")]
    public float radius = 0.04f;
    [Tooltip("用哪些骨頭。留空 = 自動抓子物件裡 SkinnedMeshRenderer 的骨頭;沒有骨頭就用所有子物件")]
    public Transform[] bones;

    public int HitCount { get; private set; }
    // 被螞蟻打中(打中的位置)
    public event System.Action<Vector3> AntHit;

    Transform[] points;
    int[] parentIndex;   // 上一層骨頭在 points 裡的索引,-1 = 沒有(只算一顆球)

    void OnEnable() { All.Add(this); }
    void OnDisable() { All.Remove(this); }

    void Awake()
    {
        var set = new List<Transform>();
        if (bones != null && bones.Length > 0) set.AddRange(bones);
        else
        {
            foreach (var smr in GetComponentsInChildren<SkinnedMeshRenderer>(true))
                foreach (var b in smr.bones)
                    if (b != null && !set.Contains(b)) set.Add(b);
            if (set.Count == 0)
                foreach (var t in GetComponentsInChildren<Transform>(true))
                    if (t != transform) set.Add(t);
        }
        points = set.ToArray();
        parentIndex = new int[points.Length];
        for (int i = 0; i < points.Length; i++)
        {
            parentIndex[i] = -1;
            for (Transform p = points[i].parent; p != null && p != transform.parent; p = p.parent)
            {
                int k = System.Array.IndexOf(points, p);
                if (k >= 0) { parentIndex[i] = k; break; }
            }
        }
        Debug.Log($"[AntLaunch] {name} 受擊範圍:{points.Length} 根骨頭,半徑 {radius}");
    }

    // 線段 a→b 有沒有穿過受擊範圍;有的話回傳最靠近 a 的打中位置
    public bool SegmentHit(Vector3 a, Vector3 b, out Vector3 hitPoint)
    {
        hitPoint = default;
        if (points == null || points.Length == 0) return false;
        float bestS = float.MaxValue;
        float r2 = radius * radius;
        for (int i = 0; i < points.Length; i++)
        {
            if (points[i] == null) continue;
            Vector3 p = points[i].position;
            Vector3 q = parentIndex[i] >= 0 && points[parentIndex[i]] != null ? points[parentIndex[i]].position : p;
            ClosestPointsSegmentSegment(a, b, p, q, out float s, out Vector3 c1, out Vector3 c2);
            if ((c1 - c2).sqrMagnitude <= r2 && s < bestS)
            {
                bestS = s;
                hitPoint = c1;
            }
        }
        return bestS < float.MaxValue;
    }

    public void RegisterHit(Vector3 point)
    {
        HitCount++;
        AntHit?.Invoke(point);
    }

    // 兩線段最近點(Real-Time Collision Detection 5.1.9)。s = 第一段上的比例 0~1
    static void ClosestPointsSegmentSegment(Vector3 p1, Vector3 q1, Vector3 p2, Vector3 q2,
                                            out float s, out Vector3 c1, out Vector3 c2)
    {
        Vector3 d1 = q1 - p1, d2 = q2 - p2, r = p1 - p2;
        float a = Vector3.Dot(d1, d1), e = Vector3.Dot(d2, d2), f = Vector3.Dot(d2, r);
        float t;
        const float Eps = 1e-10f;
        if (a <= Eps && e <= Eps) { s = t = 0f; c1 = p1; c2 = p2; return; }
        if (a <= Eps) { s = 0f; t = Mathf.Clamp01(f / e); }
        else
        {
            float c = Vector3.Dot(d1, r);
            if (e <= Eps) { t = 0f; s = Mathf.Clamp01(-c / a); }
            else
            {
                float b = Vector3.Dot(d1, d2);
                float denom = a * e - b * b;
                s = denom > Eps ? Mathf.Clamp01((b * f - c * e) / denom) : 0f;
                t = (b * s + f) / e;
                if (t < 0f) { t = 0f; s = Mathf.Clamp01(-c / a); }
                else if (t > 1f) { t = 1f; s = Mathf.Clamp01((b - c) / a); }
            }
        }
        c1 = p1 + d1 * s;
        c2 = p2 + d2 * t;
    }

    void OnDrawGizmosSelected()
    {
        if (points == null) return;
        Gizmos.color = new Color(1f, 0.5f, 0f, 0.6f);
        foreach (var t in points) if (t != null) Gizmos.DrawWireSphere(t.position, radius);
    }
}
