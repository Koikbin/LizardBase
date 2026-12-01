using UnityEngine;

// 吹龍版的「吹」:直接讀 BlowMicDetector。
// 有沒有在吹 = 麥克風閘門(IsBlowing);力道 = BlowLevel01(吹龍音量高出門檻多少,0~1)。
// 麥克風本身已經有 onset 0.1 秒 / release 0.3 秒的緩衝,所以 dropoutTolerance 預設 0。
public class MicBlowSource : BlowSource
{
    [Tooltip("麥克風吹龍偵測。留空會自動找")]
    public BlowMicDetector mic;

    float nextSearch;

    protected override void Update()
    {
        if (mic == null && Time.unscaledTime >= nextSearch)
        {
            nextSearch = Time.unscaledTime + 1f;
            mic = FindAnyObjectByType<BlowMicDetector>();
        }
        base.Update();
    }

    protected override bool ReadRaw() => mic != null && mic.IsBlowing;

    protected override float ReadPower01() => mic != null ? mic.BlowLevel01 : 0f;
}
