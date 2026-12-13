using UnityEngine;

// 天敵關 A 段的瞄準提示:一直噴都打不中(累計 Hint After Seconds,預設 6 秒)才出現;
// Only Until First Hit 勾選 = 這一關打中過一次之後就不再提示(玩家已經會了)。
// 就在嘴巴前面顯示一條半透明的舌頭,指向「現在這個力道噴出去會打中標靶中心」的方向,
// 主引導位置顯示「移動到正確角度才打得到」。打中一隻就收起來、重新計時。
//
// 角度怎麼算:用 AntLauncher.PredictLaunch(跟實際噴射同一套:舌尖位置、短舌頭補速度、仰角 = 頭的俯仰 + 15°),
//   頭水平朝向標靶,從低往高掃頭的俯仰角,找第一個(低的那條)拋物線剛好穿過標靶中心的角度,再細分逼近。
//   力道 = 最近 Average Seconds(1 秒)真的在噴時的平均力道;這段時間沒在噴就用 Fallback Power(0.5)。
//   這個力道怎麼瞄都打不到(太遠)→ 文字改成 Weak Line(吹大力一點),半透明舌頭指向射最遠的角度(發射仰角 45°)。
// 對準(頭的方向和提示方向差不到 Aligned Degrees)時,半透明舌頭變成 Aligned Color。
// 半透明舌頭固定在世界裡(不跟著頭轉),玩家轉頭讓真的舌頭和它重疊。
public class HeronAimHint : MonoBehaviour
{
    [Header("連結(留空 = 自動找)")]
    public HeronLevel level;
    public AntLauncher launcher;
    public HeronTargetPie targetPie;

    [Header("什麼時候出現")]
    [Tooltip("標靶倒數中,累計噴了幾秒(真實)都沒打中就出現提示")]
    [Min(0f)] public float hintAfterSeconds = 6f;
    [Tooltip("勾選 = 這一關打中過任何一隻之後,就不再出現提示(重新進天敵關才重算)")]
    public bool onlyUntilFirstHit = true;
    [Tooltip("打中一隻就收起來、重新計時")]
    public bool hideOnHit = true;

    [Header("第一次標靶的教學提示")]
    [Tooltip("勾選 = 第一次進標靶段時,不等打不中,馬上讓半透明舌頭從視野底端長出來、指向正確角度,並顯示 Intro Line")]
    public bool introOnFirstTarget = true;
    [TextArea(1, 2)] public string introLine = "噴射功能已開啟，使用它攻擊天敵";
    [Tooltip("半透明舌頭從視野底端長到嘴前面要幾秒(真實)")]
    [Min(0.05f)] public float introGrowSeconds = 1.2f;
    [Tooltip("長出來的起點在頭下方幾公尺(真實)")]
    [Min(0f)] public float introStartBelowMeters = 0.35f;
    [Tooltip("玩家開始噴之後,累計噴幾秒(真實)就收起教學提示;打中也收起。之後回到原本的規則(連續打不中才提示)")]
    [Min(0f)] public float introHideAfterShootingSeconds = 1f;

    [Header("力道")]
    [Tooltip("用最近幾秒真的在噴時的平均力道來算角度")]
    [Min(0.1f)] public float averageSeconds = 1f;
    [Tooltip("這段時間沒在噴時,用這個力道算")]
    [Range(0f, 1f)] public float fallbackPower = 0.5f;

    [Header("對準")]
    [Tooltip("頭的方向和提示方向差不到這麼多度,就算對準(變色)")]
    [Range(0.5f, 30f)] public float alignedDegrees = 5f;
    [Tooltip("掃描頭的俯仰角的範圍(度,往上為正)")]
    public Vector2 pitchSearchRange = new Vector2(-60f, 60f);
    [Tooltip("勾選 = 有兩個角度都打得到時,提示高的那個(拋物線比較高);不勾 = 提示低的(比較平)")]
    public bool preferHighArc = true;
    [Tooltip("高拋時發射仰角最多幾度(頭不用抬到快朝天)")]
    [Range(30f, 85f)] public float highArcMaxLaunchDeg = 75f;

    [Header("外觀")]
    [Tooltip("和實驗室的假螞蟻一樣:半透明白色")]
    public Color ghostColor = new Color(1f, 1f, 1f, 0.5f);
    [Tooltip("對準時:一樣白色,亮一點、不閃")]
    public Color alignedColor = new Color(1f, 1f, 1f, 0.7f);
    [Tooltip("半透明舌頭一明一暗的速度(次/秒,0 = 不閃)")]
    [Min(0f)] public float pulsePerSecond = 1.2f;
    [Tooltip("半透明舌頭的長度至少是噴射模式最長舌頭的幾倍(力道小時舌頭很短,看不清楚);力道夠時 = 這個力道真的舌頭長度")]
    [Range(0f, 1f)] public float minLengthRatio = 0.5f;
    [Tooltip("位置、方向變動的平滑速度(越大越跟手)")]
    [Min(0f)] public float smoothing = 10f;
    [Tooltip("淡入淡出秒數")]
    [Min(0.01f)] public float fadeSeconds = 0.25f;

