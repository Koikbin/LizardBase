using UnityEngine;

// 讓舌頭抓點(TongueGrabSurface)看得出來:執行時把底下所有 Renderer 換成發光材質(Unlit 亮色),亮度慢慢呼吸。
// 不靠 Bloom(Quest 上通常關著):Unlit 本身就是全亮,呼吸讓它在場景裡跳出來。
// 只在執行時換,不改場景裡的原本材質;元件關掉或 TongueGrabSurface 取消勾選 grabbable 時換回原本的材質。
[DisallowMultipleComponent]
public class TongueGrabGlow : MonoBehaviour
{
    [Tooltip("發光材質(URP Unlit)。留空 = 執行時用 Universal Render Pipeline/Unlit 建一個")]
    public Material glowMaterial;
    public Color color = new Color(0.35f, 1f, 0.85f, 1f);
    [Tooltip("呼吸速度(次/秒)")]
    public float pulseSpeed = 0.8f;
    [Tooltip("最暗時的亮度(0~1),最亮 = 1")]
    [Range(0f, 1f)] public float minBrightness = 0.55f;

    TongueGrabSurface surface;
    Renderer[] renderers;
    Material[][] originals;
    MaterialPropertyBlock block;
    bool applied;
    static Material sharedRuntimeMaterial;
    static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
    static readonly int ColorId = Shader.PropertyToID("_Color");

    void Awake()
    {
        surface = GetComponentInParent<TongueGrabSurface>();
        renderers = GetComponentsInChildren<Renderer>(true);
        originals = new Material[renderers.Length][];
        for (int i = 0; i < renderers.Length; i++) originals[i] = renderers[i].sharedMaterials;
        block = new MaterialPropertyBlock();
    }

    void OnDisable() { Apply(false); }

    void Update()
    {
        bool want = surface == null || surface.grabbable;
        if (want != applied) Apply(want);
        if (!applied) return;
        float k = 0.5f + 0.5f * Mathf.Sin(Time.time * pulseSpeed * 2f * Mathf.PI);
        Color c = color * Mathf.Lerp(minBrightness, 1f, k);
        c.a = color.a;
        block.SetColor(BaseColorId, c);
        block.SetColor(ColorId, c);
        foreach (var r in renderers) if (r != null) r.SetPropertyBlock(block);
    }

    void Apply(bool on)
    {
        if (on == applied || renderers == null) return;
        applied = on;
        var mat = on ? GlowMaterial() : null;
        for (int i = 0; i < renderers.Length; i++)
        {
            var r = renderers[i];
            if (r == null) continue;
            if (on)
            {
                var mats = new Material[originals[i].Length];
                for (int m = 0; m < mats.Length; m++) mats[m] = mat;
                r.sharedMaterials = mats;
            }
            else
            {
                r.sharedMaterials = originals[i];
                r.SetPropertyBlock(null);
            }
        }
    }

    Material GlowMaterial()
    {
        if (glowMaterial != null) return glowMaterial;
        if (sharedRuntimeMaterial == null)
        {
            var sh = Shader.Find("Universal Render Pipeline/Unlit");
            sharedRuntimeMaterial = new Material(sh != null ? sh : Shader.Find("Unlit/Color")) { name = "TongueGrabGlow (runtime)" };
        }
        return sharedRuntimeMaterial;
    }
}
