using UnityEngine;

// 膨脹手勢示範(2026-12-22):天敵關天敵預告要啄、玩家的手或手肘沒張開時,在眼前顯示一個半透明的「示範身體」,
// 重複做「雙手從胸前往兩旁抬高張開、手肘抬到肩膀高、手臂伸直」的動作。
// 示範身體背對玩家(玩家看到它的背),左手就是玩家的左手。哪裡沒做好就把那一段塗成橘色:
//   手肘 = 上臂和手肘關節、距離 = 前臂和手、兩手一高一低 = 兩隻手、追蹤不到 = 那隻手。
// 只負責畫,什麼時候顯示由 HeronLevel 決定(Show / Hide)。畫法和 TongueStickFeedback 的示範手一樣(程式產生、畫在最上層)。
public class InflateGestureCoach : MonoBehaviour
{
    public Transform head;

    [Header("外觀")]
    public Color ghostColor = new Color(0.55f, 0.95f, 1f, 0.6f);
    [Tooltip("示範身體(頭、軀幹)比手臂淡多少(乘在 alpha 上)")]
    [Range(0f, 1f)] public float bodyAlphaMul = 0.45f;
    [Tooltip("沒做好的部位的顏色")]
    public Color highlightColor = new Color(1f, 0.55f, 0.15f, 0.9f);
    [Tooltip("示範身體的肩膀在眼睛前方多遠、往下多少(真實公尺)")]
    public Vector2 forwardDownMeters = new Vector2(0.8f, 0.3f);
    [Tooltip("一次「收起來 → 張開 → 撐住 → 淡出」幾秒(不播收回)")]
    [Min(0.5f)] public float cycleSeconds = 3f;
    [Tooltip("勾選 = 示範跟著視線上下(抬頭看天敵時也看得到);不勾 = 舊版,只跟水平方向、固定在眼睛下方")]
    public bool followGaze = true;
    [Tooltip("跟著視線時往下偏的比例(乘 Forward Down 的往下距離)")]
    [Range(0f, 1f)] public float gazeDownMul = 0.5f;
    [Tooltip("跟著視線移動的平滑時間(秒)")]
    [Min(0f)] public float followSmoothSeconds = 0.15f;
    Vector3 shownPos, placedVel;
    bool placed;

    [Header("身體尺寸(真實公尺)")]
    public float shoulderHalfWidth = 0.18f;
    public float upperArmLength = 0.27f;
    public float forearmLength = 0.25f;

    public enum Part { None = 0, Elbow = 1, Distance = 2, Height = 4, LeftLost = 8, RightLost = 16 }

    Transform root;
    Material bodyMat, armMat, hiMat;
    Transform torso, headBall, shoulderBar;
    Arm left, right;
    float start;
    Part problems;

    class Arm
    {
        public float side;
        public Transform upper, elbowBall, fore, hand;
    }

    public bool Showing => root != null && root.gameObject.activeSelf;

    /// 顯示(或繼續顯示)示範動作;problems = 哪些部位要塗成橘色;sizeScale = 玩家目前的世界縮放(rig 的縮放)
    public void Show(Part what, float sizeScale)
    {
        if (head == null) head = GuideRigUtil.ResolveHead(null, null);
        if (head == null) return;
        Ensure();
        if (!root.gameObject.activeSelf) { root.gameObject.SetActive(true); start = Time.time; placed = false; }
        problems = what;
        Pose(sizeScale);
    }

    public void Hide()
    {
        if (root != null && root.gameObject.activeSelf) root.gameObject.SetActive(false);
    }

    void OnDestroy()
    {
        if (root != null) Destroy(root.gameObject);
        if (bodyMat != null) Destroy(bodyMat);
        if (armMat != null) Destroy(armMat);
        if (hiMat != null) Destroy(hiMat);
    }

    // ---------- 動作 ----------

