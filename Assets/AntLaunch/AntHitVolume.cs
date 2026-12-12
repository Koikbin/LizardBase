using System.Collections.Generic;
using UnityEngine;

// 螞蟻的受擊範圍,不用碰撞體(天敵身上不能有碰撞體,會擋到舌頭和爬行)。
// 沿著骨架:每根骨頭和它的上一層骨頭之間當成一段膠囊,半徑 radius。會跟著動畫和脖子轉動。
// AntSwarm 每幀用螞蟻的飛行線段檢查有沒有穿過任何一段膠囊;打中就呼叫 RegisterHit。
//
// 黏住與被迫停住:
//   打中的螞蟻黏在打中的那根骨頭上(AntSwarm 管理),黏住的數量由 AntSwarm 每幀回報到 StuckCount。
//   黏到 maxStuck 隻 → 被迫停住(IsStunned):shedSeconds 秒內螞蟻一隻一隻掉光(AllowedStuck 往下降,AntSwarm 照著放掉),
//   掉光後恢復。被迫停住期間新的螞蟻黏不上去(AcceptsStick = false)。
public class AntHitVolume : MonoBehaviour
{
    public static readonly List<AntHitVolume> All = new List<AntHitVolume>();

    [Tooltip("膠囊半徑(世界單位)")]
    public float radius = 0.04f;
    [Tooltip("用哪些骨頭。留空 = 自動抓子物件裡 SkinnedMeshRenderer 的骨頭;沒有骨頭就用所有子物件")]
    public Transform[] bones;

    [Header("黏住 / 被迫停住")]
    [Tooltip("身上黏到幾隻螞蟻就被迫停住。要小於 AntSwarm 的同時存在上限,否則會先被回收")]
    public int maxStuck = 40;
    [Tooltip("被迫停住後,幾秒內螞蟻掉光(= 停住多久)")]
    public float shedSeconds = 4f;

    public int HitCount { get; private set; }
    // 被螞蟻打中(打中的位置)
    public event System.Action<Vector3> AntHit;
    // 開始 / 結束被迫停住
    public event System.Action StunStarted;
    public event System.Action StunEnded;

    // 目前黏在身上的螞蟻數(AntSwarm 每幀更新)
    public int StuckCount { get; private set; }
    public bool IsStunned { get; private set; }
    public bool AcceptsStick => !IsStunned;
    // 黏住的比例 0~1(被迫停住時 = 1)
    public float Load01 => IsStunned ? 1f : (maxStuck > 0 ? Mathf.Clamp01((float)StuckCount / maxStuck) : 0f);

    float stunStart;
    int stunStartCount;

    // 現在最多還能留幾隻。沒有被迫停住 = 不限制;停住時從開始的數量線性降到 0
    public int AllowedStuck
    {
        get
        {
            if (!IsStunned) return int.MaxValue;
            float t = shedSeconds > 0f ? Mathf.Clamp01((Time.time - stunStart) / shedSeconds) : 1f;
            return Mathf.CeilToInt(stunStartCount * (1f - t));
        }
    }

    // AntSwarm 每幀數完黏住的螞蟻後呼叫
    public void ReportStuck(int count)
    {
        StuckCount = count;
        if (!IsStunned && maxStuck > 0 && count >= maxStuck)
        {
            IsStunned = true;
            stunStart = Time.time;
            stunStartCount = count;
            Debug.Log($"[AntLaunch] {name} 黏了 {count} 隻螞蟻,被迫停住 {shedSeconds:F1} 秒");
            StunStarted?.Invoke();
        }
        else if (IsStunned && count == 0 && Time.time - stunStart >= shedSeconds)
        {
            IsStunned = false;
            Debug.Log($"[AntLaunch] {name} 螞蟻掉光,恢復行動");
            StunEnded?.Invoke();
        }
    }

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
    public bool SegmentHit(Vector3 a, Vector3 b, out Vector3 hitPoint) => SegmentHit(a, b, out hitPoint, out _);

    // 同上,另外回傳打中的骨頭(螞蟻黏在這根骨頭上,跟著動)
    public bool SegmentHit(Vector3 a, Vector3 b, out Vector3 hitPoint, out Transform hitBone)
    {
        hitPoint = default;
        hitBone = null;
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
                hitBone = points[i];
            }
        }
        // 額外的圓面(天敵關的標靶):線段穿過圓面也算打中,螞蟻黏在離穿過點最近的骨頭上(黏在天敵身上,不會浮在半空)
        if (DiscActive)
        {
            Vector3 ab = b - a;
            float denom = Vector3.Dot(ab, discNormal);
            if (Mathf.Abs(denom) > 1e-8f)
            {
                float s = Vector3.Dot(discCenter - a, discNormal) / denom;
                Vector3 pd = a + ab * s;
                if (s >= 0f && s <= 1f && s < bestS && (pd - discCenter).sqrMagnitude <= discRadius * discRadius)
                {
                    float bestD = float.MaxValue;
                    Vector3 onBone = pd;
                    Transform bone = null;
                    for (int i = 0; i < points.Length; i++)
                    {
                        if (points[i] == null) continue;
                        Vector3 p = points[i].position;
                        Vector3 q = parentIndex[i] >= 0 && points[parentIndex[i]] != null ? points[parentIndex[i]].position : p;
                        Vector3 c = ClosestPointOnSegment(pd, p, q);
                        float d = (c - pd).sqrMagnitude;
                        if (d < bestD) { bestD = d; onBone = c; bone = points[i]; }
                    }
                    bestS = s;
                    hitPoint = onBone;
                    hitBone = bone;
                }
            }
        }
        return bestS < float.MaxValue;
    }

    // ---- 額外的圓面受擊範圍(HeronTargetPie 每幀設定;標靶沒顯示時關掉) ----
    public bool DiscActive { get; private set; }
    Vector3 discCenter, discNormal;
    float discRadius;

    public void SetDisc(bool on, Vector3 center, Vector3 normal, float radius)
    {
        DiscActive = on && radius > 0f && normal.sqrMagnitude > 1e-8f;
        discCenter = center;
        discNormal = normal.normalized;
        discRadius = radius;
    }

    static Vector3 ClosestPointOnSegment(Vector3 x, Vector3 p, Vector3 q)
    {
        Vector3 d = q - p;
        float len2 = d.sqrMagnitude;
        if (len2 < 1e-10f) return p;
        return p + d * Mathf.Clamp01(Vector3.Dot(x - p, d) / len2);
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
