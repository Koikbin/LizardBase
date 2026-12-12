using UnityEngine;

// 天敵靠近警告(取代箭頭):天敵在背後或兩側、看不到時,畫面邊緣出現紅暈,並從天敵位置發出警告聲。
//   - 只在天敵「追人」或「攻擊」時出現:天敵關 B 段,天敵在 Approach / Attack,而且不是吃痛甩頭中。
//     A 段、退開、吃痛都不出現(避免玩家爬窗戶時一直看到紅暈)。
//   - 距離 <= Warn Distance 而且不在視野內才出現;越近越紅。
//   - 方向看頭的朝向(水平角度):背後(超過 Behind Angle)= 四邊都紅;左邊 = 只有左邊緣;右邊 = 只有右邊緣。
//   - 天敵進入視野就淡出、停止聲音。淡入淡出都是慢慢的,換邊時交叉淡入淡出,不會閃。
// 紅暈只是一片跟著頭的半透明網格(掛在 CenterEyeAnchor 底下),畫在最上面;不改頭部追蹤、不晃鏡頭。
// 警告聲:程式產生的低沉心跳聲(和抓穩的「喀」一樣自己產生),放在天敵身上 3D 播放;Warning Clip 指定音檔就改用音檔。
public class HeronThreatVignette : MonoBehaviour
{
    [Header("連結(留空 = 自動找)")]
    public HeronLevel level;
    public HeronThreat heron;
    [Tooltip("頭(CenterEyeAnchor)。紅暈掛在它底下")]
    public Transform head;

    [Header("什麼時候出現")]
    [Tooltip("天敵離頭多近(公尺,世界,水平)才警告")]
    [Min(0.1f)] public float warnDistance = 4f;
    [Tooltip("天敵在頭前方這個角度以內 = 看得到,不警告(度,頭前方和天敵方向的夾角)")]
    [Range(5f, 90f)] public float viewAngleDeg = 45f;
    [Tooltip("看得到/看不到之間的緩衝(度),避免在邊界一直切換")]
    [Range(0f, 20f)] public float viewHysteresisDeg = 6f;
    [Tooltip("天敵在頭的水平角度超過這個值 = 背後(四邊都紅);小於 = 左或右邊緣")]
    [Range(90f, 180f)] public float behindAngleDeg = 125f;

    [Header("紅暈外觀")]
    public Color color = new Color(1f, 0.05f, 0.03f, 1f);
    [Tooltip("剛進警告距離時的強度(透明度)")]
    [Range(0f, 1f)] public float minIntensity = 0.25f;
    [Tooltip("天敵貼近時的強度(透明度)")]
    [Range(0f, 1f)] public float maxIntensity = 0.75f;
    [Tooltip("強度從 min 到 max 的距離範圍:天敵在這個距離以內就是最強(公尺,世界)")]
    [Min(0f)] public float fullIntensityDistance = 0.8f;
    [Tooltip("淡入秒數(真實秒數)")]
    [Min(0.01f)] public float fadeInSeconds = 0.6f;
    [Tooltip("淡出秒數(真實秒數)")]
    [Min(0.01f)] public float fadeOutSeconds = 0.9f;
    [Tooltip("紅暈從邊緣往內延伸多少(佔半個畫面的比例)")]
    [Range(0.05f, 1f)] public float edgeWidth = 0.45f;
    [Tooltip("漸層曲線(越大越集中在邊緣)")]
    [Range(0.5f, 4f)] public float edgeGamma = 1.6f;
    [Tooltip("紅暈網格蓋住的視角(度,水平、垂直)。要比頭盔的視角大一點,邊緣才不會露出來;太大紅暈會跑到看不到的地方")]
    public Vector2 overlayFovDeg = new Vector2(110f, 100f);
    [Tooltip("紅暈網格離眼睛多遠(真實公尺)。會自動放在相機近裁切面之外")]
    [Min(0.01f)] public float overlayDistanceMeters = 0.12f;

