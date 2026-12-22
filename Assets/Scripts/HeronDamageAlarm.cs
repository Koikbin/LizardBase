using UnityEngine;

// 天敵關被啄中的「太空服故障」警報(2026-12-15):
//   - 被啄中第一下(扣 1 格血)→ 畫面四周開始一閃一閃的紅光 + 故障警報聲(低沉雙音警報 + 電流嗡嗡 + 劈啪雜音,循環)。
//   - 被啄中第二下 → 紅光更紅、閃得更快,故障聲更大,再多一個更高音的警報聲疊上去。
//   - 每次被啄中那一下紅光會先閃到最亮再回到一閃一閃。
//   - 血量恢復(出實驗室後的遭遇重設血量)、過關、離開天敵關 → 淡出停止。血量歸零那段保留到重新載入。
// 紅暈跟 HeronThreatVignette 一樣是一片掛在頭底下的半透明網格,畫在最上面(在天敵警告紅暈上、血量條下)。
// 聲音 2D 播放;Malfunction Clip / High Alarm Clip 放音檔就改用音檔(要能循環)。
// HeronLevel 會自動掛上這個元件(Auto Add Damage Alarm),不用改場景。
public class HeronDamageAlarm : MonoBehaviour
{
    [Header("連結(留空 = 自動找)")]
    public HeronLevel level;
    [Tooltip("頭(CenterEyeAnchor)。紅光掛在它底下")]
    public Transform head;

    [Header("紅光(第一下 / 第二下以後)")]
    public Color color = new Color(1f, 0.04f, 0.02f, 1f);
    [Tooltip("一閃一閃最亮時的不透明度:x = 第一下,y = 第二下以後")]
    public Vector2 peakAlpha = new Vector2(0.4f, 0.75f);
    [Tooltip("一閃一閃最暗時是最亮的幾成(0 = 完全消失)")]
    [Range(0f, 1f)] public float troughFraction = 0.15f;
    [Tooltip("閃一次幾秒(真實):x = 第一下,y = 第二下以後")]
    public Vector2 pulseSeconds = new Vector2(1.1f, 0.6f);
    [Tooltip("紅光從邊緣往內延伸多少(佔半個畫面的比例):x = 第一下,y = 第二下以後")]
    public Vector2 edgeWidth = new Vector2(0.4f, 0.6f);
    [Tooltip("漸層曲線(越大越集中在邊緣)")]
    [Range(0.5f, 4f)] public float edgeGamma = 1.4f;
    [Tooltip("被啄中那一下閃到最亮(不透明度)")]
    [Range(0f, 1f)] public float hitFlashAlpha = 0.9f;
    [Tooltip("被啄中那一下的閃光幾秒退掉")]
    [Min(0.01f)] public float hitFlashSeconds = 0.5f;
    [Tooltip("紅光淡出秒數(血量恢復、過關)")]
    [Min(0.01f)] public float fadeOutSeconds = 1f;
    [Tooltip("勾選 = 天敵要啄、玩家要膨脹的那幾秒,加上膨脹還沒縮回來的時候,收起紅光(聲音照常),不和膨脹畫面疊在一起")]
    public bool hideWhileExpanding = true;
    [Tooltip("上面那段時間紅光收起/恢復要幾秒")]
    [Min(0.01f)] public float hideFadeSeconds = 0.25f;
    [Tooltip("紅光網格蓋住的視角(度,水平、垂直)")]
    public Vector2 overlayFovDeg = new Vector2(110f, 100f);
    [Tooltip("紅光網格離眼睛多遠(真實公尺)。會自動放在相機近裁切面之外")]
    [Min(0.01f)] public float overlayDistanceMeters = 0.11f;

    [Header("故障聲")]
    [Tooltip("故障警報聲(循環)。留空 = 程式產生的")]
    public AudioClip malfunctionClip;
    [Tooltip("第二下開始多出來的高音警報(循環)。留空 = 程式產生的")]
    public AudioClip highAlarmClip;
    [Tooltip("故障聲音量:x = 第一下,y = 第二下以後")]
    public Vector2 malfunctionVolume = new Vector2(0.35f, 0.75f);
    [Tooltip("高音警報音量(第二下以後)")]
    [Range(0f, 1f)] public float highAlarmVolume = 0.5f;
    [Tooltip("高音警報的播放速度(1 = 原本;越大越高)")]
    [Range(0.5f, 2f)] public float highAlarmPitch = 1f;
    [Tooltip("音量變大/變小要幾秒")]
    [Min(0.01f)] public float volumeFadeSeconds = 0.4f;

