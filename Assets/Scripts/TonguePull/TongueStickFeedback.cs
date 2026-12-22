using System.Collections.Generic;
using UnityEngine;

// 舌頭黏住的回饋(2026-12-22 試玩):
//   1. 舌尖黏住時(TonguePull 累積中 / 抓穩)在黏住的點顯示一團會「啵啵」縮放的黏液球,旁邊幾顆小黏液跟著晃。
//   2. 抓穩後一直沒往後拉超過 Hint After Seconds 秒:字幕＋語音說 Pull Hint Line(用 MissionHub 的字幕位置),
//      同時在胸前顯示一雙半透明的「示範手」,重複做雙手往後拉的動作,開始拉或放開就收起來。
// 掛在場景任何地方(例如 TonguePull 同一個物件);欄位留空會自動找。
public class TongueStickFeedback : MonoBehaviour
{
    [Header("連結(留空 = 自動找)")]
    public TonguePull pull;
    public MissionHub hub;
    public Transform head;

    [Header("舌尖黏液球(真實公尺)")]
    public bool showBlob = true;
    [Min(0.001f)] public float blobRadiusMeters = 0.022f;
    [Tooltip("一秒縮放幾次")]
    [Min(0f)] public float blobPulsePerSecond = 2.5f;
    [Range(0f, 0.6f)] public float blobPulseAmount = 0.25f;
    public Color blobColor = new Color(1f, 0.45f, 0.6f, 0.9f);
    [Tooltip("抓穩那一刻黏液球顏色(累積中慢慢變過去)")]
    public Color blobLockedColor = new Color(1f, 0.85f, 0.35f, 0.95f);
    [Range(0, 6)] public int dropletCount = 3;

    [Header("一直沒往後拉的提示")]
    [Tooltip("抓穩後幾秒沒拉就提示")]
    [Min(0f)] public float hintAfterSeconds = 2.5f;
    [TextArea(1, 2)] public string pullHintLine = "雙手一起往後拉，把自己拉過去！";
    [Tooltip("顯示示範往後拉的半透明雙手")]
    public bool showGhostHands = true;
    public Color ghostColor = new Color(0.55f, 0.95f, 1f, 0.6f);
    [Tooltip("示範手離眼睛:左右、上下(負 = 低)(真實公尺)")]
    public Vector2 ghostOffsetMeters = new Vector2(0.17f, -0.2f);
    [Tooltip("往後拉:從眼睛前方多遠拉到多遠(真實公尺)")]
    public Vector2 ghostPullFromToMeters = new Vector2(0.45f, 0.12f);
    [Tooltip("拉一次幾秒(含停住、淡出)")]
    [Min(0.3f)] public float ghostCycleSeconds = 1.6f;

    public bool logEvents = true;

    Transform blobRoot;
    Transform[] droplets;
    Material blobMat, ghostMat;
    Transform ghostRoot, ghostLeft, ghostRight;
    float holdingSince = -1f;
    bool hintShown;
    float ghostStart;

    void Start()
    {
        if (pull == null) pull = FindFirstObjectByType<TonguePull>();
        if (hub == null) hub = FindFirstObjectByType<MissionHub>();
        if (pull == null) { Debug.LogWarning("[TongueStick] 找不到 TonguePull,黏住回饋不會出現", this); enabled = false; }
    }

    void OnDestroy()
    {
        if (blobRoot != null) Destroy(blobRoot.gameObject);
        if (ghostRoot != null) Destroy(ghostRoot.gameObject);
        if (blobMat != null) Destroy(blobMat);
        if (ghostMat != null) Destroy(ghostMat);
    }

