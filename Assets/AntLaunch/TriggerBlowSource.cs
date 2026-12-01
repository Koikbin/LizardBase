using UnityEngine;

// 頭盔版的「吹」:手把食指扳機按超過 pressThreshold 算在吹。
// 力道:把扳機深度 [pressThreshold, 1] 重新對應成 [0, 1](否則力道永遠 ≥ pressThreshold,最短射程到不了)。
// 和 KeyboardBlowSource 一樣繼承 BlowSource,使用端不用改。
public class TriggerBlowSource : BlowSource
{
    [Tooltip("讀哪一隻手把的食指扳機(預設右手,和 FullTest 的舌頭一樣)")]
    public OVRInput.Controller controller = OVRInput.Controller.RTouch;
    [Tooltip("扳機按超過這個深度才算在吹(0~1)")]
    [Range(0.05f, 0.95f)]
    public float pressThreshold = 0.2f;

    // 此刻扳機的原始深度,給 HUD 顯示
    public float TriggerValue { get; private set; }

    protected override void Update()
    {
        TriggerValue = OVRInput.Get(OVRInput.Axis1D.PrimaryIndexTrigger, controller);
        base.Update();
    }

    protected override bool ReadRaw() => TriggerValue > pressThreshold;

    protected override float ReadPower01() => Mathf.InverseLerp(pressThreshold, 1f, TriggerValue);

    void OnValidate()
    {
        dropoutTolerance = Mathf.Max(0f, dropoutTolerance);
    }
}
