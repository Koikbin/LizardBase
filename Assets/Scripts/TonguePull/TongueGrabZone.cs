using System.Collections.Generic;
using UnityEngine;

// 範圍標記:舌頭碰到的點在這個盒子裡(往外再放寬 Margin)就可以黏住、拉過去(TonguePull),不管碰到的是哪個碰撞體。
// 用在實驗室:桌子、椅子、牆面的碰撞體是「島嶼」底下自動產生的上百個 _CliffCollider/_GroundCollider,
// 跟外面的地形混在一起,一個一個掛 TongueGrabSurface 不實際。
// 掛在有 BoxCollider 的物件上(例如「實驗室室內範圍」),或指定 Box。
public class TongueGrabZone : MonoBehaviour
{
    [Tooltip("範圍(留空 = 這個物件上的 BoxCollider)")]
    public BoxCollider box;
    [Tooltip("往外放寬多少(公尺,世界)。室內範圍比牆往內縮,要放寬才包得到牆面、窗框")]
    [Min(0f)] public float margin = 0.3f;
    [Tooltip("取消勾選 = 暫時不能抓")]
    public bool grabbable = true;
    [Tooltip("這些碰撞體(含子物件)不算,例如看不見的擋牆")]
    public Collider[] ignore = new Collider[0];

    static readonly List<TongueGrabZone> all = new List<TongueGrabZone>();

    void Awake()
    {
        if (box == null) box = GetComponent<BoxCollider>();
    }

    void OnEnable() { if (!all.Contains(this)) all.Add(this); }
    void OnDisable() { all.Remove(this); }

    public bool Contains(Vector3 worldPoint)
    {
        if (!grabbable || box == null) return false;
        Transform t = box.transform;
        Vector3 local = t.InverseTransformPoint(worldPoint) - box.center;
        Vector3 s = t.lossyScale;
        // 盒子本地大小 + 放寬(換成本地單位)
        Vector3 half = box.size * 0.5f;
        float mx = margin / Mathf.Max(1e-6f, Mathf.Abs(s.x));
        float my = margin / Mathf.Max(1e-6f, Mathf.Abs(s.y));
        float mz = margin / Mathf.Max(1e-6f, Mathf.Abs(s.z));
        return Mathf.Abs(local.x) <= half.x + mx && Mathf.Abs(local.y) <= half.y + my && Mathf.Abs(local.z) <= half.z + mz;
    }

    bool Ignores(Collider c)
    {
        if (c == null || ignore == null) return false;
        foreach (var i in ignore) if (i != null && (c == i || c.transform.IsChildOf(i.transform))) return true;
        return false;
    }

    /// 碰到的碰撞體 c、碰到的點 worldPoint 在任何一個範圍裡(且沒被排除)
    public static bool AnyContains(Collider c, Vector3 worldPoint)
    {
        for (int i = 0; i < all.Count; i++)
            if (all[i] != null && !all[i].Ignores(c) && all[i].Contains(worldPoint)) return true;
        return false;
    }

    void OnDrawGizmosSelected()
    {
        var b = box != null ? box : GetComponent<BoxCollider>();
        if (b == null) return;
        Gizmos.color = new Color(0.3f, 1f, 0.5f, 0.6f);
        Gizmos.matrix = b.transform.localToWorldMatrix;
        Vector3 s = b.transform.lossyScale;
        Vector3 pad = new Vector3(margin / Mathf.Max(1e-6f, Mathf.Abs(s.x)), margin / Mathf.Max(1e-6f, Mathf.Abs(s.y)), margin / Mathf.Max(1e-6f, Mathf.Abs(s.z))) * 2f;
        Gizmos.DrawWireCube(b.center, b.size + pad);
    }
}