    [Header("警告聲")]
    [Tooltip("留空 = 用程式產生的低沉心跳聲")]
    public AudioClip warningClip;
    [Range(0f, 1f)] public float volume = 0.8f;
    [Tooltip("3D 音效:這個距離以內音量最大(公尺,世界)")]
    [Min(0.01f)] public float soundMinDistance = 0.5f;
    [Tooltip("3D 音效:這個距離以外聽不到(公尺,世界)")]
    [Min(0.02f)] public float soundMaxDistance = 8f;
    [Tooltip("天敵越近播得越快:最遠、最近時的播放速度")]
    public Vector2 pitchFarNear = new Vector2(1f, 1.35f);

    [Header("目前(唯讀)")]
    [SerializeField] bool warning;
    [SerializeField] string side = "-";
    [SerializeField] float intensity;
    [SerializeField] float wLeft, wRight, wAll;

    const int GridX = 24, GridY = 18;

    Transform overlay;
    Mesh mesh;
    Material material;
    MeshRenderer meshRenderer;
    Color[] colors;
    Vector2[] uv01;   // 每個頂點在 [-1,1] 的位置
    AudioSource audioSource;
    bool inView;
    float smoothIntensity;

    void Awake()
    {
        if (level == null) level = FindFirstObjectByType<HeronLevel>();
        if (heron == null) heron = level != null && level.heron != null ? level.heron : FindFirstObjectByType<HeronThreat>();
    }

    void Start()
    {
        if (heron == null) { Debug.LogError("[HeronThreatVignette] 找不到 HeronThreat。", this); enabled = false; return; }
        if (head == null) head = GuideRigUtil.ResolveHead(null, null);
        BuildOverlay();
        BuildAudio();
    }

    void OnDestroy()
    {
        if (overlay != null) Destroy(overlay.gameObject);
        if (mesh != null) Destroy(mesh);
        if (material != null) Destroy(material);
        if (audioSource != null) Destroy(audioSource.gameObject);
    }

    void LateUpdate()
    {
        if (head == null) { head = GuideRigUtil.ResolveHead(null, null); if (head == null) return; }
        float dt = Time.unscaledDeltaTime;

        // ---- 判斷要不要警告、哪一邊 ----
        bool active = level != null && level.CurrentPhase == HeronLevel.Phase.BChase
                   && (heron.CurrentState == HeronThreat.State.Approach || heron.CurrentState == HeronThreat.State.Attack)
                   && !heron.PainShaking;
        Vector3 toHeron = heron.transform.position + Vector3.up * (heron.bodyHeight * 0.8f) - head.position;
        Vector3 flat = new Vector3(toHeron.x, 0f, toHeron.z);
        float dist = flat.magnitude;

        float viewAngle = Vector3.Angle(head.forward, toHeron);
        inView = inView ? viewAngle < viewAngleDeg + viewHysteresisDeg : viewAngle < viewAngleDeg;

        float tl = 0f, tr = 0f, ta = 0f;
        warning = active && dist <= warnDistance && !inView;
        if (warning)
        {
            Vector3 f = head.forward; f.y = 0f;
            if (f.sqrMagnitude < 1e-6f) { f = -head.up * Mathf.Sign(head.forward.y); f.y = 0f; }   // 正上/正下看時用頭頂方向
            float yaw = Vector3.SignedAngle(f.normalized, flat.normalized, Vector3.up);          // 正 = 右邊
            if (Mathf.Abs(yaw) >= behindAngleDeg) { ta = 1f; side = "背後"; }
            else if (yaw < 0f) { tl = 1f; side = "左"; }
            else { tr = 1f; side = "右"; }
            float k = warnDistance > fullIntensityDistance ? Mathf.InverseLerp(warnDistance, fullIntensityDistance, dist) : 1f;
            intensity = Mathf.Lerp(minIntensity, maxIntensity, k);
        }
        else side = "-";

        float up = dt / fadeInSeconds, down = dt / fadeOutSeconds;
        wLeft = Mathf.MoveTowards(wLeft, tl, tl > wLeft ? up : down);
        wRight = Mathf.MoveTowards(wRight, tr, tr > wRight ? up : down);
        wAll = Mathf.MoveTowards(wAll, ta, ta > wAll ? up : down);
        if (warning) smoothIntensity = smoothIntensity <= 0f ? intensity : Mathf.Lerp(smoothIntensity, intensity, 1f - Mathf.Exp(-4f * dt));
        float overall = Mathf.Max(wLeft, Mathf.Max(wRight, wAll));

        UpdateOverlay(overall);
        UpdateAudio(overall, dist);
    }