    void Pose(float s)
    {
        Vector3 f = Vector3.ProjectOnPlane(head.forward, Vector3.up);
        if (f.sqrMagnitude < 1e-6f) f = Vector3.ProjectOnPlane(head.up, Vector3.up);
        Quaternion yaw = Quaternion.LookRotation(f.normalized, Vector3.up);
        // 2026-12-22 試玩:玩家抬頭看天敵時示範在視線下面看不到 → 位置跟著視線上下(沿著眼睛看的方向往前、再往下一點),
        // 身體本身保持直立(只跟水平方向)。平滑跟隨,頭晃一下不會抖
        Vector3 want = head.position + head.forward * (forwardDownMeters.x * s) - Vector3.up * (forwardDownMeters.y * s * (followGaze ? gazeDownMul : 1f));
        if (!followGaze) want = head.position + yaw * new Vector3(0f, -forwardDownMeters.y, forwardDownMeters.x) * s;
        if (!placed || followSmoothSeconds <= 0f) { shownPos = want; placedVel = Vector3.zero; placed = true; }
        else shownPos = Vector3.SmoothDamp(shownPos, want, ref placedVel, followSmoothSeconds, Mathf.Infinity, Time.unscaledDeltaTime);
        root.SetPositionAndRotation(shownPos, yaw);
        root.localScale = Vector3.one * s;

        // 一個循環:淡入收著(0~0.1)→ 張開(0.1~0.4)→ 張開撐住(0.4~0.88)→ 張開的樣子淡出(0.88~1),下一輪再從收著開始。
        // 2026-12-22 試玩:原本最後一段會「收回」,玩家以為要把手縮回去 → 不再播收回,只播「張開並撐住」
        float u = ((Time.time - start) % cycleSeconds) / cycleSeconds;
        float open = u < 0.1f ? 0f
                   : u < 0.4f ? Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.1f, 0.4f, u))
                   : 1f;
        // 撐住時手臂再往外推一點點(脈動),強調「張開、撐住」
        float pulse = u >= 0.4f && u < 0.88f ? 0.06f * Mathf.Sin(Mathf.InverseLerp(0.4f, 0.88f, u) * Mathf.PI * 3f) : 0f;
        open = Mathf.Clamp(open + Mathf.Max(0f, pulse), 0f, 1.06f);
        float alpha = Mathf.Min(Mathf.InverseLerp(0f, 0.1f, u), 1f - Mathf.InverseLerp(0.88f, 1f, u));

        PoseArm(left, open);
        PoseArm(right, open);

        Color c = ghostColor; c.a *= alpha;
        armMat.color = c;
        Color b = ghostColor; b.a *= alpha * bodyAlphaMul;
        bodyMat.color = b;
        // 橘色閃爍,吸引注意
        Color h = highlightColor; h.a *= alpha * (0.75f + 0.25f * Mathf.Sin(Time.time * 10f));
        hiMat.color = h;

        bool elbowBad = (problems & Part.Elbow) != 0;
        bool distBad = (problems & Part.Distance) != 0;
        bool heightBad = (problems & Part.Height) != 0;
        Paint(left, elbowBad, distBad || heightBad || (problems & Part.LeftLost) != 0);
        Paint(right, elbowBad, distBad || heightBad || (problems & Part.RightLost) != 0);
    }

    // 上臂:從往下偏前(收著)抬到往旁邊平舉(張開);前臂:從往前內彎(手在胸前)伸直
    void PoseArm(Arm a, float open)
    {
        float abd = Mathf.LerpUnclamped(15f, 90f, open);    // 外展(和往下的夾角),就是 ElbowTracker 量的角度
        float fwd = Mathf.Lerp(35f, 0f, open);     // 往前抬
        float bend = Mathf.Lerp(1f, 0.03f, open);  // 手肘彎曲程度
        float r = abd * Mathf.Deg2Rad;
        Vector3 upperDir = new Vector3(a.side * Mathf.Sin(r), -Mathf.Cos(r), 0f);
        upperDir = Quaternion.AngleAxis(-fwd, Vector3.right) * upperDir;
        Vector3 bentDir = new Vector3(-a.side * 0.35f, 0.25f, 1f).normalized;
        Vector3 foreDir = Vector3.Slerp(upperDir, bentDir, bend);

        Vector3 shoulder = new Vector3(a.side * shoulderHalfWidth, 0f, 0f);
        Vector3 elbow = shoulder + upperDir * upperArmLength;
        Vector3 wrist = elbow + foreDir * forearmLength;
        Segment(a.upper, shoulder, elbow, 0.055f);
        a.elbowBall.localPosition = elbow;
        Segment(a.fore, elbow, wrist, 0.045f);
        a.hand.localPosition = wrist + foreDir * 0.05f;
        a.hand.localRotation = Quaternion.LookRotation(foreDir, Vector3.up);   // 手心朝下(前臂不會朝正上方)
    }

    static void Segment(Transform t, Vector3 a, Vector3 b, float thick)
    {
        Vector3 d = b - a;
        float len = d.magnitude;
        t.localPosition = (a + b) * 0.5f;
        t.localRotation = Quaternion.FromToRotation(Vector3.up, d / Mathf.Max(len, 1e-5f));
        t.localScale = new Vector3(thick, len * 0.5f, thick);   // Capsule 高 2、直徑 1
    }

    void Paint(Arm a, bool upperHi, bool lowerHi)
    {
        Set(a.upper, upperHi ? hiMat : armMat);
        Set(a.elbowBall, upperHi ? hiMat : armMat);
        Set(a.fore, lowerHi ? hiMat : armMat);
        Set(a.hand, lowerHi ? hiMat : armMat);
    }

    static void Set(Transform t, Material m)
    {
        var r = t.GetComponent<MeshRenderer>();
        if (r != null && r.sharedMaterial != m) r.sharedMaterial = m;
    }

    // ---------- 建立 ----------

    void Ensure()
    {
        if (root != null) return;
        bodyMat = NewMaterial("示範身體(執行時產生)", ghostColor);
        armMat = NewMaterial("示範手臂(執行時產生)", ghostColor);
        hiMat = NewMaterial("示範手臂_沒做好(執行時產生)", highlightColor);
        root = new GameObject("膨脹手勢示範(執行時產生)").transform;

        headBall = Primitive(PrimitiveType.Sphere, "頭", root, bodyMat).transform;
        headBall.localPosition = new Vector3(0f, 0.2f, 0f);
        headBall.localScale = new Vector3(0.17f, 0.2f, 0.17f);
        shoulderBar = Primitive(PrimitiveType.Capsule, "肩膀", root, bodyMat).transform;
        Segment(shoulderBar, new Vector3(-shoulderHalfWidth, 0f, 0f), new Vector3(shoulderHalfWidth, 0f, 0f), 0.06f);
        torso = Primitive(PrimitiveType.Capsule, "軀幹", root, bodyMat).transform;
        torso.localPosition = new Vector3(0f, -0.22f, 0f);
        torso.localScale = new Vector3(0.26f, 0.24f, 0.14f);

        left = BuildArm("左手臂", -1f);
        right = BuildArm("右手臂", 1f);
        root.gameObject.SetActive(false);
    }

    Arm BuildArm(string name, float side)
    {
        var a = new Arm { side = side };
        var parent = new GameObject(name).transform;
        parent.SetParent(root, false);
        a.upper = Primitive(PrimitiveType.Capsule, "上臂", parent, armMat).transform;
        a.elbowBall = Primitive(PrimitiveType.Sphere, "手肘", parent, armMat).transform;
        a.elbowBall.localScale = Vector3.one * 0.07f;
        a.fore = Primitive(PrimitiveType.Capsule, "前臂", parent, armMat).transform;
        a.hand = Primitive(PrimitiveType.Sphere, "手掌", parent, armMat).transform;
        a.hand.localScale = new Vector3(0.08f, 0.03f, 0.1f);
        return a;
    }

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

    // UI/Default:透明、不受光、畫在最上層(不被牆、地面、天敵擋住)
    static Material NewMaterial(string name, Color color)
    {
        var shader = Shader.Find("UI/Default");
        if (shader == null) shader = Shader.Find("Sprites/Default");
        var m = new Material(shader) { name = name, color = color, renderQueue = 4000 };
        m.SetInt("unity_GUIZTestMode", (int)UnityEngine.Rendering.CompareFunction.Always);
        return m;
    }
}
