using UnityEngine;

// 讓蜥蜴身體跟著膨脹:每幀把 Target(Player/LizardBody)的縮放設成「原本 × ExpansionInput.scale」。
// 膨脹本身是把 OVRCameraRig 放大(眼睛變高、手變大),LizardBody 不在 rig 底下,所以原本不會跟著變大。
// 鏡子牆的分身(LizardMirrorWalls 執行時在「鏡子牆」底下建的「分身」)只同步位置和骨頭、不同步縮放,
// 所以這裡也一起縮放它們,不改 LizardMirrorWalls。
// 掛在獨立的物件上(不改 LizardBody 物件本身)。
public class LizardBodyExpansion : MonoBehaviour
{
    [Tooltip("打勾 = 身體跟著膨脹")]
    public bool scaleWithExpansion = true;
    [Tooltip("留空 = 找場景裡第一個 ExpansionInput")]
    public ExpansionInput expansion;
    [Tooltip("要縮放的身體(Player/LizardBody)")]
    public Transform target;
    [Tooltip("鏡子牆物件(LizardMirrorWalls 所在的物件)。留空 = 自動找;沒有就不處理鏡像")]
    public Transform mirrorWalls;

    Vector3 baseScale;
    bool hasBase;
    Transform[] mirrorBodies;
    Vector3[] mirrorBase;
    float lastApplied = -1f;

    void Start()
    {
        if (expansion == null) expansion = FindFirstObjectByType<ExpansionInput>();
        if (target != null) { baseScale = target.localScale; hasBase = true; }
        if (mirrorWalls == null)
        {
            var m = FindFirstObjectByType<LizardMirrorWalls>();
            if (m != null) mirrorWalls = m.transform;
        }
    }

    void LateUpdate()
    {
        if (!hasBase || expansion == null) return;
        float s = scaleWithExpansion ? Mathf.Max(0.01f, expansion.scale) : 1f;
        if (Mathf.Approximately(s, lastApplied) && MirrorsReady()) return;
        lastApplied = s;

        target.localScale = baseScale * s;
        if (!MirrorsReady()) FindMirrorBodies();
        if (mirrorBodies != null)
            for (int i = 0; i < mirrorBodies.Length; i++)
                if (mirrorBodies[i] != null) mirrorBodies[i].localScale = mirrorBase[i] * s;
    }

    bool MirrorsReady() => mirrorWalls == null || (mirrorBodies != null && mirrorBodies.Length > 0);

    // 分身是 LizardMirrorWalls.Start 建的,可能比這裡晚,找不到就之後再找
    void FindMirrorBodies()
    {
        if (mirrorWalls == null) return;
        var list = new System.Collections.Generic.List<Transform>();
        foreach (var t in mirrorWalls.GetComponentsInChildren<Transform>(true))
            if (t.name == "分身") list.Add(t);
        if (list.Count == 0) return;
        mirrorBodies = list.ToArray();
        mirrorBase = new Vector3[mirrorBodies.Length];
        for (int i = 0; i < mirrorBodies.Length; i++) mirrorBase[i] = mirrorBodies[i].localScale;
    }

    void OnDisable()
    {
        // 關掉時恢復原本大小
        if (hasBase && target != null) target.localScale = baseScale;
        if (mirrorBodies != null)
            for (int i = 0; i < mirrorBodies.Length; i++)
                if (mirrorBodies[i] != null) mirrorBodies[i].localScale = mirrorBase[i];
        lastApplied = -1f;
    }
}
