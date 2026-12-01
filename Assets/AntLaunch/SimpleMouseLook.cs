using UnityEngine;
using UnityEngine.InputSystem;

// 沒有頭盔時用滑鼠轉頭:Body 負責左右轉,Head 負責上下看。
// Play 時鎖定游標;Esc 解除;解除後在 Game 視窗點一下滑鼠左鍵重新鎖定。
// 不用 DebugInput,也不用滑鼠右鍵。
public class SimpleMouseLook : MonoBehaviour
{
    public Transform body;
    public Transform head;

    [Tooltip("每移動 1 像素轉幾度")]
    public float sensitivity = 0.1f;
    [Tooltip("往上看的最大角度(度)")]
    public float maxLookUp = 80f;
    [Tooltip("往下看的最大角度(度)")]
    public float maxLookDown = 80f;

    float yaw, pitch;

    void Start()
    {
        if (body != null) yaw = body.localEulerAngles.y;
        if (head != null)
        {
            pitch = head.localEulerAngles.x;
            if (pitch > 180f) pitch -= 360f;
        }
        Lock(true);
    }

    void OnDisable() { Lock(false); }

    void Update()
    {
        var kb = Keyboard.current;
        var mouse = Mouse.current;

        if (kb != null && kb.escapeKey.wasPressedThisFrame) Lock(false);
        else if (Cursor.lockState != CursorLockMode.Locked && mouse != null && mouse.leftButton.wasPressedThisFrame) Lock(true);

        if (mouse == null || Cursor.lockState != CursorLockMode.Locked) return;

        Vector2 d = mouse.delta.ReadValue() * sensitivity;
        yaw += d.x;
        // Unity 的 X 軸旋轉:正值 = 往下看
        pitch = Mathf.Clamp(pitch - d.y, -maxLookUp, maxLookDown);

        if (body != null) body.localRotation = Quaternion.Euler(0f, yaw, 0f);
        if (head != null) head.localRotation = Quaternion.Euler(pitch, 0f, 0f);
    }

    static void Lock(bool on)
    {
        Cursor.lockState = on ? CursorLockMode.Locked : CursorLockMode.None;
        Cursor.visible = !on;
    }
}