    // ---------- 紅暈 ----------
    void BuildOverlay()
    {
        var go = new GameObject("天敵警告紅暈(執行時產生)");
        overlay = go.transform;
        mesh = new Mesh { name = "HeronThreatVignette" };
        int nx = GridX + 1, ny = GridY + 1;
        var v = new Vector3[nx * ny];
        uv01 = new Vector2[nx * ny];
        colors = new Color[nx * ny];
        var tris = new int[GridX * GridY * 6];
        for (int j = 0; j < ny; j++)
            for (int i = 0; i < nx; i++)
            {
                int k = j * nx + i;
                float x = i / (float)GridX * 2f - 1f, y = j / (float)GridY * 2f - 1f;
                v[k] = new Vector3(x, y, 0f);
                uv01[k] = new Vector2(x, y);
            }
        int t = 0;
        for (int j = 0; j < GridY; j++)
            for (int i = 0; i < GridX; i++)
            {
                int a = j * nx + i, b = a + 1, c = a + nx, d = c + 1;
                tris[t++] = a; tris[t++] = c; tris[t++] = b;
                tris[t++] = b; tris[t++] = c; tris[t++] = d;
            }
        mesh.vertices = v;
        mesh.triangles = tris;
        mesh.colors = colors;
        mesh.bounds = new Bounds(Vector3.zero, new Vector3(4f, 4f, 4f));
        go.AddComponent<MeshFilter>().sharedMesh = mesh;
        meshRenderer = go.AddComponent<MeshRenderer>();
        meshRenderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        meshRenderer.receiveShadows = false;

        // UI/Default:不受光、用頂點顏色、雙面;ZTest 設成永遠通過,畫在所有東西上面
        var shader = Shader.Find("UI/Default");
        if (shader == null) shader = Shader.Find("Sprites/Default");
        material = new Material(shader) { name = "HeronThreatVignette(執行時產生)" };
        // UI/Default 的 ZTest 讀 unity_GUIZTestMode(沒寫在 Properties 裡,但設在材質上一樣有效)
        material.SetInt("unity_GUIZTestMode", (int)UnityEngine.Rendering.CompareFunction.Always);
        material.renderQueue = 4000;
        meshRenderer.sharedMaterial = material;
        meshRenderer.enabled = false;
    }

    void UpdateOverlay(float overall)
    {
        if (overlay == null) return;
        if (overall <= 0f) { if (meshRenderer.enabled) meshRenderer.enabled = false; return; }

        // 放在眼睛前面、蓋住整個視野
        if (overlay.parent != head) overlay.SetParent(head, false);
        var rig = GuideRigUtil.FindRig();
        float rigScale = rig != null && rig.trackingSpace != null ? rig.trackingSpace.lossyScale.x : 1f;
        float headScale = Mathf.Max(1e-5f, head.lossyScale.x);
        float distWorld = overlayDistanceMeters * rigScale;
        var cam = head.GetComponent<Camera>();
        if (cam != null) distWorld = Mathf.Max(distWorld, cam.nearClipPlane * 1.5f);
        float halfW = distWorld * Mathf.Tan(overlayFovDeg.x * 0.5f * Mathf.Deg2Rad);
        float halfH = distWorld * Mathf.Tan(overlayFovDeg.y * 0.5f * Mathf.Deg2Rad);
        overlay.localPosition = new Vector3(0f, 0f, distWorld / headScale);
        overlay.localRotation = Quaternion.identity;
        overlay.localScale = new Vector3(halfW / headScale, halfH / headScale, 1f);

        float inner = 1f - edgeWidth;
        float a0 = smoothIntensity;
        for (int k = 0; k < uv01.Length; k++)
        {
            float x = uv01[k].x, y = uv01[k].y;
            float left = Edge(-x, inner), right = Edge(x, inner);
            float all = Edge(Mathf.Max(Mathf.Abs(x), Mathf.Abs(y)), inner);
            float a = Mathf.Max(wLeft * left, Mathf.Max(wRight * right, wAll * all)) * a0;
            Color c = color; c.a = a;
            colors[k] = c;
        }
        mesh.colors = colors;
        if (!meshRenderer.enabled) meshRenderer.enabled = true;
    }