    [Header("文字(主引導位置)")]
    [TextArea(1, 2)] public string hintLine = "移動到正確角度才打得到";
    [TextArea(1, 2)] public string weakLine = "吹大力一點";

    [Header("除錯")]
    public bool logEvents = true;

    [Header("目前(唯讀)")]
    [SerializeField] float missSeconds;
    [SerializeField] float avgPower;
    [SerializeField] bool showing;
    [SerializeField] bool reachable;
    [SerializeField] float hintPitchDeg;
    [SerializeField] float errorDeg;

    // 最近的力道樣本(時間, 力道)
    readonly System.Collections.Generic.Queue<Vector2> samples = new System.Collections.Generic.Queue<Vector2>();
    int lastHits = -1;
    bool hitThisLevel;
    float alpha;
    Transform ghostPivot, ghostCube;
    Material material;
    MeshRenderer ghostRenderer;
    bool hasPose;
    Vector3 smoothPos;
    Quaternion smoothRot;
    string lastSaid;
    bool introShowing, introDone;
    float introT, introShootSeconds;
    public bool IntroShowing => introShowing;

    void Awake()
    {
        if (level == null) level = FindFirstObjectByType<HeronLevel>();
        if (launcher == null) launcher = FindFirstObjectByType<AntLauncher>();
        if (targetPie == null) targetPie = FindFirstObjectByType<HeronTargetPie>();
    }

    void Start()
    {
        ghostPivot = new GameObject("半透明舌頭(執行時產生)").transform;
        ghostPivot.SetParent(transform, false);
        var cube = GameObject.CreatePrimitive(PrimitiveType.Cube);
        cube.name = "舌頭";
        var col = cube.GetComponent<Collider>();
        if (col != null) Destroy(col);
        ghostCube = cube.transform;
        ghostCube.SetParent(ghostPivot, false);
        ghostRenderer = cube.GetComponent<MeshRenderer>();
        ghostRenderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        ghostRenderer.receiveShadows = false;
        var shader = Shader.Find("Sprites/Default");
        if (shader == null) { Debug.LogError("[HeronAimHint] 找不到 Sprites/Default,半透明舌頭不會顯示", this); enabled = false; return; }
        material = new Material(shader) { name = "HeronAimHint(執行時產生)", renderQueue = 3150 };
        ghostRenderer.sharedMaterial = material;
        ghostRenderer.enabled = false;
    }

    void OnDestroy()
    {
        if (material != null) Destroy(material);
    }

