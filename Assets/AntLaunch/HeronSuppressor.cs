using UnityEngine;

// 螞蟻打中天敵 → 壓制值上升;沒打中時壓制值往下掉。每幀寫進 HeronThreat.suppression01。
// HeronThreat 的反應(只在咬下去之前):走過來時速度 ×(1 - 壓制)、等待時超過門檻暫停倒數、預告時超過門檻打斷這一口。
// 掛在 HeronRoot(和 HeronThreat、AntHitVolume 同一個物件)。
public class HeronSuppressor : MonoBehaviour
{
    public HeronThreat heron;
    public AntHitVolume hitVolume;
    [Tooltip("每打中一隻,壓制值加多少")]
    public float perHit = 0.1f;
    [Tooltip("壓制值每秒往下掉多少")]
    public float decayPerSecond = 0.5f;

    public float Suppression01 { get; private set; }

    void Awake()
    {
        if (heron == null) heron = GetComponent<HeronThreat>();
        if (hitVolume == null) hitVolume = GetComponent<AntHitVolume>();
    }

    void OnEnable() { if (hitVolume != null) hitVolume.AntHit += HandleHit; }
    void OnDisable()
    {
        if (hitVolume != null) hitVolume.AntHit -= HandleHit;
        Suppression01 = 0f;
        if (heron != null) heron.suppression01 = 0f;
    }

    void HandleHit(Vector3 point)
    {
        Suppression01 = Mathf.Clamp01(Suppression01 + perHit);
    }

    void Update()
    {
        Suppression01 = Mathf.Max(0f, Suppression01 - decayPerSecond * Time.deltaTime);
        if (heron != null) heron.suppression01 = Suppression01;
    }
}