    [Header("目前(唯讀)")]
    [SerializeField] int hitsTaken;
    [SerializeField] float alpha;

    const int GridX = 24, GridY = 18;

    Transform overlay;
    Mesh mesh;
    Material material;
    MeshRenderer meshRenderer;
    Color[] colors;
    Vector2[] uv01;
    AudioSource lowSource, highSource;
    int lastHp = -1;
    int lastDefendSerial;
    [Tooltip("勾選 = 成功防禦(膨脹擋下、標靶填滿)時紅光和警報聲先停,再被啄中才重新響")]
    public bool stopOnDefend = true;
    float flash;        // 被啄中閃光(0~1)
    float strength;     // 整體淡入淡出(0~1)
    float pulsePhase;
    float expandHide = 1f;   // 1 = 照常顯示紅光,0 = 膨脹中收起
    float shownLevel;   // 第一下 0 → 第二下 1,平滑過去

    public int HitsTaken => hitsTaken;

    void Awake()
    {
        if (level == null) level = GetComponent<HeronLevel>();
        if (level == null) level = FindFirstObjectByType<HeronLevel>();
    }

    void Start()
    {
        if (level == null) { Debug.LogError("[HeronDamageAlarm] 找不到 HeronLevel。", this); enabled = false; return; }
        if (head == null) head = GuideRigUtil.ResolveHead(null, null);
        BuildOverlay();
        lowSource = MakeSource("天敵關故障聲(執行時產生)", malfunctionClip != null ? malfunctionClip : GeneratedMalfunction());
        highSource = MakeSource("天敵關高音警報(執行時產生)", highAlarmClip != null ? highAlarmClip : GeneratedHighAlarm());
        lastHp = level.Hp;
    }

    void OnDestroy()
    {
        if (overlay != null) Destroy(overlay.gameObject);
        if (mesh != null) Destroy(mesh);
        if (material != null) Destroy(material);
        if (lowSource != null) Destroy(lowSource.gameObject);
        if (highSource != null) Destroy(highSource.gameObject);
    }

    AudioSource MakeSource(string name, AudioClip clip)
    {
        var go = new GameObject(name);
        go.transform.SetParent(transform, false);
        var s = go.AddComponent<AudioSource>();
        s.playOnAwake = false;
        s.loop = true;
        s.spatialBlend = 0f;
        s.dopplerLevel = 0f;
        s.volume = 0f;
        s.clip = clip;
        return s;
    }

    void LateUpdate()
    {
        if (head == null) { head = GuideRigUtil.ResolveHead(null, null); if (head == null) return; }
        float dt = Time.unscaledDeltaTime;

        // ---- 被啄了幾下 ----
        int hp = level.Hp;
        var phase = level.CurrentPhase;
        bool alive = level.InLevel || phase == HeronLevel.Phase.Dead;
        if (lastHp >= 0 && hp < lastHp && alive)
        {
            hitsTaken = Mathf.Min(level.MaxHp, hitsTaken + (lastHp - hp));
            flash = 1f;
            Debug.Log($"[HeronDamageAlarm] 被啄中第 {hitsTaken} 下,故障警報{(hitsTaken >= 2 ? "加強" : "開始")}", this);
        }
        else if (hp > lastHp || hp >= level.MaxHp || !alive)
        {
            if (hitsTaken > 0) Debug.Log("[HeronDamageAlarm] 血量恢復或離開天敵關,故障警報停止", this);
            hitsTaken = 0;
        }
        // 成功防禦就先停警報(2026-12-22:聲音太吵);血量不變,再被啄中才重新響
        if (stopOnDefend && level.DefendSerial != lastDefendSerial)
        {
            if (hitsTaken > 0) Debug.Log("[HeronDamageAlarm] 成功防禦,故障警報先停止", this);
            hitsTaken = 0;
        }
        lastDefendSerial = level.DefendSerial;
        lastHp = hp;

        bool on = hitsTaken > 0;
        float lvl = hitsTaken >= 2 ? 1f : 0f;
        if (on) shownLevel = Mathf.MoveTowards(shownLevel, lvl, dt / 0.3f);
        strength = on ? 1f : Mathf.MoveTowards(strength, 0f, dt / fadeOutSeconds);
        flash = Mathf.MoveTowards(flash, 0f, dt / hitFlashSeconds);

        // ---- 一閃一閃 ----
        float period = Mathf.Max(0.05f, Mathf.Lerp(pulseSeconds.x, pulseSeconds.y, shownLevel));
        pulsePhase = (pulsePhase + dt / period) % 1f;
        float pulse = 0.5f - 0.5f * Mathf.Cos(pulsePhase * Mathf.PI * 2f);
        pulse = pulse * pulse * (3f - 2f * pulse);   // 停在亮/暗久一點,比較像警示燈
        float peak = Mathf.Lerp(peakAlpha.x, peakAlpha.y, shownLevel);
        float a = peak * Mathf.Lerp(troughFraction, 1f, pulse) * strength;

        // 等玩家膨脹、或身體還大著的時候收起紅光;剛被啄那一下的閃光照常
        bool expanding = hideWhileExpanding && (level.WaitingForExpansion || (level.expansion != null && level.expansion.scale > 1.05f));
        expandHide = Mathf.MoveTowards(expandHide, expanding ? 0f : 1f, dt / hideFadeSeconds);
        alpha = Mathf.Max(a * expandHide, hitFlashAlpha * flash * flash);

        UpdateOverlay(alpha, Mathf.Lerp(edgeWidth.x, edgeWidth.y, shownLevel) + 0.25f * flash);
        UpdateAudio(on, dt);
    }

