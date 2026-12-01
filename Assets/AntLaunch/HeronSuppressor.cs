using UnityEngine;

// 天敵身上黏的螞蟻 → 天敵的反應。每幀寫進 HeronThreat:
//   suppression01 = 身上螞蟻數 / 上限(AntHitVolume.maxStuck):走過來(和咬空後補步)的速度 ×(1 - 這個值)。
//   forcedStop    = 黏到上限被迫停住:原地甩頭、不走不咬,直到螞蟻掉光(AntHitVolume.shedSeconds 秒)。
// 甩頭由 HeronNeckAim 依這兩個值畫出來。
// 掛在 HeronRoot(和 HeronThreat、AntHitVolume 同一個物件)。
public class HeronSuppressor : MonoBehaviour
{
    public HeronThreat heron;
    public AntHitVolume hitVolume;

    public float Suppression01 { get; private set; }

    void Awake()
    {
        if (heron == null) heron = GetComponent<HeronThreat>();
        if (hitVolume == null) hitVolume = GetComponent<AntHitVolume>();
    }

    void OnDisable()
    {
        Suppression01 = 0f;
        if (heron != null)
        {
            heron.suppression01 = 0f;
            heron.forcedStop = false;
        }
    }

    void Update()
    {
        if (heron == null || hitVolume == null) return;
        Suppression01 = hitVolume.Load01;
        heron.suppression01 = Suppression01;
        heron.forcedStop = hitVolume.IsStunned;
        heron.antsOnBody = hitVolume.StuckCount;
        heron.antsMax = hitVolume.maxStuck;
    }
}