    void Update()
    {
        if (level == null || launcher == null || ghostPivot == null) return;
        float dt = Time.unscaledDeltaTime;
        bool inTarget = level.CurrentPhase == HeronLevel.Phase.ATarget;

        // 力道樣本:真的在噴的幀
        float now = Time.unscaledTime;
        bool emitting = inTarget && launcher.EmittingNow;
        if (emitting) samples.Enqueue(new Vector2(now, launcher.Power01Now));
        while (samples.Count > 0 && samples.Peek().x < now - averageSeconds) samples.Dequeue();
        float sum = 0f; foreach (var s in samples) sum += s.y;
        avgPower = samples.Count > 0 ? sum / samples.Count : fallbackPower;

        // 計時:標靶倒數中、在噴、沒打中
        if (!level.InLevel || level.TargetRound == 0) { hitThisLevel = false; introDone = false; }   // 天敵關還沒開始/結束 → 重算
        if (!inTarget) { missSeconds = 0f; lastHits = -1; EndIntro(); SetShowing(false, "離開標靶倒數"); }
        else
        {
            if (lastHits < 0) lastHits = level.Hits;
            // 第一次標靶:馬上出現教學提示
            if (introOnFirstTarget && !introDone && level.TargetRound == 1)
            {
                introDone = true;
                introShowing = true;
                introT = 0f;
                introShootSeconds = 0f;
                hasPose = false;
                SetShowing(true, "第一次標靶的教學提示");
            }
            if (introShowing)
            {
                introT += dt;
                if (emitting) introShootSeconds += dt;
                if (introShootSeconds >= introHideAfterShootingSeconds && introShootSeconds > 0f)
                {
                    EndIntro();
                    missSeconds = 0f;
                    SetShowing(false, $"教學提示:玩家已經噴了 {introHideAfterShootingSeconds:F1} 秒");
                }
            }
            if (level.Hits != lastHits)
            {
                lastHits = level.Hits;
                missSeconds = 0f;
                hitThisLevel = true;
                EndIntro();
                if (hideOnHit) SetShowing(false, "打中了");
            }
            else if (emitting && !introShowing) missSeconds += dt;
            if (!showing && missSeconds >= hintAfterSeconds && !(onlyUntilFirstHit && hitThisLevel)) SetShowing(true, $"噴了 {missSeconds:F1} 秒都沒打中");
        }

        alpha = Mathf.MoveTowards(alpha, showing ? 1f : 0f, dt / fadeSeconds);
        if (alpha <= 0f) { if (ghostRenderer.enabled) ghostRenderer.enabled = false; hasPose = false; return; }

        // 算提示方向
        Vector3 target = TargetPoint();
        Transform head = launcher.aimHead;
        bool ok = Solve(target, avgPower, out Vector3 hintForward, out reachable);
        if (!ok) { ghostRenderer.enabled = false; return; }
        if (!ghostRenderer.enabled) ghostRenderer.enabled = true;

        launcher.PredictLaunch(hintForward, avgPower, out _, out _, out Vector3 mouthPos, out Quaternion mouthRot, out float shownLen);
        // 噴射模式看得到的舌頭最長 = 最長 × 噴射長度倍率(也不超過 TongueTrigger 的最長)
        float maxShown = launcher.driveTongue ? launcher.tongueMaxLength : launcher.tongueMaxLength * launcher.shootTongueLengthMul;
        if (!launcher.driveTongue && launcher.tongueOwner != null) maxShown = Mathf.Min(maxShown, launcher.tongueOwner.maxLength);
        float len = Mathf.Max(shownLen, maxShown * minLengthRatio);
        // 教學提示:從視野底端(頭下方)往上移到嘴前面,同時長出來
        if (introShowing)
        {
            float e = Mathf.SmoothStep(0f, 1f, introT / introGrowSeconds);
            float sc = head != null ? head.lossyScale.y : 1f;
            Vector3 below = (head != null ? head.position : mouthPos) + Vector3.down * (introStartBelowMeters * sc);
            mouthPos = Vector3.Lerp(below, mouthPos, e);
            len *= Mathf.Max(0.02f, e);
        }

        if (!hasPose || smoothing <= 0f) { smoothPos = mouthPos; smoothRot = mouthRot; hasPose = true; }
        else
        {
            float k = 1f - Mathf.Exp(-smoothing * dt);
            smoothPos = Vector3.Lerp(smoothPos, mouthPos, k);
            smoothRot = Quaternion.Slerp(smoothRot, mouthRot, k);
        }
        Transform pivot = launcher.tip != null && launcher.tip.parent != null ? launcher.tip.parent : launcher.tip;
        Transform tongue = launcher.tongueOwner != null && launcher.tongueOwner.tongue != null ? launcher.tongueOwner.tongue : launcher.tongue;
        ghostPivot.SetPositionAndRotation(smoothPos, smoothRot);
        ghostPivot.localScale = pivot != null ? pivot.lossyScale : Vector3.one;
        Vector3 ts = tongue != null ? tongue.localScale : new Vector3(0.05f, 0.05f, 1f);
        Vector3 tp = tongue != null ? tongue.localPosition : Vector3.zero;
        ghostCube.localScale = new Vector3(ts.x, ts.y, len);
        ghostCube.localPosition = new Vector3(tp.x, tp.y, len * 0.5f);
        ghostCube.localRotation = Quaternion.identity;

        // 對準了沒
        errorDeg = head != null ? Vector3.Angle(head.forward, hintForward) : 180f;
        bool aligned = errorDeg <= alignedDegrees;
        Color c = aligned ? alignedColor : ghostColor;
        float pulse = pulsePerSecond > 0f && !aligned ? 0.75f + 0.25f * Mathf.Sin(now * pulsePerSecond * Mathf.PI * 2f) : 1f;
        c.a *= alpha * pulse;
        material.color = c;

        // 文字:打不到 → 吹大力一點;打得到 → 移動到正確角度
        if (showing) SayOnce(introShowing ? introLine : (reachable ? hintLine : weakLine));
    }

    Vector3 TargetPoint()
    {
        if (targetPie != null && targetPie.transform.childCount > 0)
        {
            var vis = targetPie.transform.GetChild(0);
            if (vis.gameObject.activeInHierarchy) return vis.position;
        }
        var heron = level.heron;
        return heron != null ? heron.transform.position + Vector3.up * 0.42f : Vector3.zero;
    }

