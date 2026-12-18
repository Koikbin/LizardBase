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
    [Tooltip("只在任務選單的這一關進行中才有效(MissionHub 的關卡 id,例如 cave)。空的 = 隨時有效。\n" +
             "地洞頂跟外面的地表是同一片網格,沒有這個限制的話,別關的地面也會變成可以黏")]
    public string onlyDuringLevel = "";
    [Tooltip("這些碰撞體(含子物件)不算,例如看不見的擋牆")]
    public Collider[] ignore = new Collider[0];

    [Header("桌面不能黏")]
    [Tooltip("勾選 = 範圍裡的桌面(朝上、比地板高的面,含桌面邊緣和放在桌上的薄東西)舌頭不能黏;桌子側面、牆面照樣可以")]
    public bool blockTabletops = true;
    [Tooltip("室內地板的高度(世界 Y)")]
    public float floorY = 16.29f;
    [Tooltip("比地板高多少(公尺,世界)才算桌面")]
    [Min(0f)] public float tabletopMinHeight = 0.15f;
    [Tooltip("比地板高超過這個(公尺,世界)就不算桌面(窗台、屋頂照樣可以黏)")]
    [Min(0f)] public float tabletopMaxHeight = 0.8f;
    [Tooltip("碰到的點離桌面不到這麼遠(公尺,世界)= 桌面邊緣,也不黏")]
    [Min(0f)] public float tabletopEdge = 0.03f;

    static readonly RaycastHit[] topHits = new RaycastHit[16];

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
        if (!string.IsNullOrEmpty(onlyDuringLevel) && MissionHub.CurrentLevel != onlyDuringLevel) return false;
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

    bool IsTabletopHeight(float y) => y >= floorY + tabletopMinHeight && y <= floorY + tabletopMaxHeight;

    /// 碰到的點在某個範圍裡的桌面上(或桌面邊緣)。dir = 舌頭的方向
    public static bool OnTabletop(Vector3 point, Vector3 normal, Vector3 dir, LayerMask mask, Transform ignoreRoot)
    {
        foreach (var z in all)
        {
            if (z == null || !z.blockTabletops || !z.Contains(point)) continue;
            if (normal.y >= 0.7f && z.IsTabletopHeight(point.y)) return true;
            // 碰到邊緣:往舌頭前進的方向挪一點,看正下方是不是桌面
            if (z.tabletopEdge <= 0f) continue;
            Vector3 fwd = Vector3.ProjectOnPlane(dir, Vector3.up).normalized;
            Vector3 from = point + fwd * 0.01f + Vector3.up * z.tabletopEdge;
            int n = Physics.RaycastNonAlloc(from, Vector3.down, topHits, z.tabletopEdge * 2f, mask, QueryTriggerInteraction.Ignore);
            for (int i = 0; i < n; i++)
            {
                if (ignoreRoot != null && topHits[i].collider.transform.IsChildOf(ignoreRoot)) continue;
                if (topHits[i].normal.y >= 0.7f && z.IsTabletopHeight(topHits[i].point.y)) return true;
            }
        }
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