    // ---------- 紅光 ----------
    void BuildOverlay()
    {
        var go = new GameObject("天敵關被啄紅光(執行時產生)");
        overlay = go.transform;
        mesh = new Mesh { name = "HeronDamageAlarm" };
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

        var shader = Shader.Find("UI/Default");
        if (shader == null) shader = Shader.Find("Sprites/Default");
        material = new Material(shader) { name = "HeronDamageAlarm(執行時產生)" };
        material.SetInt("unity_GUIZTestMode", (int)UnityEngine.Rendering.CompareFunction.Always);
        material.renderQueue = 4005;   // 天敵警告紅暈(4000)之上、血量條(4010)之下
        meshRenderer.sharedMaterial = material;
        meshRenderer.enabled = false;
    }

    void UpdateOverlay(float a0, float width)
    {
        if (overlay == null) return;
        if (a0 <= 0.002f) { if (meshRenderer.enabled) meshRenderer.enabled = false; return; }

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

        float inner = 1f - Mathf.Clamp01(width);
        for (int k = 0; k < uv01.Length; k++)
        {
            // 圓角方形的距離:四邊都紅、角落最紅
            float x = Mathf.Abs(uv01[k].x), y = Mathf.Abs(uv01[k].y);
            float r = Mathf.Pow(Mathf.Pow(x, 4f) + Mathf.Pow(y, 4f), 0.25f);
            Color c = color; c.a = Edge(Mathf.Min(1f, r), inner) * a0;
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

    // ---------- 故障聲 ----------
    void UpdateAudio(bool on, float dt)
    {
        float lowTarget = !on ? 0f : (hitsTaken >= 2 ? malfunctionVolume.y : malfunctionVolume.x);
        float highTarget = on && hitsTaken >= 2 ? highAlarmVolume : 0f;
        Fade(lowSource, lowTarget, dt);
        Fade(highSource, highTarget, dt);
        if (highSource != null) highSource.pitch = highAlarmPitch;
    }

    void Fade(AudioSource s, float target, float dt)
    {
        if (s == null || s.clip == null) return;
        s.volume = Mathf.MoveTowards(s.volume, target, dt / volumeFadeSeconds);
        if (target > 0f && !s.isPlaying) s.Play();
        else if (target <= 0f && s.volume <= 0.001f && s.isPlaying) s.Stop();
    }

    // ---------------- 產生聲音 ----------------
    const int Rate = 44100;

    // 故障警報(2 秒循環):低沉的雙音警報(像太空船警示)+ 電流嗡嗡聲 + 不規則的劈啪電火花 + 偶爾斷訊
    static AudioClip malfunction;
    static AudioClip GeneratedMalfunction()
    {
        if (malfunction != null) return malfunction;
        float seconds = 2f;
        int n = (int)(seconds * Rate), xf = (int)(0.05f * Rate);
        var d = new float[n + xf];
        var rnd = new System.Random(23);
        float ph = 0f, humPh = 0f;
        // 劈啪聲:隨機時間點的短雜音
        var crackAt = new float[14];
        for (int k = 0; k < crackAt.Length; k++) crackAt[k] = (float)rnd.NextDouble() * seconds;
        // 斷訊(聲音卡一下):固定兩段
        float[] dropStart = { 0.62f, 1.47f }, dropLen = { 0.07f, 0.05f };
        for (int i = 0; i < d.Length; i++)
        {
            float t = i / (float)Rate;
            float tl = t % seconds;
            // 雙音警報:每 0.5 秒換一次音(392 ↔ 294 Hz),帶一點方波的刺耳感
            float half = tl % 1f;
            float f = half < 0.5f ? 392f : 294f;
            ph += f / Rate;
            float p = ph - Mathf.Floor(ph);
            float tone = 0.55f * Mathf.Sin(p * Mathf.PI * 2f) + 0.3f * (p < 0.5f ? 1f : -1f) * 0.5f + 0.15f * Mathf.Sin(p * Mathf.PI * 6f);
            float seg = half % 0.5f;
            float env = Mathf.Min(1f, seg / 0.015f) * Mathf.Min(1f, (0.5f - seg) / 0.03f);
            // 電流嗡嗡(60 Hz 鋸齒 + 120 Hz)
            humPh += 60f / Rate;
            float hp = humPh - Mathf.Floor(humPh);
            float hum = 0.5f * (2f * hp - 1f) + 0.3f * Mathf.Sin(humPh * Mathf.PI * 4f);
            hum *= 0.7f + 0.3f * Mathf.Sin(tl * Mathf.PI * 2f * 3f);
            // 劈啪
            float crack = 0f;
            foreach (float ca in crackAt)
            {
                float u = tl - ca;
                if (u >= 0f && u < 0.04f) crack += (float)(rnd.NextDouble() * 2 - 1) * Mathf.Exp(-u * 120f);
            }
            float s = 0.5f * tone * env + 0.22f * hum + 0.5f * crack;
            for (int k = 0; k < dropStart.Length; k++)
                if (tl >= dropStart[k] && tl < dropStart[k] + dropLen[k]) s *= 0.08f;
            // 降低位元數,像壞掉的喇叭
            s = Mathf.Round(s * 24f) / 24f;
            d[i] = s;
        }
        malfunction = MakeLoop("HeronDamageAlarm_故障", d, n, xf);
        return malfunction;
    }

    // 高音警報(1 秒循環):很快的往上滑「嗚咿─嗚咿─」(900→1600 Hz,一秒兩次)+ 一點破音
    static AudioClip highAlarm;
    static AudioClip GeneratedHighAlarm()
    {
        if (highAlarm != null) return highAlarm;
        float seconds = 1f;
        int n = (int)(seconds * Rate), xf = (int)(0.03f * Rate);
        var d = new float[n + xf];
        var rnd = new System.Random(41);
        float ph = 0f;
        for (int i = 0; i < d.Length; i++)
        {
            float t = i / (float)Rate;
            float u = (t % 0.5f) / 0.5f;
            float f = Mathf.Lerp(900f, 1600f, Mathf.Sqrt(u));
            ph += f / Rate;
            float p = ph - Mathf.Floor(ph);
            float tone = 0.6f * Mathf.Sin(p * Mathf.PI * 2f) + 0.25f * (2f * p - 1f);
            float env = Mathf.Min(1f, u / 0.02f) * Mathf.Min(1f, (1f - u) / 0.06f);
            float grit = 0.08f * (float)(rnd.NextDouble() * 2 - 1);
            float s = env * tone + grit * env;
            d[i] = (float)System.Math.Tanh(s * 1.8f) * 0.8f;
        }
        highAlarm = MakeLoop("HeronDamageAlarm_高音警報", d, n, xf);
        return highAlarm;
    }

    // 多產生 xf 個樣本,把尾巴交叉淡入到開頭,循環時不會有「喀」一聲
    static AudioClip MakeLoop(string name, float[] d, int n, int xf)
    {
        var o = new float[n];
        System.Array.Copy(d, o, n);
        for (int i = 0; i < xf; i++)
        {
            float w = i / (float)xf;
            o[i] = o[i] * w + d[n + i] * (1f - w);
        }
        float peak = 0f;
        for (int i = 0; i < n; i++) peak = Mathf.Max(peak, Mathf.Abs(o[i]));
        if (peak > 1e-4f) for (int i = 0; i < n; i++) o[i] *= 0.9f / peak;
        var clip = AudioClip.Create(name, n, 1, Rate, false);
        clip.SetData(o, 0);
        return clip;
    }
}