    // 頭水平朝向標靶;從低往高掃頭的俯仰角,找第一個拋物線穿過標靶中心(由低於變成高於)的角度,再二分逼近。
    // 都打不到:回傳射最遠的角度,reach = false。
    bool Solve(Vector3 target, float power, out Vector3 headForward, out bool reach)
    {
        headForward = Vector3.forward;
        reach = false;
        Transform head = launcher.aimHead;
        if (head == null) return false;
        Vector3 flat = target - head.position; flat.y = 0f;
        if (flat.sqrMagnitude < 1e-6f) return false;
        flat.Normalize();

        float lo = pitchSearchRange.x, hi = pitchSearchRange.y;
        const float step = 1f;
        if (preferHighArc)
        {
            // 從高往低掃:第一個從「打不到/偏低」變成「夠高」的角度 = 高拋解
            float top = Mathf.Min(hi, highArcMaxLaunchDeg - launcher.extraElevationDeg);
            float pp = top, pf = HeightError(flat, top, power, target);
            for (float p = top - step; p >= lo - 1e-3f; p -= step)
            {
                float f = HeightError(flat, p, power, target);
                if (pf < 0f && f >= 0f)
                {
                    float a = p, b = pp;   // a 夠高、b 偏低
                    for (int i = 0; i < 12; i++)
                    {
                        float m = (a + b) * 0.5f;
                        if (HeightError(flat, m, power, target) >= 0f) a = m; else b = m;
                    }
                    hintPitchDeg = (a + b) * 0.5f;
                    headForward = Dir(flat, hintPitchDeg);
                    reach = true;
                    return true;
                }
                pp = p; pf = f;
            }
        }
        float prevP = lo, prevF = HeightError(flat, lo, power, target);
        for (float p = lo + step; p <= hi + 1e-3f; p += step)
        {
            float f = HeightError(flat, p, power, target);
            if (prevF < 0f && f >= 0f)
            {
                // 二分
                float a = prevP, b = p;
                for (int i = 0; i < 12; i++)
                {
                    float m = (a + b) * 0.5f;
                    if (HeightError(flat, m, power, target) < 0f) a = m; else b = m;
                }
                hintPitchDeg = (a + b) * 0.5f;
                headForward = Dir(flat, hintPitchDeg);
                reach = true;
                return true;
            }
            prevP = p; prevF = f;
        }
        // 打不到:指向射最遠的角度(發射仰角 45°,頭的俯仰 = 45° − 額外仰角);太遠時拋物線到不了標靶距離,沒辦法比高低
        hintPitchDeg = Mathf.Clamp(45f - launcher.extraElevationDeg, lo, hi);
        headForward = Dir(flat, hintPitchDeg);
        return true;
    }

    static Vector3 Dir(Vector3 flat, float pitchDeg)
    {
        float r = pitchDeg * Mathf.Deg2Rad;
        return flat * Mathf.Cos(r) + Vector3.up * Mathf.Sin(r);
    }

    // 頭俯仰 pitch 時,拋物線在標靶的水平距離處比標靶中心高多少(負 = 低於;到不了那麼遠 = 很大的負數)
    float HeightError(Vector3 flat, float pitchDeg, float power, Vector3 target)
    {
        if (!launcher.PredictLaunch(Dir(flat, pitchDeg), power, out Vector3 o, out Vector3 v, out _, out _, out _)) return -1e6f;
        Vector3 vFlat = new Vector3(v.x, 0f, v.z);
        float vh = vFlat.magnitude;
        if (vh < 1e-4f) return -1e6f;
        Vector3 d = target - o; d.y = 0f;
        float dist = Vector3.Dot(d, vFlat / vh);
        if (dist <= 0f) return -1e6f;
        float t = dist / vh;
        float y = o.y + v.y * t - 0.5f * launcher.gravity * t * t;
        return y - target.y;
    }

    void SetShowing(bool on, string why)
    {
        if (showing == on) return;
        showing = on;
        if (logEvents) Debug.Log($"[AimHint] {(on ? "出現" : "收起")}({why}),平均力道 {avgPower:F2}", this);
        if (!on)
        {
            // 收起時把台詞換回標靶提示(還在標靶倒數中才換)
            if (lastSaid != null && level.CurrentPhase == HeronLevel.Phase.ATarget)
                level.SayLine(level.targetLine, Mathf.Max(1f, level.TargetSecondsLeft));
            lastSaid = null;
        }
    }

    void EndIntro()
    {
        if (!introShowing) return;
        introShowing = false;
        if (logEvents) Debug.Log($"[AimHint] 教學提示結束(顯示 {introT:F1} 秒、噴了 {introShootSeconds:F1} 秒)", this);
    }

    void SayOnce(string line)
    {
        if (line == lastSaid) return;
        lastSaid = line;
        level.SayLine(line, Mathf.Max(1f, level.TargetSecondsLeft));
        if (logEvents) Debug.Log($"[AimHint] 提示「{line}」:頭俯仰 {hintPitchDeg:F1}°,{(reachable ? "打得到" : "這個力道打不到,吹大力一點")}", this);
    }
}
