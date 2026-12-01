using UnityEngine;

// 頭盔版 HUD:在頭前方顯示 BlowSource 的狀態(VR 裡看不到 OnGUI,所以用 TextMeshPro 掛在頭底下)。
// OnBlowStart / OnBlowEnd 時 Debug.Log(頭盔上用 adb logcat 看)。
// 按右手 A 鍵循環切換 dropoutTolerance(頭盔上沒有 Inspector 可以改)。
// 文字用英文:TextMeshPro 預設字型沒有中文字。
public class BlowWorldHud : MonoBehaviour
{
    public BlowSource source;
    [Tooltip("有指定就多顯示蓄力、發射次數、上一發結果")]
    public AntLauncher launcher;
    [Tooltip("HUD 掛在哪個物件底下(頭,CenterEyeAnchor)")]
    public Transform head;
    [Tooltip("HUD 在頭座標的位置(頭底下的本地單位):x 左右、y 上下、z 前方距離")]
    public Vector3 offset = new Vector3(0f, -0.12f, 0.6f);
    public float fontSize = 0.2f;

    [Header("右手 A 鍵切換 dropoutTolerance")]
    public bool cycleDropoutWithA = true;
    public float[] dropoutChoices = { 0f, 0.15f, 0.3f };

    TMPro.TextMeshPro text;
    int dropoutIndex;
    float lastEndHold = -1f;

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

    void OnDestroy()
    {
        if (text != null) Destroy(text.gameObject);
    }

    void HandleStart()
    {
        Debug.Log($"[BlowSource] 開始吹 t={Time.time:F2}");
    }

    void HandleEnd(float holdSeconds)
    {
        lastEndHold = holdSeconds;
        Debug.Log($"[BlowSource] 停止吹 t={Time.time:F2},連續吹了 {holdSeconds:F2} 秒");
    }

    void Update()
    {
        if (source == null) return;

        if (cycleDropoutWithA && dropoutChoices != null && dropoutChoices.Length > 0 &&
            OVRInput.GetDown(OVRInput.Button.One, OVRInput.Controller.RTouch))
        {
            dropoutIndex = (dropoutIndex + 1) % dropoutChoices.Length;
            source.dropoutTolerance = dropoutChoices[dropoutIndex];
            Debug.Log($"[BlowSource] dropoutTolerance = {source.dropoutTolerance:F2}");
        }

        EnsureText();
        if (text == null) return;

        text.transform.localPosition = offset;
        text.transform.localRotation = Quaternion.identity;
        text.fontSize = fontSize;

        string s = $"IsBlowing: {source.IsBlowing}\n"
                 + $"HoldSeconds: {source.HoldSeconds:F2}\n"
                 + $"Power01: {source.Power01:F2}\n"
                 + $"dropoutTolerance: {source.dropoutTolerance:F2}  (A = change)\n"
                 + $"last hold: {(lastEndHold < 0f ? "-" : lastEndHold.ToString("F2"))} s";
        if (source is TriggerBlowSource t) s += $"\ntrigger: {t.TriggerValue:F2} (threshold {t.pressThreshold:F2})";
        if (launcher != null) s += "\n" + launcher.StatusText + "\n(B = move targets in front)";
        text.text = s;
        text.color = source.IsBlowing ? new Color(0.3f, 1f, 0.4f) : Color.white;
    }

    void EnsureText()
    {
        if (text != null || head == null) return;
        var go = new GameObject("BlowWorldHudText");
        go.transform.SetParent(head, false);
        text = go.AddComponent<TMPro.TextMeshPro>();
        text.alignment = TMPro.TextAlignmentOptions.TopLeft;
        text.textWrappingMode = TMPro.TextWrappingModes.NoWrap;
        text.rectTransform.sizeDelta = new Vector2(0.5f, 0.3f);
        // 永遠畫在最前面,不會被地面擋住(和 TongueTrigger 的提示文字一樣)
        Material m = text.fontMaterial;
        m.SetFloat(TMPro.ShaderUtilities.ShaderTag_ZTestMode, (float)UnityEngine.Rendering.CompareFunction.Always);
        m.renderQueue = 4000;
    }
}
