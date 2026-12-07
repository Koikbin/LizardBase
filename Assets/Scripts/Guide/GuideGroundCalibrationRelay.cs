using UnityEngine;

// LizardLocomotion 地面校準完成(右手 B)時,發出引導事件 ground_calibrated。
public class GuideGroundCalibrationRelay : MonoBehaviour
{
    [Tooltip("留空 = 找場景裡第一個 LizardLocomotion")]
    public LizardLocomotion locomotion;
    public string eventName = "ground_calibrated";

    LizardLocomotion subscribed;

    void OnEnable() { Subscribe(false); }
    void Start() { Subscribe(true); }

    void OnDisable()
    {
        if (subscribed != null) subscribed.GroundCalibrated -= OnCalibrated;
        subscribed = null;
    }

    void Subscribe(bool warnIfMissing)
    {
        if (subscribed != null) return;
        if (locomotion == null) locomotion = FindFirstObjectByType<LizardLocomotion>();
        if (locomotion == null)
        {
            if (warnIfMissing) Debug.LogWarning("[Guide] 找不到 LizardLocomotion,地面校準不會發出事件。", this);
            return;
        }
        subscribed = locomotion;
        subscribed.GroundCalibrated += OnCalibrated;
    }

    void OnCalibrated() { GuideEvents.Raise(eventName); }
}
