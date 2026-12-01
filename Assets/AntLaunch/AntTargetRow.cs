using UnityEngine;
using UnityEngine.InputSystem;

// 把近、中、遠三個靶排成一列。距離是從觀看者(頭)往前量的水平距離(世界單位)。
// 開始時沿這個物件的 +Z 排;按 T(鍵盤)或右手 B(頭盔)重新排到目前視線的正前方。
public class AntTargetRow : MonoBehaviour
{
    // Play 中重新排列後發出(AntSwarm 用來清掉黏在靶上的螞蟻)
    public static event System.Action Rearranged;

    public AntTarget[] targets;
    [Tooltip("每個靶離觀看者的水平距離(世界單位),順序和 Targets 一樣")]
    public float[] distances = { 1.5f, 3f, 5f };
    [Tooltip("靶的直徑(世界單位)")]
    public float targetDiameter = 0.5f;
    [Tooltip("靶的厚度(世界單位)")]
    public float targetThickness = 0.04f;
    [Tooltip("靶中心離地高度(世界單位)")]
    public float centerHeight = 0.3f;
    [Tooltip("地面高度(世界 Y)")]
    public float groundY = 0f;

    [Header("重新排列")]
    [Tooltip("觀看者(頭)。重新排列時以它的位置和水平視線方向為準")]
    public Transform viewer;
    public bool rearrangeWithKeyT = true;
    [Tooltip("頭盔上用右手 B 重新排列(Editor 測試場景沒有 OVRManager,不要打開)")]
    public bool rearrangeWithRightB = false;

    void Start()
    {
        Arrange(transform.position, transform.forward);
    }

    void Update()
    {
        bool pressed = false;
        var kb = Keyboard.current;
        if (rearrangeWithKeyT && kb != null && kb.tKey.wasPressedThisFrame) pressed = true;
        if (rearrangeWithRightB && OVRInput.GetDown(OVRInput.Button.Two, OVRInput.Controller.RTouch)) pressed = true;
        if (pressed && viewer != null)
        {
            Arrange(viewer.position, viewer.forward);
            Debug.Log("[AntLaunch] 靶已重新排到視線前方");
        }
    }

    public void Arrange(Vector3 from, Vector3 forward)
    {
        if (targets == null) return;
        forward.y = 0f;
        if (forward.sqrMagnitude < 0.0001f) forward = Vector3.forward;
        forward.Normalize();

        for (int i = 0; i < targets.Length; i++)
        {
            if (targets[i] == null) continue;
            float d = distances != null && i < distances.Length ? distances[i] : 0f;
            Vector3 p = from + forward * d;
            p.y = groundY + centerHeight;
            Transform t = targets[i].transform;
            t.position = p;
            // 圓柱的軸是 Y:轉成軸朝向觀看者,圓面對著玩家
            t.rotation = Quaternion.LookRotation(forward) * Quaternion.Euler(90f, 0f, 0f);
            // 圓柱高 2 單位(scale 1 時),所以厚度要除以 2
            t.localScale = new Vector3(targetDiameter, targetThickness * 0.5f, targetDiameter);
        }
        if (Application.isPlaying) Rearranged?.Invoke();
    }
}
