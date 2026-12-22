using System.Collections.Generic;
using UnityEngine;

// 2026-12-22:電腦桌上的鍵盤、滑鼠墊、紙張等小東西的碰撞體只比桌面高 1~3 公分(世界;真實 4~12 公分),
// 玩家的碰撞膠囊(半徑真實 25 公分)會架在它們邊緣上,站在桌上像浮起來。
// 掛在一個 GameZone(例如「電腦桌不吸牆範圍」)上:開始時把範圍裡「放在桌面上、又比桌面高不到 Max Bump Height」的碰撞體關掉,
// 玩家就穩穩站在桌面上(和實驗室訓練基地一樣)。比較高的東西(螢幕、主機、抽屜櫃)不動。
[RequireComponent(typeof(GameZone))]
public class FlatTabletop : MonoBehaviour
{
    [Tooltip("桌面高度(世界 Y)。0 = 開始時在範圍中心往下打一條射線自動找")]
    public float surfaceY = 0f;
    [Tooltip("比桌面高不到這麼多(世界公尺)的小東西關掉碰撞")]
    [Min(0.001f)] public float maxBumpHeight = 0.03f;
    [Tooltip("比桌面高這麼多以下的不算凸起(桌面本身、貼在桌面的薄片)")]
    [Min(0f)] public float ignoreBelow = 0.002f;
    [Tooltip("碰撞體底部要在桌面附近(世界公尺)才算「放在桌上」;底部更低的是桌子本身或旁邊的櫃子,不動")]
    [Min(0f)] public float restTolerance = 0.006f;
    public bool logEvents = true;

    readonly List<Collider> disabled = new List<Collider>();

    void Start()
    {
        var zone = GetComponent<GameZone>();
        var box = GetComponent<BoxCollider>();
        if (box == null) return;
        Vector3 c = transform.TransformPoint(box.center);
        Vector3 half = Vector3.Scale(box.size, transform.lossyScale) * 0.5f;
        if (surfaceY == 0f)
        {
            if (!Physics.Raycast(c + Vector3.up * half.y, Vector3.down, out RaycastHit hit, half.y * 2f + 0.5f, ~(1 << 2), QueryTriggerInteraction.Ignore))
            { Debug.LogWarning("[FlatTabletop] 找不到桌面", this); return; }
            surfaceY = hit.point.y;
        }
        var sb = new System.Text.StringBuilder();
        foreach (var col in Physics.OverlapBox(c, half, transform.rotation, ~(1 << 2), QueryTriggerInteraction.Ignore))
        {
            if (col == null || !col.enabled) continue;
            var b = col.bounds;
            float top = b.max.y - surfaceY;
            if (top <= ignoreBelow || top > maxBumpHeight) continue;
            if (b.min.y < surfaceY - restTolerance) continue;
            // 大部分要在範圍裡(不要關到範圍邊上的大東西)
            if (!zone.Contains(b.center)) continue;
            col.enabled = false;
            disabled.Add(col);
            if (sb.Length < 600) sb.Append(col.transform.parent != null ? col.transform.parent.name : col.name).Append(' ');
        }
        if (logEvents) Debug.Log($"[FlatTabletop] {name}:桌面 y={surfaceY:F3},關掉 {disabled.Count} 個比桌面高不到 {maxBumpHeight:F3} 的小東西碰撞體:{sb}", this);
    }

    void OnDestroy()
    {
        foreach (var col in disabled) if (col != null) col.enabled = true;
    }
}
