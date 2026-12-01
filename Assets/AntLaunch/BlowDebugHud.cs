using UnityEngine;

// 簡單的 OnGUI HUD:顯示 BlowSource 的 IsBlowing、HoldSeconds、Power01、dropoutTolerance;
// OnBlowStart / OnBlowEnd 時 Debug.Log。
public class BlowDebugHud : MonoBehaviour
{
    public BlowSource source;
    [Tooltip("有指定就多顯示蓄力、發射次數、上一發結果")]
    public AntLauncher launcher;
    public int fontSize = 22;

    GUIStyle style;

    void OnEnable()
    {
        if (source == null) return;
        source.OnBlowStart += HandleStart;
        source.OnBlowEnd += HandleEnd;
    }

    void OnDisable()
    {
        if (source == null) return;
        source.OnBlowStart -= HandleStart;
        source.OnBlowEnd -= HandleEnd;
    }

    void HandleStart()
    {
        Debug.Log($"[BlowSource] 開始吹 t={Time.time:F2}");
    }

    void HandleEnd(float holdSeconds)
    {
        Debug.Log($"[BlowSource] 停止吹 t={Time.time:F2},連續吹了 {holdSeconds:F2} 秒");
    }

    void OnGUI()
    {
        if (style == null)
        {
            style = new GUIStyle(GUI.skin.label) { fontSize = fontSize };
            style.normal.textColor = Color.white;
        }

        string text;
        if (source == null) text = "BlowSource 沒有指定";
        else
        {
            text = $"IsBlowing: {source.IsBlowing}\n"
                 + $"HoldSeconds: {source.HoldSeconds:F2}\n"
                 + $"Power01: {source.Power01:F2}\n"
                 + $"dropoutTolerance: {source.dropoutTolerance:F2}";
            if (source is KeyboardBlowSource kb) text += $"\nsetPower(滾輪): {kb.setPower:F1}";
            if (launcher != null) text += "\n" + launcher.StatusText + "\n[T 把靶排到視線前方]";
            text += Cursor.lockState == CursorLockMode.Locked
                ? "\n[Esc 解除游標]"
                : "\n[點 Game 視窗重新鎖定游標]";
        }

        GUI.color = new Color(0f, 0f, 0f, 0.6f);
        float lines = launcher != null ? 15.5f : 7.5f;
        GUI.DrawTexture(new Rect(10, 10, 460, fontSize * lines), Texture2D.whiteTexture);
        GUI.color = Color.white;
        GUI.Label(new Rect(20, 15, 450, fontSize * lines), text, style);
    }
}
