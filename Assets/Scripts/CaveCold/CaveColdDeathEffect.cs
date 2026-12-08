using System.Collections.Generic;
using UnityEngine;

// 失溫死亡的畫面:
//   - 視野四周慢慢變暗變藍(包住頭的小球,沿用 Resources/LateralTunnel.shader「Lizard/LateralTunnel」)。
//     只跟著頭的位置,不旋轉、不搖晃,不動攝影機。
//   - 手變色:把手的所有材質換成 Frozen Hand Material,恢復時換回原本的材質。
// 中間要留清楚的範圍,台詞和「重來」按鈕(胸口前方,往下約 35 度)才看得到。
public class CaveColdDeathEffect : MonoBehaviour
{
    [Header("畫面")]
    [Tooltip("頭(CenterEyeAnchor)。留空 = 主攝影機")]
    public Transform head;
    public Color tint = new Color(0.02f, 0.08f, 0.22f, 1f);
    [Tooltip("最濃時的不透明度")]
    [Range(0f, 1f)] public float maxAlpha = 0.9f;
    [Tooltip("中間完全清楚的視野(度,整個圓錐的角度)")]
    [Range(5f, 170f)] public float clearFov = 70f;
    [Tooltip("從清楚漸變到最暗的寬度(度)")]
    [Range(1f, 90f)] public float feather = 50f;
    [Tooltip("變暗要幾秒")]
    [Min(0.01f)] public float fadeInSeconds = 1.5f;
    [Tooltip("恢復要幾秒")]
    [Min(0.01f)] public float fadeOutSeconds = 0.4f;
    [Tooltip("遮罩球半徑(真實公尺,會乘上玩家縮放)")]
    public float sphereRadius = 0.4f;

    [Header("手變色")]
    [Tooltip("手的根物件(底下所有 Renderer 都會換材質)。留空 = 自動找 LizardHand_L / LizardHand_R / 蜥蜴左手 / 蜥蜴右手")]
    public Transform[] hands;
    public Material frozenHandMaterial;
    public string[] autoHandNames = { "LizardHand_L", "LizardHand_R", "蜥蜴左手", "蜥蜴右手" };

    static readonly int ColorId = Shader.PropertyToID("_Color");
    static readonly int AlphaId = Shader.PropertyToID("_Alpha");
    static readonly int ClearCosId = Shader.PropertyToID("_ClearCos");
    static readonly int FullCosId = Shader.PropertyToID("_FullCos");

    GameObject sphere;
    MeshRenderer sphereRenderer;
    Material material;
    float strength;
    bool showing;
    readonly Dictionary<Renderer, Material[]> savedMaterials = new Dictionary<Renderer, Material[]>();

    public bool IsShowing => showing;

    void Start()
    {
        if (head == null) head = GuideRigUtil.ResolveHead(null, null);
        var shader = Shader.Find("Lizard/LateralTunnel");
        if (shader == null)
        {
            Debug.LogError("[CaveCold] 找不到 shader Lizard/LateralTunnel(Resources/LateralTunnel.shader),死亡畫面不會變暗。", this);
            return;
        }
        sphere = GameObject.CreatePrimitive(PrimitiveType.Sphere);
        sphere.name = "失溫遮罩";
        sphere.layer = 2;   // Ignore Raycast
        Destroy(sphere.GetComponent<Collider>());
        sphere.transform.SetParent(transform, false);
        sphereRenderer = sphere.GetComponent<MeshRenderer>();
        sphereRenderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        sphereRenderer.receiveShadows = false;
        material = new Material(shader);
        sphereRenderer.sharedMaterial = material;
        sphereRenderer.enabled = false;
    }

    void OnDestroy()
    {
        if (material != null) Destroy(material);
        RestoreHands();
    }

    public void Show()
    {
        showing = true;
        FreezeHands();
    }

    public void Hide()
    {
        showing = false;
        RestoreHands();
    }

    void LateUpdate()
    {
        float target = showing ? 1f : 0f;
        float speed = 1f / (showing ? fadeInSeconds : fadeOutSeconds);
        strength = Mathf.MoveTowards(strength, target, speed * Time.unscaledDeltaTime);

        if (sphereRenderer == null || head == null) return;
        bool show = strength > 0.001f;
        if (sphereRenderer.enabled != show) sphereRenderer.enabled = show;
        if (!show) return;

        float scale = Mathf.Max(0.0001f, head.lossyScale.x);
        sphere.transform.SetPositionAndRotation(head.position, Quaternion.identity);
        sphere.transform.localScale = Vector3.one * (sphereRadius * 2f * scale);

        float clearHalf = clearFov * 0.5f;
        material.SetColor(ColorId, tint);
        material.SetFloat(AlphaId, Mathf.SmoothStep(0f, 1f, strength) * maxAlpha);
        material.SetFloat(ClearCosId, Mathf.Cos(clearHalf * Mathf.Deg2Rad));
        material.SetFloat(FullCosId, Mathf.Cos(Mathf.Min(179f, clearHalf + feather) * Mathf.Deg2Rad));
    }

    // ---------- 手 ----------

    void FreezeHands()
    {
        if (frozenHandMaterial == null) { Debug.LogWarning("[CaveCold] 沒有指定 Frozen Hand Material,手不會變色。", this); return; }
        RestoreHands();
        foreach (var root in ResolveHands())
        {
            foreach (var r in root.GetComponentsInChildren<Renderer>(true))
            {
                if (r == null || savedMaterials.ContainsKey(r)) continue;
                var orig = r.sharedMaterials;
                savedMaterials[r] = orig;
                var frozen = new Material[orig.Length];
                for (int i = 0; i < frozen.Length; i++) frozen[i] = frozenHandMaterial;
                r.sharedMaterials = frozen;
            }
        }
        if (savedMaterials.Count == 0) Debug.LogWarning("[CaveCold] 找不到手的 Renderer,手不會變色。", this);
    }

    void RestoreHands()
    {
        foreach (var kv in savedMaterials) if (kv.Key != null) kv.Key.sharedMaterials = kv.Value;
        savedMaterials.Clear();
    }

    IEnumerable<Transform> ResolveHands()
    {
        if (hands != null && hands.Length > 0)
        {
            foreach (var h in hands) if (h != null) yield return h;
            yield break;
        }
        // 自動找:只找玩家 rig 底下的手
        var rig = GuideRigUtil.FindRig();
        if (rig == null) yield break;
        foreach (var t in rig.GetComponentsInChildren<Transform>(true))
            foreach (var n in autoHandNames)
                if (t.name == n) { yield return t; break; }
    }
}
