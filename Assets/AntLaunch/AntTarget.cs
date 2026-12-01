using System.Collections.Generic;
using UnityEngine;

// 靶:要有 Collider(螞蟻用 Linecast 判斷有沒有打中)。開始時用 MaterialPropertyBlock 上色,不改材質檔。
// 黏在靶上的螞蟻由 AntSwarm 管理;靶重新排列時 AntSwarm 會清掉它們。
public class AntTarget : MonoBehaviour
{
    public static readonly List<AntTarget> All = new List<AntTarget>();

    public Color color = Color.red;
    public int HitCount { get; private set; }

    public Vector3 Center => transform.position;

    void OnEnable() { All.Add(this); }
    void OnDisable() { All.Remove(this); }

    void Start()
    {
        var r = GetComponent<Renderer>();
        if (r == null) return;
        var block = new MaterialPropertyBlock();
        r.GetPropertyBlock(block);
        block.SetColor("_BaseColor", color);   // URP
        block.SetColor("_Color", color);       // 內建管線
        r.SetPropertyBlock(block);
    }

    public void RegisterHit() { HitCount++; }
}
