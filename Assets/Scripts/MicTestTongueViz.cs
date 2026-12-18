using UnityEngine;

// MicTest 專用的舌頭動畫：沒有碰撞、不會黏東西，只用來看麥克風偵測的即時效果。
// 長度規則和 TongueTrigger 的 MicOnly 一樣：閘門開 = 長度跟著 BlowLevel01；閘門關 = 每秒縮回 retractPerSecond。
// 由 MicTestBootstrap 建立，掛在攝影機（CenterEyeAnchor）底下，從視線下方往前伸。
public class MicTestTongueViz : MonoBehaviour
{
    public BlowMicDetector mic;

    [Header("外觀")]
    [Tooltip("完全伸出時的長度（公尺）")]
    public float maxLength = 0.8f;
    [Tooltip("舌根相對攝影機的位置（公尺）")]
    public Vector3 rootOffset = new Vector3(0f, -0.12f, 0.12f);
    [Tooltip("往下傾斜幾度，免得擋住 HUD")]
    public float pitchDownDegrees = 8f;
    public float rootWidth = 0.035f;
    public float tipWidth = 0.012f;
    public Color color = new Color(0.95f, 0.35f, 0.5f, 1f);
    [Tooltip("舌頭左右擺動的幅度（公尺，完全伸出時）")]
    public float wobbleAmplitude = 0.015f;
    public float wobbleSpeed = 9f;

    [Header("長度（和 TongueTrigger MicOnly 相同）")]
    [Tooltip("閘門關閉後縮回的速度（0~1 長度/秒），同 TongueTrigger.micRetractPerSecond")]
    public float retractPerSecond = 5f;

    public float Length01 { get; private set; }

    const int Points = 24;
    LineRenderer _body, _forkL, _forkR;
    Transform _root;

    void Start()
    {
        if (mic == null) mic = FindAnyObjectByType<BlowMicDetector>();

        Transform anchor = null;
        var rig = FindAnyObjectByType<OVRCameraRig>();
        if (rig != null) anchor = rig.centerEyeAnchor;
        if (anchor == null && Camera.main != null) anchor = Camera.main.transform;
        if (anchor == null) { Debug.LogWarning("[MicTestTongueViz] 找不到攝影機，舌頭沒建立"); enabled = false; return; }

        _root = new GameObject("TongueRoot").transform;
        _root.SetParent(anchor, false);
        _root.localPosition = rootOffset;
        _root.localRotation = Quaternion.Euler(pitchDownDegrees, 0f, 0f);
        transform.SetParent(_root, false);

        var mat = MakeMaterial();
        _body = MakeLine("Body", Points, mat);
        var w = new AnimationCurve(new Keyframe(0f, rootWidth), new Keyframe(1f, tipWidth));
        _body.widthCurve = w;
        _body.widthMultiplier = 1f;
        _forkL = MakeLine("ForkL", 2, mat);
        _forkR = MakeLine("ForkR", 2, mat);
        foreach (var f in new[] { _forkL, _forkR })
        {
            f.widthCurve = new AnimationCurve(new Keyframe(0f, tipWidth), new Keyframe(1f, tipWidth * 0.3f));
            f.widthMultiplier = 1f;
        }
    }

    void Update()
    {
        if (_body == null) return;
        if (mic == null) mic = FindAnyObjectByType<BlowMicDetector>();

        // 和 TongueTrigger.ReadBlow01（MicOnly）相同
        if (mic != null && mic.IsBlowing) Length01 = Mathf.Clamp01(mic.BlowLevel01);
        else Length01 = Mathf.MoveTowards(Length01, 0f, retractPerSecond * Time.deltaTime);

        float len = Length01 * maxLength;
        bool show = len > 0.005f;
        _body.enabled = _forkL.enabled = _forkR.enabled = show;
        if (!show) return;

        // 身體：沿著本地 z 往前，越往前擺越大
        float t0 = Time.time * wobbleSpeed;
        Vector3 prev = Vector3.zero, tip = Vector3.zero, dir = Vector3.forward;
        for (int i = 0; i < Points; i++)
        {
            float s = i / (float)(Points - 1);
            float x = Mathf.Sin(t0 - s * 4f) * wobbleAmplitude * Length01 * s * s;
            float y = -0.02f * s * s * Length01;   // 尾端稍微往下垂
            var p = new Vector3(x, y, s * len);
            _body.SetPosition(i, p);
            if (i == Points - 1) { tip = p; dir = (p - prev).normalized; }
            prev = p;
        }

        // 舌尖分岔
        float forkLen = Mathf.Min(0.04f, len * 0.15f);
        Vector3 side = Vector3.Cross(Vector3.up, dir).normalized;
        _forkL.SetPosition(0, tip);
        _forkL.SetPosition(1, tip + (dir - side * 0.6f).normalized * forkLen);
        _forkR.SetPosition(0, tip);
        _forkR.SetPosition(1, tip + (dir + side * 0.6f).normalized * forkLen);
    }

    LineRenderer MakeLine(string name, int count, Material mat)
    {
        var go = new GameObject(name);
        go.layer = 2; // Ignore Raycast
        go.transform.SetParent(transform, false);
        var lr = go.AddComponent<LineRenderer>();
        lr.useWorldSpace = false;
        lr.positionCount = count;
        lr.sharedMaterial = mat;
        lr.startColor = lr.endColor = color;
        lr.numCapVertices = 4;
        lr.numCornerVertices = 2;
        lr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        lr.receiveShadows = false;
        return lr;
    }

    Material MakeMaterial()
    {
        Shader sh = Shader.Find("Universal Render Pipeline/Unlit");
        if (sh == null) sh = Shader.Find("Sprites/Default");
        if (sh == null) sh = Shader.Find("Unlit/Color");
        var m = new Material(sh);
        if (m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", color);
        if (m.HasProperty("_Color")) m.SetColor("_Color", color);
        return m;
    }
}
