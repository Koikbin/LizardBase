using UnityEngine;

// 吹龍版的「吹」:直接讀 BlowMicDetector。
// 有沒有在吹 = 麥克風閘門(IsBlowing);力道 = BlowLevel01(吹龍音量高出門檻多少,0~1)。
// 麥克風本身已經有 onset 0.1 秒 / release 0.3 秒的緩衝,所以 dropoutTolerance 預設 0。
// triggerAlsoWorks 打開時,右手食指扳機也算(和 FullTest 舌頭的 Trigger Also Works 一樣):
//   扳機按超過 triggerThreshold 就算在吹,力道 = 扳機深度 [threshold, 1] 換成 [0, 1];兩個都有時取比較大的力道。
// mode 有指定時(場景 1):只有噴模式(按住右手 A)才算在吹;放開馬上停。沒指定 = 一直算(AntLaunch 測試場景)。
// 場景裡有啟用的 DebugInput 時(鍵盤測試),吹 = DebugInput.Blow01(和 TongueTrigger 一樣)。
public class MicBlowSource : BlowSource
{
    [Tooltip("麥克風吹龍偵測。留空會自動找")]
    public BlowMicDetector mic;
    [Tooltip("吃/噴切換。指定後只有噴模式才算在吹;留空 = 一直算")]
    public AntShootMode mode;
    [Tooltip("跟著這個舌頭的吹龍偵測開關(左手搖桿按下,畫面左下 BLOW ON/OFF):BLOW OFF 時麥克風不算,只認扳機。留空 = 不看(測試場景)")]
    public TongueTrigger blowSwitch;

    [Header("右手扳機")]
    [Tooltip("右手食指扳機也能噴(和吹龍取比較大的)")]
    public bool triggerAlsoWorks = true;
    [Tooltip("扳機按超過這個深度才算在吹(0~1)")]
    [Range(0.05f, 0.95f)] public float triggerThreshold = 0.2f;
    [Tooltip("膨脹校準時右扳機是確認鍵,指定後校準期間扳機不會噴。留空會自動找")]
    public ExpansionInput expansion;

    // 此刻右手扳機的原始深度
    public float TriggerValue { get; private set; }

    float nextSearch;

    protected override void Update()
    {
        if ((mic == null || expansion == null) && Time.unscaledTime >= nextSearch)
        {
            nextSearch = Time.unscaledTime + 1f;
            if (mic == null) mic = FindAnyObjectByType<BlowMicDetector>();
            if (expansion == null) expansion = FindAnyObjectByType<ExpansionInput>();
        }
        bool calibrating = expansion != null && expansion.IsCalibrating;
        TriggerValue = (triggerAlsoWorks || !BlowAllowed) && !calibrating && OVRManager.instance != null
            ? OVRInput.Get(OVRInput.Axis1D.PrimaryIndexTrigger, OVRInput.Controller.RTouch)
            : 0f;
        base.Update();
    }

    bool Gate => mode == null || mode.ShootMode;
    bool BlowAllowed => blowSwitch == null || blowSwitch.useDepth;
    bool MicOn => BlowAllowed && (DebugInput.Active ? DebugInput.Blow01 > 0.05f : mic != null && mic.IsBlowing);
    float MicLevel => DebugInput.Active ? DebugInput.Blow01 : mic.BlowLevel01;
    bool TriggerOn => (triggerAlsoWorks || !BlowAllowed) && TriggerValue > triggerThreshold;   // BLOW OFF 時一定用扳機

    protected override bool ReadRaw() => Gate && (MicOn || TriggerOn);

    protected override float ReadPower01()
    {
        float m = MicOn ? MicLevel : 0f;
        float t = TriggerOn ? Mathf.InverseLerp(triggerThreshold, 1f, TriggerValue) : 0f;
        return Mathf.Max(m, t);
    }
}
