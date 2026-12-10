using System.Collections.Generic;
using System.Text;
using TMPro;
using UnityEngine;

// HandTrackingProbe 的面板:數據文字 + 用食指戳的按鈕(手部追蹤時沒有手把,所以用戳的)。
// 面板固定在世界座標(戳的時候才不會跟著頭晃),開始時和按「重設面板」時擺到頭前方。
// Editor 測試用鍵盤:W = Wide Motion Mode、R = 錄製、1~6 = 標記 a~f、0 = 清除標記、P = 往後拉次數歸零、C = 重設面板、L = 吹氣延遲量測開關。
public class HandProbeHud : MonoBehaviour
{
    public HandProbe probe;
    public BlowLatencyProbe latency;
    public TMP_FontAsset font;

    [Header("擺放(公尺)")]
    public float distance = 0.45f;
    public float drop = 0.22f;
    [Tooltip("食指指尖離按鈕中心多近算按到")]
    public float pokeRadius = 0.03f;
    [Tooltip("按一下之後多久內不再觸發")]
    public float pokeCooldown = 0.6f;

    [Header("高度標記(公尺,離地)。坐姿膝蓋、坐姿大腿、站姿腰")]
    public float kneeHeight = 0.5f;
    public float thighHeight = 0.62f;
    public float waistHeight = 1.0f;
    public Transform markers;   // Builder 建好的高度標記(跟著面板的水平位置擺)

    class Button
    {
        public string id;
        public Transform t;
        public Renderer r;
        public TextMeshPro label;
        public float lastPoke = -10f;
        public bool inside;
    }

    readonly List<Button> buttons = new List<Button>();
    TextMeshPro text;
    Transform panel;
    bool placed;
    readonly StringBuilder sb = new StringBuilder(2048);
    Material btnMat;

    static readonly Color Off = new Color(0.25f, 0.28f, 0.32f);
    static readonly Color On = new Color(0.2f, 0.65f, 0.35f);
    static readonly Color Rec = new Color(0.8f, 0.2f, 0.2f);
    static readonly Color Flash = new Color(1f, 0.85f, 0.3f);

    void Start()
    {
        if (probe == null) probe = FindFirstObjectByType<HandProbe>();
        if (latency == null) latency = FindFirstObjectByType<BlowLatencyProbe>();
        BuildPanel();
    }

    void BuildPanel()
    {
        panel = new GameObject("HandProbe 面板").transform;
        var bg = GameObject.CreatePrimitive(PrimitiveType.Quad);
        Destroy(bg.GetComponent<Collider>());
        bg.transform.SetParent(panel, false);
        bg.transform.localPosition = new Vector3(0f, 0.06f, 0.01f);
        bg.transform.localScale = new Vector3(0.62f, 0.42f, 1f);
        var bgMat = new Material(Shader.Find("Universal Render Pipeline/Unlit"));
        bgMat.color = new Color(0.05f, 0.06f, 0.08f);
        bg.GetComponent<Renderer>().sharedMaterial = bgMat;

        text = new GameObject("數據").AddComponent<TextMeshPro>();
        text.transform.SetParent(panel, false);
        text.transform.localPosition = new Vector3(0f, 0.15f, 0f);
        text.rectTransform.sizeDelta = new Vector2(0.6f, 0.24f);
        text.fontSize = 0.11f;
        text.alignment = TextAlignmentOptions.TopLeft;
        text.enableWordWrapping = false;
        if (font != null) text.font = font;

        btnMat = new Material(Shader.Find("Universal Render Pipeline/Unlit"));
        string[] row1 = { "wmm", "rec", "pull0", "thr-", "thr+", "lat", "place" };
        string[] row2 = { "a", "b", "c", "d", "e", "f", "-" };
        for (int i = 0; i < row1.Length; i++) AddButton(row1[i], new Vector3(-0.255f + i * 0.085f, -0.03f, 0f));
        for (int i = 0; i < row2.Length; i++) AddButton(row2[i], new Vector3(-0.255f + i * 0.085f, -0.105f, 0f));
    }

