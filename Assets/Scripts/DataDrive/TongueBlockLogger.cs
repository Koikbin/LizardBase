using System.Reflection;
using UnityEngine;

// 除錯:玩家在按右扳機或吹氣,舌頭卻一直伸不出來 → 每秒印一行原因(誰拿著舌頭、扳機值、麥克風、校準中…)。
// 不改 TongueTrigger:用反射讀它私有的 overrideOwner。
public class TongueBlockLogger : MonoBehaviour
{
    public TongueTrigger tongue;
    public ExpansionInput expansion;
    [Tooltip("扳機超過這個值算在按")]
    [Range(0f, 1f)] public float triggerPressed = 0.5f;
    [Tooltip("想伸舌頭超過這麼多秒,舌頭還是幾乎沒伸出 → 印 log")]
    [Min(0.1f)] public float stuckSeconds = 0.6f;
    [Tooltip("舌頭伸出比例低於這個值算沒伸出")]
    [Range(0f, 1f)] public float notExtendedBelow = 0.05f;

    static readonly FieldInfo OwnerField =
        typeof(TongueTrigger).GetField("overrideOwner", BindingFlags.Instance | BindingFlags.NonPublic);

    float wantSince = -1f;
    float nextLog;

    void Awake()
    {
        if (tongue == null) tongue = FindFirstObjectByType<TongueTrigger>();
        if (expansion == null) expansion = FindFirstObjectByType<ExpansionInput>();
    }

    void Update()
    {
        if (tongue == null) return;
        float trig = OVRInput.Get(OVRInput.Axis1D.PrimaryIndexTrigger, OVRInput.Controller.RTouch);
        var mic = tongue.micInput;
        bool micBlowing = mic != null && mic.isActiveAndEnabled && mic.IsBlowing;
        bool want = trig >= triggerPressed || micBlowing || (DebugInput.Active && DebugInput.Blow01 > 0.1f);

        if (!want || tongue.Extension >= notExtendedBelow) { wantSince = -1f; return; }
        if (wantSince < 0f) wantSince = Time.time;
        if (Time.time - wantSince < stuckSeconds || Time.time < nextLog) return;
        nextLog = Time.time + 1f;

        object owner = OwnerField != null ? OwnerField.GetValue(tongue) : null;
        string ownerText = owner == null ? "沒有" : (owner is Component c ? $"{c.GetType().Name}({c.name})" : owner.GetType().Name);
        Debug.LogWarning($"[TongueBlock] 想伸舌頭 {Time.time - wantSince:F1} 秒但伸不出來:接手者={ownerText} 扳機={trig:F2} 麥克風在吹={micBlowing}"
                       + $" 吹龍偵測={(tongue.useDepth ? "開" : "關")} 扳機也能用={tongue.triggerAlsoWorks}"
                       + $" 膨脹校準中={(expansion != null && expansion.IsCalibrating)} 黏著={tongue.CaughtName ?? "無"}"
                       + $" 舌頭腳本啟用={tongue.isActiveAndEnabled} 伸出={tongue.Extension:F2}", this);
    }
}