    void LateUpdate()
    {
        if (head == null) head = GuideRigUtil.ResolveHead(null, null);
        var st = pull.CurrentState;
        bool stuck = st == TonguePull.State.Holding || st == TonguePull.State.Locked;
        float s = pull.PlayerSizeScale;

        // ---- 黏液球 ----
        if (stuck && showBlob)
        {
            EnsureBlob();
            if (!blobRoot.gameObject.activeSelf) { blobRoot.gameObject.SetActive(true); holdingSince = Time.time; }
            float t = Time.time - holdingSince;
            float pulse = 1f + blobPulseAmount * Mathf.Sin(t * blobPulsePerSecond * Mathf.PI * 2f);
            // 剛黏上去那一下「啪」:先大後縮回
            float splat = 1f + 0.6f * Mathf.Exp(-t * 10f);
            float r = blobRadiusMeters * s * pulse * splat;
            blobRoot.position = pull.AnchorPoint;
            if (head != null) blobRoot.rotation = Quaternion.LookRotation(pull.AnchorPoint - head.position);
            // 稍微壓扁(貼在表面上)
            blobRoot.localScale = new Vector3(r * 2.2f, r * 2.2f, r * 1.4f);
            Color c = st == TonguePull.State.Locked ? blobLockedColor : Color.Lerp(blobColor, blobLockedColor, pull.HoldProgress01 * 0.5f);
            blobMat.color = c;
            for (int i = 0; i < droplets.Length; i++)
            {
                float a = i * Mathf.PI * 2f / droplets.Length + t * 1.3f;
                float wob = 0.55f + 0.12f * Mathf.Sin(t * 6f + i * 2.1f);
                droplets[i].localPosition = new Vector3(Mathf.Cos(a) * wob, Mathf.Sin(a) * wob, -0.15f);
                droplets[i].localScale = Vector3.one * (0.32f + 0.08f * Mathf.Sin(t * 5f + i));
            }
        }
        else if (blobRoot != null && blobRoot.gameObject.activeSelf) blobRoot.gameObject.SetActive(false);

        // ---- 一直沒往後拉:提示 ----
        bool needHint = st == TonguePull.State.Locked && !pull.IsPulling && pull.LockedIdleSeconds >= hintAfterSeconds;
        if (st != TonguePull.State.Locked) hintShown = false;
        if (needHint && !hintShown)
        {
            hintShown = true;
            ghostStart = Time.time;
            if (hub != null) hub.Say(pullHintLine);
            if (logEvents) Debug.Log($"[TongueStick] 抓穩後 {pull.LockedIdleSeconds:F1} 秒沒往後拉,提示:{pullHintLine}", this);
        }
        bool ghost = showGhostHands && hintShown && st == TonguePull.State.Locked && !pull.IsPulling && head != null;
        if (ghost) UpdateGhost(s);
        else if (ghostRoot != null && ghostRoot.gameObject.activeSelf) ghostRoot.gameObject.SetActive(false);
    }

    // ---------- 黏液球 ----------

    void EnsureBlob()
    {
        if (blobRoot != null) return;
        blobMat = NewMaterial("舌尖黏液(執行時產生)", blobColor, false);
        blobRoot = Primitive(PrimitiveType.Sphere, "舌尖黏液球(執行時產生)", null, blobMat).transform;
        droplets = new Transform[dropletCount];
        for (int i = 0; i < dropletCount; i++)
            droplets[i] = Primitive(PrimitiveType.Sphere, "小黏液", blobRoot, blobMat).transform;
        blobRoot.gameObject.SetActive(false);
    }

    // ---------- 示範往後拉的手 ----------