    void AddButton(string id, Vector3 local)
    {
        var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
        Destroy(go.GetComponent<Collider>());
        go.name = "按鈕 " + id;
        go.transform.SetParent(panel, false);
        go.transform.localPosition = local;
        go.transform.localScale = new Vector3(0.07f, 0.055f, 0.02f);
        var r = go.GetComponent<Renderer>();
        r.material = new Material(btnMat);
        var label = new GameObject("字").AddComponent<TextMeshPro>();
        label.transform.SetParent(panel, false);
        label.transform.localPosition = local + new Vector3(0f, 0f, -0.012f);
        label.rectTransform.sizeDelta = new Vector2(0.07f, 0.055f);
        label.fontSize = 0.12f;
        label.alignment = TextAlignmentOptions.Center;
        label.enableWordWrapping = false;
        label.color = Color.white;
        if (font != null) label.font = font;
        buttons.Add(new Button { id = id, t = go.transform, r = r, label = label });
    }

    void Place()
    {
        var rig = probe != null ? probe.rig : FindFirstObjectByType<OVRCameraRig>();
        var head = rig != null ? rig.centerEyeAnchor : null;
        if (head == null) return;
        Vector3 fwd = Vector3.ProjectOnPlane(head.forward, Vector3.up);
        if (fwd.sqrMagnitude < 1e-4f) fwd = Vector3.forward;
        fwd.Normalize();
        panel.position = head.position + fwd * distance + Vector3.down * drop;
        panel.rotation = Quaternion.LookRotation(fwd, Vector3.up);
        if (markers != null && rig.trackingSpace != null)
        {
            // 高度標記放在面板前方再遠一點、離地高度照設定
            Vector3 p = head.position + fwd * (distance + 0.35f);
            float floorY = rig.trackingSpace.position.y;
            markers.SetPositionAndRotation(new Vector3(p.x, floorY, p.z), Quaternion.LookRotation(fwd, Vector3.up));
            SetMarker("膝蓋", kneeHeight);
            SetMarker("大腿", thighHeight);
            SetMarker("腰", waistHeight);
        }
        placed = true;
    }

    void SetMarker(string name, float h)
    {
        var m = markers.Find(name);
        if (m != null) m.localPosition = new Vector3(0f, h, 0f);
    }

    void Update()
    {
        if (!placed && Time.time > 1f) Place();
        HandleKeys();
        HandlePokes();
        RefreshButtons();
        RefreshText();
    }

    void HandleKeys()
    {
        var kb = UnityEngine.InputSystem.Keyboard.current;
        if (kb == null) return;
        if (kb.wKey.wasPressedThisFrame) Press("wmm");
        if (kb.rKey.wasPressedThisFrame) Press("rec");
        if (kb.pKey.wasPressedThisFrame) Press("pull0");
        if (kb.cKey.wasPressedThisFrame) Press("place");
        if (kb.lKey.wasPressedThisFrame) Press("lat");
        if (kb.digit0Key.wasPressedThisFrame) Press("-");
        if (kb.digit1Key.wasPressedThisFrame) Press("a");
        if (kb.digit2Key.wasPressedThisFrame) Press("b");
        if (kb.digit3Key.wasPressedThisFrame) Press("c");
        if (kb.digit4Key.wasPressedThisFrame) Press("d");
        if (kb.digit5Key.wasPressedThisFrame) Press("e");
        if (kb.digit6Key.wasPressedThisFrame) Press("f");
    }

    void HandlePokes()
    {
        Vector3? l = Tip(probe != null ? probe.leftSkeleton : null);
        Vector3? r = Tip(probe != null ? probe.rightSkeleton : null);
        foreach (var b in buttons)
        {
            bool inside = Near(l, b) || Near(r, b);
            if (inside && !b.inside && Time.time - b.lastPoke > pokeCooldown)
            {
                b.lastPoke = Time.time;
                Press(b.id);
            }
            b.inside = inside;
        }
    }

    bool Near(Vector3? tip, Button b) => tip.HasValue && Vector3.Distance(tip.Value, b.t.position) < pokeRadius;

