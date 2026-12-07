using System.Collections.Generic;
using UnityEngine;

// 玻璃箱的牆當鏡子:在每面牆的另一側放一隻「以牆面為對稱面翻過去」的蜥蜴分身。
// 玩家透過透明玻璃看到分身,距離、角度、左右相反都跟真的鏡子一樣,左右眼的深度也正確。
// 分身每幀同步本體的位置與骨頭;本體在第一人稱藏起來的骨頭(例如脖子),分身保持原大小。
// 只適用於凸的箱子且蜥蜴在箱子裡面:這樣分身只會從它那面牆看得到。
[DefaultExecutionOrder(100)] // 在 LizardBodyFollow 擺好身體之後才同步
public class LizardMirrorWalls : MonoBehaviour
{
    [Tooltip("跟著玩家的身體(LizardBody)")]
    public Transform source;
    [Tooltip("身體底下的模型(要複製的那一層)")]
    public Transform sourceModel;
    [Tooltip("四面牆的 BoxCollider;鏡面 = 牆朝箱子內側的那一面")]
    public BoxCollider[] walls;

    [Tooltip("分身的顏色材質(半透明)")]
    public Material mirrorMaterial;
    [Tooltip("先畫一次只寫深度的材質,避免半透明時透過身體看到另一邊")]
    public Material depthMaterial;
    [Range(0f, 1f), Tooltip("倒影強度:0 = 看不到,1 = 不透明")]
    public float strength = 0.4f;

    [Tooltip("本體在第一人稱縮到 0 的骨頭;分身裡對應的骨頭保持原大小")]
    public LizardBodyFollow follow;

    class Mirror
    {
        public Transform body;                       // 對應 source 的分身
        public List<Transform> dstBones = new List<Transform>();
    }

    readonly List<Mirror> mirrors = new List<Mirror>();
    readonly List<Transform> srcBones = new List<Transform>();
    Material colorMat;
    static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");

    void Start()
    {
        if (source == null || sourceModel == null || walls == null || walls.Length == 0) { enabled = false; return; }

        colorMat = mirrorMaterial != null ? new Material(mirrorMaterial) : null;
        CollectTransforms(sourceModel, srcBones);

        var hidden = new HashSet<string>();
        if (follow != null && follow.hideBones != null)
            foreach (var b in follow.hideBones) if (b != null) hidden.Add(PathFrom(sourceModel, b));

        Vector3 boxCenter = Vector3.zero;
        foreach (var w in walls) boxCenter += w.bounds.center;
        boxCenter /= walls.Length;

        foreach (var w in walls)
        {
            if (w == null) continue;
            GetInnerPlane(w, boxCenter, out Vector3 point, out Vector3 normal);
            mirrors.Add(BuildMirror(w.name, point, normal, hidden));
        }
        ApplyStrength();
    }

    // 鏡面:牆最薄的軸是法線方向,取朝箱子中心那一面
    static void GetInnerPlane(BoxCollider w, Vector3 boxCenter, out Vector3 point, out Vector3 normal)
    {
        Bounds b = w.bounds;
        Vector3 s = b.size;
        int axis = (s.x <= s.y && s.x <= s.z) ? 0 : (s.y <= s.z ? 1 : 2);
        normal = Vector3.zero;
        normal[axis] = Mathf.Sign(boxCenter[axis] - b.center[axis]);
        point = b.center + normal * (s[axis] * 0.5f);
    }

    Mirror BuildMirror(string wallName, Vector3 point, Vector3 normal, HashSet<string> hidden)
    {
        // 反射 = T(p) R S(1,1,-1) R⁻¹ T(-p):外層放 T(p) R S,內層放 R⁻¹ T(-p),分身的本地座標 = 本體的世界座標
        Quaternion r = Quaternion.LookRotation(normal);
        var flip = new GameObject("鏡像_" + wallName).transform;
        flip.SetParent(transform, false);
        flip.SetPositionAndRotation(point, r);
        flip.localScale = new Vector3(1f, 1f, -1f);

        var unflip = new GameObject("對稱座標").transform;
        unflip.SetParent(flip, false);
        unflip.localRotation = Quaternion.Inverse(r);
        unflip.localPosition = Quaternion.Inverse(r) * -point;

        var m = new Mirror();
        m.body = new GameObject("分身").transform;
        m.body.SetParent(unflip, false);

        var model = Instantiate(sourceModel.gameObject, m.body).transform;
        model.name = sourceModel.name;
        model.localPosition = sourceModel.localPosition;
        model.localRotation = sourceModel.localRotation;
        model.localScale = sourceModel.localScale;
        CollectTransforms(model, m.dstBones);

        // 第一人稱藏起來的骨頭,分身要恢復原大小
        for (int i = 0; i < m.dstBones.Count; i++)
            if (hidden.Contains(PathFrom(model, m.dstBones[i]))) m.dstBones[i].localScale = Vector3.one;

        foreach (var rend in model.GetComponentsInChildren<Renderer>(true))
        {
            // 本體的網格是關掉的(只用骨架接收玩家動作),分身要打開
            rend.enabled = true;
            rend.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            rend.receiveShadows = false;
            if (colorMat == null) continue;
            int sub = 1;
            var mf = rend.GetComponent<MeshFilter>();
            var smr = rend as SkinnedMeshRenderer;
            if (smr != null && smr.sharedMesh != null) sub = smr.sharedMesh.subMeshCount;
            else if (mf != null && mf.sharedMesh != null) sub = mf.sharedMesh.subMeshCount;
            // 單一子網格時:多出來的材質會再畫一次同一個子網格 → 先深度、再顏色
            var mats = new List<Material>();
            if (sub == 1 && depthMaterial != null) mats.Add(depthMaterial);
            for (int i = 0; i < sub; i++) mats.Add(colorMat);
            rend.sharedMaterials = mats.ToArray();
        }
        return m;
    }

    void LateUpdate()
    {
        foreach (var m in mirrors)
        {
            m.body.localPosition = source.position;
            m.body.localRotation = source.rotation;
            // 之後頭、前腳會動,所以每幀同步骨頭(不同步縮放:藏起來的骨頭在分身裡要看得到)
            int n = Mathf.Min(srcBones.Count, m.dstBones.Count);
            for (int i = 1; i < n; i++)
            {
                m.dstBones[i].localPosition = srcBones[i].localPosition;
                m.dstBones[i].localRotation = srcBones[i].localRotation;
            }
        }
    }

    void OnValidate() { ApplyStrength(); }

    void ApplyStrength()
    {
        if (colorMat == null || !colorMat.HasProperty(BaseColorId)) return;
        Color c = colorMat.GetColor(BaseColorId);
        c.a = strength;
        colorMat.SetColor(BaseColorId, c);
    }

    static void CollectTransforms(Transform root, List<Transform> list)
    {
        list.Add(root);
        foreach (Transform c in root) CollectTransforms(c, list);
    }

    static string PathFrom(Transform root, Transform t)
    {
        string p = t.name;
        while (t.parent != null && t.parent != root) { t = t.parent; p = t.name + "/" + p; }
        return p;
    }

    void OnDestroy() { if (colorMat != null) Destroy(colorMat); }
}
