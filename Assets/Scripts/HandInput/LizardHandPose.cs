using UnityEngine;

// 第一人稱蜥蜴手(FP_Hand_L / FP_Hand_R,手把錨點的子物件)在用手(手部追蹤)時對到真實手掌;手指不動(模型沒有骨架)。
// 拿手把時不動它,維持原本相對手把的位置(HandCalibration 調過的值)。
//
// 對法:FP_Hand 的位置、角度當初是用 ControllerHandProbe 量「真實手掌在手把座標裡的位置和角度」填的,
// 所以 FP_Hand 本身就代表手掌座標系(前 = 手掌→中指根部,上 = 手背)。用手時直接把 FP_Hand 放到 HandInput 的手掌位置、
// 手掌座標系,再加上 Inspector 的微調(Hand Mode Offset)。
// 同物件有 HandSurfaceStop(手穿進牆時停在牆面)時,改成把目標交給它,不直接設位置。
[DefaultExecutionOrder(-20)]   // LateUpdate 比 HandSurfaceStop 早
public class LizardHandPose : MonoBehaviour
{
    public HandInput.Side side = HandInput.Side.Left;
    [Tooltip("用手時,在手掌座標系裡再挪多少(真實公尺)")]
    public Vector3 handModeOffset = Vector3.zero;
    [Tooltip("用手時,在手掌座標系裡再轉多少(度)")]
    public Vector3 handModeEuler = Vector3.zero;
    [Tooltip("這隻手追蹤不到時把手模型藏起來")]
    public bool hideWhenNotTracked = true;

    HandSurfaceStop surfaceStop;
    Renderer[] renderers;
    bool wasHandMode;
    bool hidden;
    Vector3 controllerLocalPos;
    Quaternion controllerLocalRot;

    void Awake()
    {
        surfaceStop = GetComponent<HandSurfaceStop>();
        renderers = GetComponentsInChildren<Renderer>(true);
    }

    void OnDisable()
    {
        if (wasHandMode) ExitHandMode();
    }

    void LateUpdate()
    {
        var hi = HandInput.Instance;
        bool handMode = hi != null && hi.UsingHands;
        if (!handMode)
        {
            if (wasHandMode) ExitHandMode();
            return;
        }
        if (!wasHandMode)
        {
            wasHandMode = true;
            controllerLocalPos = transform.localPosition;
            controllerLocalRot = transform.localRotation;
        }

        var d = hi.Get(side);
        SetHidden(hideWhenNotTracked && !d.valid);
        if (!d.valid) return;

        Transform parent = transform.parent;
        float s = parent != null ? parent.lossyScale.x : 1f;   // 錨點縮放 = 玩家大小(真實公尺 → 世界)
        Quaternion rot = d.palmRotation * Quaternion.Euler(handModeEuler);
        Vector3 pos = d.palm + d.palmRotation * (handModeOffset * s);
        if (surfaceStop != null && surfaceStop.enabled) surfaceStop.SetPoseOverride(pos, rot);
        else transform.SetPositionAndRotation(pos, rot);
    }

    void ExitHandMode()
    {
        wasHandMode = false;
        SetHidden(false);
        if (surfaceStop != null) surfaceStop.ClearPoseOverride();
        transform.localPosition = controllerLocalPos;
        transform.localRotation = controllerLocalRot;
    }

    void SetHidden(bool h)
    {
        if (h == hidden) return;
        hidden = h;
        // 只關掉本來就開著的(左右手模型共用同一個 FBX,有些網格本來就是關的)
        foreach (var r in renderers)
        {
            if (r == null) continue;
            if (h) { if (r.enabled) { r.enabled = false; hiddenByMe.Add(r); } }
        }
        if (!h) { foreach (var r in hiddenByMe) if (r != null) r.enabled = true; hiddenByMe.Clear(); }
    }

    readonly System.Collections.Generic.List<Renderer> hiddenByMe = new System.Collections.Generic.List<Renderer>();
}