    static Vector3? Tip(OVRSkeleton sk)
    {
        if (sk == null || !sk.IsInitialized || !sk.IsDataValid || sk.Bones == null) return null;
        foreach (var bone in sk.Bones) if (bone.Id == OVRSkeleton.BoneId.XRHand_IndexTip) return bone.Transform.position;
        return null;
    }

    void Press(string id)
    {
        if (probe == null) return;
        switch (id)
        {
            case "wmm": probe.WideMotionMode = !probe.WideMotionMode; Debug.Log("[HandProbe] Wide Motion Mode " + (probe.WideMotionMode ? "開" : "關")); break;
            case "rec": probe.SetRecording(!probe.recording); break;
            case "pull0": probe.ResetPullCount(); break;
            case "thr-": probe.pullSpeedThreshold = Mathf.Max(0.05f, probe.pullSpeedThreshold - 0.05f); break;
            case "thr+": probe.pullSpeedThreshold += 0.05f; break;
            case "place": Place(); break;
            case "lat": if (latency != null) latency.measure = !latency.measure; break;
            case "-": probe.marker = ""; break;
            default: probe.marker = id; probe.ResetPullCount(); Debug.Log("[HandProbe] 標記 " + id); break;
        }
    }

    void RefreshButtons()
    {
        foreach (var b in buttons)
        {
            string label;
            Color c = Off;
            switch (b.id)
            {
                case "wmm": label = probe.WideMotionMode ? "WMM 開" : "WMM 關"; if (probe.WideMotionMode) c = On; break;
                case "rec": label = probe.recording ? "停止錄" : "開始錄"; if (probe.recording) c = Rec; break;
                case "pull0": label = "次數歸零"; break;
                case "thr-": label = "門檻-"; break;
                case "thr+": label = "門檻+"; break;
                case "lat": label = latency != null && latency.measure ? "延遲 開" : "延遲 關"; if (latency != null && latency.measure) c = On; break;
                case "place": label = "重設面板"; break;
                case "-": label = "清標記"; break;
                default: label = b.id; if (probe.marker == b.id) c = On; break;
            }
            if (Time.time - b.lastPoke < 0.15f) c = Flash;
            b.label.text = label;
            b.r.material.color = c;
        }
    }

    void RefreshText()
    {
        if (probe == null || text == null) return;
        sb.Clear();
        sb.Append($"<b>WMM {(probe.WideMotionMode ? "開" : "關")}</b>  標記 {(string.IsNullOrEmpty(probe.marker) ? "-" : probe.marker)}  ");
        sb.Append(probe.recording ? $"<color=#FF6060>錄製中 {probe.RowsWritten} 行</color>" : "未錄製").Append('\n');
        sb.Append($"頭高 {probe.HeadHeight:F2}m  雙手往後拉 <b>{probe.PullCount}</b> 次(門檻 {probe.pullSpeedThreshold:F2} m/s)\n");
        Hand("左", probe.left);
        Hand("右", probe.right);
        sb.Append($"上半身 權限{(probe.BodyPermission ? "有" : "無")} {(probe.BodyRunning ? "運作中" : "沒在跑")} 信心 {probe.BodyConfidence:F2} {probe.BodyCalibration}");
        sb.Append($"  High 精度{(probe.FidelityRequestOk ? "OK" : "?")}\n");
        if (latency != null && latency.measure) sb.Append(latency.Summary);
        text.text = sb.ToString();
    }

    void Hand(string name, HandProbe.HandData d)
    {
        if (!d.tracked) { sb.Append($"{name}: <color=#888>沒追蹤</color>\n"); return; }
        sb.Append($"{name}: {d.confidence}{(d.inferred ? " <color=#FFD020>推算</color>" : "")}  離地 {d.heightFromFloor:F2} 離頭 {d.heightFromHead:F2}  ");
        sb.Append($"捏 {d.pinch[1]:F2}{(d.anyPinch ? "<color=#FFD020>●</color>" : "")}  握拳 {d.fist01:F2}  後 {d.backSpeed:F2}");
        sb.Append(d.elbowValid ? $"  肘 抬{d.elbowLiftDeg:F0}° 彎{d.elbowFlexDeg:F0}°" : "  肘 -").Append('\n');
    }
}