    void UpdateGhost(float s)
    {
        EnsureGhost();
        if (!ghostRoot.gameObject.activeSelf) ghostRoot.gameObject.SetActive(true);
        Vector3 f = Vector3.ProjectOnPlane(head.forward, Vector3.up);
        if (f.sqrMagnitude < 1e-6f) f = Vector3.ProjectOnPlane(head.up, Vector3.up);
        Quaternion yaw = Quaternion.LookRotation(f.normalized, Vector3.up);
        ghostRoot.SetPositionAndRotation(head.position, yaw);
        ghostRoot.localScale = Vector3.one * s;

        // 一個循環:淡入 0.15 → 往後拉(前 60%)→ 停一下 → 淡出
        float u = ((Time.time - ghostStart) % ghostCycleSeconds) / ghostCycleSeconds;
        float move = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.1f, 0.65f, u));
        float z = Mathf.Lerp(ghostPullFromToMeters.x, ghostPullFromToMeters.y, move);
        float alpha = Mathf.Min(Mathf.InverseLerp(0f, 0.1f, u), 1f - Mathf.InverseLerp(0.8f, 1f, u));
        // 拉的時候手握起來一點(往後拉 = 抓住東西)
        float grip = move;
        PoseHand(ghostLeft, -ghostOffsetMeters.x, z, grip);
        PoseHand(ghostRight, ghostOffsetMeters.x, z, grip);
        Color c = ghostColor; c.a *= Mathf.Clamp01(alpha);
        ghostMat.color = c;
    }

    void PoseHand(Transform hand, float x, float z, float grip)
    {
        hand.localPosition = new Vector3(x, ghostOffsetMeters.y, z);
        // 手指往下彎:每根手指的根部轉 grip × 70°
        for (int i = 0; i < hand.childCount; i++)
        {
            var finger = hand.GetChild(i);
            if (!finger.name.StartsWith("指")) continue;
            finger.localRotation = Quaternion.Euler(grip * 70f, 0f, 0f);
        }
    }

    void EnsureGhost()
    {
        if (ghostRoot != null) return;
        ghostMat = NewMaterial("示範手(執行時產生)", ghostColor, true);
        ghostRoot = new GameObject("示範往後拉的手(執行時產生)").transform;
        ghostLeft = BuildHand("左手", -1f);
        ghostRight = BuildHand("右手", 1f);
        ghostRoot.gameObject.SetActive(false);
    }

    // 簡單的手:手掌(壓扁的球)+ 四根手指 + 大拇指。單位 = 真實公尺,手心朝下、手指朝前
    Transform BuildHand(string name, float side)
    {
        var hand = new GameObject(name).transform;
        hand.SetParent(ghostRoot, false);
        var palm = Primitive(PrimitiveType.Sphere, "手掌", hand, ghostMat).transform;
        palm.localScale = new Vector3(0.08f, 0.025f, 0.09f);
        for (int i = 0; i < 4; i++)
        {
            float fx = (-0.03f + i * 0.02f) * side;
            float len = i == 0 || i == 3 ? 0.055f : 0.068f;
            var joint = new GameObject("指" + i).transform;   // 手指根部(彎曲用)
            joint.SetParent(hand, false);
            joint.localPosition = new Vector3(fx, 0f, 0.04f);
            var fg = Primitive(PrimitiveType.Capsule, "手指", joint, ghostMat).transform;
            fg.localRotation = Quaternion.Euler(90f, 0f, 0f);
            fg.localPosition = new Vector3(0f, 0f, len * 0.5f);
            fg.localScale = new Vector3(0.017f, len * 0.5f, 0.017f);
        }
        var thumb = Primitive(PrimitiveType.Capsule, "大拇指", hand, ghostMat).transform;
        // 大拇指在內側(左手在右邊、右手在左邊)
        thumb.localPosition = new Vector3(-0.045f * side, -0.005f, 0.015f);
        thumb.localRotation = Quaternion.Euler(90f, 0f, 0f) * Quaternion.Euler(0f, 0f, 40f * side);
        thumb.localScale = new Vector3(0.019f, 0.03f, 0.019f);
        return hand;
    }

    // ---------- 工具 ----------

    static GameObject Primitive(PrimitiveType type, string name, Transform parent, Material mat)
    {
        var go = GameObject.CreatePrimitive(type);
        go.name = name;
        var col = go.GetComponent<Collider>();
        if (col != null) Destroy(col);
        var r = go.GetComponent<MeshRenderer>();
        r.sharedMaterial = mat;
        r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        r.receiveShadows = false;
        if (parent != null) go.transform.SetParent(parent, false);
        return go;
    }

    // UI/Default:透明、不受光;onTop = 不被地面擋住
    static Material NewMaterial(string name, Color color, bool onTop)
    {
        var shader = Shader.Find("UI/Default");
        if (shader == null) shader = Shader.Find("Sprites/Default");
        var m = new Material(shader) { name = name, color = color, renderQueue = onTop ? 4000 : 3100 };
        if (onTop) m.SetInt("unity_GUIZTestMode", (int)UnityEngine.Rendering.CompareFunction.Always);
        else m.SetInt("unity_GUIZTestMode", (int)UnityEngine.Rendering.CompareFunction.LessEqual);
        return m;
    }
}