    float Edge(float v, float inner)
    {
        if (v <= inner) return 0f;
        float t = Mathf.Clamp01((v - inner) / Mathf.Max(1e-4f, 1f - inner));
        return Mathf.Pow(t * t * (3f - 2f * t), edgeGamma);
    }

    // ---------- 警告聲 ----------
    void BuildAudio()
    {
        var go = new GameObject("天敵警告聲(執行時產生)");
        go.transform.SetParent(heron.transform, false);
        go.transform.localPosition = Vector3.up * (heron.bodyHeight * 0.8f) / Mathf.Max(1e-5f, heron.transform.lossyScale.y);
        audioSource = go.AddComponent<AudioSource>();
        audioSource.playOnAwake = false;
        audioSource.loop = true;
        audioSource.spatialBlend = 1f;
        audioSource.rolloffMode = AudioRolloffMode.Linear;
        audioSource.dopplerLevel = 0f;
        audioSource.volume = 0f;
    }

    void UpdateAudio(float overall, float dist)
    {
        if (audioSource == null) return;
        audioSource.minDistance = soundMinDistance;
        audioSource.maxDistance = Mathf.Max(soundMinDistance + 0.01f, soundMaxDistance);
        if (overall <= 0f)
        {
            if (audioSource.isPlaying) audioSource.Stop();
            return;
        }
        var clip = warningClip != null ? warningClip : GeneratedHeartbeat();
        if (audioSource.clip != clip) audioSource.clip = clip;
        float k = warnDistance > fullIntensityDistance ? Mathf.InverseLerp(warnDistance, fullIntensityDistance, dist) : 1f;
        audioSource.pitch = Mathf.Lerp(pitchFarNear.x, pitchFarNear.y, k);
        audioSource.volume = volume * overall;
        if (!audioSource.isPlaying) audioSource.Play();
    }

    // 程式產生的低沉心跳:咚-咚(兩下低音 + 一點雜音),1 秒循環
    static AudioClip heartbeat;
    static AudioClip GeneratedHeartbeat()
    {
        if (heartbeat != null) return heartbeat;
        const int rate = 44100;
        int n = rate;   // 1 秒
        var data = new float[n];
        var rng = new System.Random(11);
        float[] beats = { 0f, 0.28f };
        float[] gains = { 1f, 0.7f };
        for (int i = 0; i < n; i++)
        {
            float t = (float)i / rate;
            float s = 0f;
            for (int b = 0; b < beats.Length; b++)
            {
                float u = t - beats[b];
                if (u < 0f || u > 0.25f) continue;
                float env = (1f - Mathf.Exp(-u * 300f)) * Mathf.Exp(-u * 18f);
                float f0 = Mathf.Lerp(95f, 55f, Mathf.Clamp01(u / 0.12f));   // 音高往下掉,像「咚」
                float noise = (float)(rng.NextDouble() * 2.0 - 1.0);
                s += gains[b] * env * (0.85f * Mathf.Sin(2f * Mathf.PI * f0 * u) + 0.15f * noise * Mathf.Exp(-u * 60f));
            }
            data[i] = Mathf.Clamp(s, -1f, 1f) * 0.9f;
        }
        heartbeat = AudioClip.Create("HeronWarningHeartbeat(產生)", n, 1, rate, false);
        heartbeat.SetData(data, 0);
        return heartbeat;
    }
}
