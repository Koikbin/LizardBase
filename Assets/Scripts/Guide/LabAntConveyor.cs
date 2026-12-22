using System.Collections.Generic;
using UnityEngine;

// 實驗室的練習螞蟻:「迴轉壽司」。螞蟻沿著 起點 → 終點 的直線走,到終點淡出、從起點淡入,一直循環。
// - 到 GuideRunner 的第 Appear At Step 步(從 1 算)才出現,之後一直保留
// - 被舌頭吃掉的螞蟻回到起點重新出發,線上永遠維持 Count 隻
// - 外觀:程式產生的低面數螞蟻(AntMeshFactory)+ 指定的 URP 透明材質(LabAntHologram.mat),不用自製 shader
//
// 讓 TongueTrigger 吃得到:每隻螞蟻掛現有的 AntWander(不改它的程式),用欄位把它自己的行為關掉:
//   wanderSpeed 0           → 不遊走
//   wanderRadius 很大       → 不會被「離家太遠」拉回去
//   fleeTipRadius / fleeBodyRadius / alarmRadius / eatAlarmRadius 0 → 不逃跑、不驚動別隻
//   groundMask Nothing      → 不貼地(AntWander 會印一次「不會貼地」警告,是預期的)
//   respawnSeconds 很短     → 被吃掉後很快把「已吃掉」狀態清掉;位置由這裡在 LateUpdate 放回起點
// 位置和方向每幀在 LateUpdate 覆寫(在 AntWander.Update 之後),TongueTrigger 下一幀就用這裡擺的位置判斷。
public class LabAntConveyor : MonoBehaviour
{
    [Header("路線(在 Scene 視窗拖這兩個點)")]
    public Transform startPoint;
    public Transform endPoint;

    [Header("什麼時候出現")]
    [Tooltip("留空 = 一開始就出現")]
    public GuideRunner runner;
    [Tooltip("第幾步(從 1 算)開始出現,之後一直保留。實驗室「舌頭捕捉獵物」是第 4 步")]
    [Min(1)] public int appearAtStep = 4;

    [Header("練習目標(2026-12-22:練習吃螞蟻從森林搬到實驗室)")]
    [Tooltip("出現後吃掉幾隻就發 Goal Event、收起來。0 = 沒有目標,一直保留(舊行為)")]
    [Min(0)] public int eatGoal = 0;
    [Tooltip("吃夠時發的引導事件(台詞那一步的完成事件)")]
    public string goalEvent = "lab_ant_practice_done";
    [Tooltip("字幕下方的進度,{0} = 吃了幾隻、{1} = 目標")]
    public string progressFormat = "螞蟻 {0}/{1}";
    [Tooltip("練習中不能移動(螞蟻在眼前走,只要練舌頭)")]
    public bool lockMovement = true;
    [Tooltip("吃夠後幾秒收起來")]
    [Min(0f)] public float hideAfterGoalSeconds = 1f;

    [Header("跟隨玩家(打勾 = 起點、終點由程式擺在玩家眼前的地面,Scene 裡拖的位置會被取代)")]
    public bool followPlayer = true;
    [Tooltip("身體方向參考(Player/LizardBody)。留空 = 用頭的水平方向")]
    public Transform bodyReference;
    [Tooltip("頭(CenterEyeAnchor)。留空 = 從 OVRCameraRig 讀")]
    public Transform head;
    [Tooltip("路線中心在頭前方幾公尺(實際,水平距離)")]
    public float forwardMeters = 0.4f;
    [Tooltip("路線左右各多長(實際公尺)")]
    public float halfWidthMeters = 0.6f;
    [Tooltip("打勾 = 玩家移動或轉身時,螞蟻跟著重新擺到眼前;不勾 = 只在出現時擺一次")]
    public bool relocateWhenMoving = false;
    [Tooltip("頭離上次擺放的位置超過幾公尺(實際,水平)就重新擺到眼前")]
    public float recenterDistanceMeters = 0.5f;
    [Tooltip("身體轉超過幾度就重新擺到眼前")]
    public float recenterAngleDegrees = 60f;
    [Tooltip("重新擺放時淡出、淡入各幾秒")]
    [Min(0.05f)] public float relocateFadeSeconds = 0.4f;
    [Tooltip("哪些 Layer 算地面(預設排除 Ignore Raycast,玩家在那層)")]
    public LayerMask groundMask = ~(1 << 2);

    [Header("數量與速度(實際公尺,自動乘 rig 縮放)")]
    [Min(1)] public int count = 5;
    [Tooltip("前進速度(實際公尺/秒)")]
    [Min(0f)] public float speedMeters = 0.15f;
    [Tooltip("到終點淡出、從起點淡入各花幾秒")]
    [Min(0f)] public float fadeSeconds = 0.5f;
    [Tooltip("螞蟻長度(實際公尺)")]
    [Min(0.005f)] public float antLengthMeters = 0.12f;
    [Tooltip("額外往上抬多少(實際公尺)。0 = 肚子貼著線")]
    public float liftMeters = 0f;

    [Header("外觀")]
    [Tooltip("螞蟻模型:AntRoot 合併成一個網格(Assets/Scripts/Guide/Models/LabAntMesh.asset)。留空 = 程式產生的簡單螞蟻")]
    public Mesh antModel;
    [Tooltip("模型原本的材質(依網格分段的順序)")]
    public Material[] modelMaterials;
    [Tooltip("打勾 = 用下面的半透明全息材質(淡入淡出用透明度);不勾 = 用模型原本的材質(淡入淡出用縮放)")]
    public bool useHologram = false;
    [Tooltip("URP 透明材質(Assets/Scripts/Guide/Materials/LabAntHologram.mat)")]
    public Material material;
    public Color color = Color.white;
    [Range(0f, 1f)] public float opacity = 0.5f;

    [Header("出現時的閃光")]
    [Tooltip("URP 透明材質(Assets/Scripts/Guide/Materials/LabAntFlash.mat)。留空 = 不閃")]
    public Material flashMaterial;
    public Color flashColor = new Color(1f, 1f, 0.8f, 0.85f);
    [Tooltip("閃光持續幾秒")]
    [Min(0.05f)] public float flashSeconds = 0.9f;
    [Tooltip("閃光擴散到多大(直徑,相對螞蟻長度的倍數)")]
    [Min(0.1f)] public float flashSizeRatio = 3f;
    public bool flashOnAppear = true;
    public bool flashOnRelocate = true;
    public bool flashOnRespawn = true;

    [Header("出現時的音效(和閃光同時;沒有閃光材質也會響)")]
    [Tooltip("留空 = 用程式產生的「啵」一聲(往上滑的短音)")]
    public AudioClip appearClip;
    [Range(0f, 1f)] public float appearVolume = 0.5f;
    [Tooltip("兩次音效最少間隔幾秒(一次出現好幾隻時只響一聲)")]
    [Min(0f)] public float appearSoundGapSeconds = 0.15f;
    public bool playAppearSound = true;

    [Header("被吃掉")]
    [Tooltip("被吃掉後隱藏多久才從起點淡入(秒)")]
    [Min(0.05f)] public float hiddenSeconds = 0.3f;
    [Tooltip("重生時起點附近要空出多遠才出發(螞蟻長度的倍數);同時被吃好幾隻時會排隊,不會疊在一起")]
    [Min(0.5f)] public float respawnGapRatio = 1.3f;

    [Header("玩家(留空 = 從場景裡的 OVRCameraRig 讀)")]
    public OVRCameraRig rig;
    public Transform trackingSpace;

    static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");

    class Ant
    {
        public AntWander wander;
        public Renderer renderer;
        public float distance;      // 離起點多遠(世界單位)
        public Vector3 baseScale;   // 原本大小(用縮放淡入淡出時的 1)
        public bool wasEaten;
        public bool waiting;        // 重生後排隊:起點有別隻時先不出發
    }

    class Flash
    {
        public Transform t;
        public Renderer r;
        public float age;
    }

    readonly List<Flash> flashes = new List<Flash>();
    float modelScale = 1f;          // 模型網格 → 世界大小的縮放

    readonly List<Ant> ants = new List<Ant>();
    MaterialPropertyBlock block;
    Mesh mesh;
    float meshLift;                 // 讓肚子貼著線(世界單位)
    bool appeared;
    float builtScale = -1f;

    public bool Appeared => appeared;

    int eatenAtAppear;
    bool goalDone;
    float hideAt = -1f;
    string lastProgress;
    const string PracticeLock = "實驗室練習吃螞蟻";

    void Update()
    {
        if (!appeared && ShouldAppear()) { Appear(); eatenAtAppear = AntWander.EatenCount; }
        if (!appeared || eatGoal <= 0) return;
        if (goalDone)
        {
            if (hideAt >= 0f && Time.time >= hideAt) { hideAt = -1f; gameObject.SetActive(false); }
            return;
        }
        int n = Mathf.Min(AntWander.EatenCount - eatenAtAppear, eatGoal);
        string text = string.Format(progressFormat, n, eatGoal);
        string hint = avoidWalls ? TurnHint() : "";
        if (hint.Length > 0) text = hint + "\n" + text;
        if (runner != null && text != lastProgress) { runner.SetExtraInstruction(text); lastProgress = text; }
        SetLock(lockMovement);
        if (n < eatGoal) return;
        goalDone = true;
        SetLock(false);
        if (runner != null) runner.SetExtraInstruction(string.Empty);
        Debug.Log($"[Guide] 實驗室練習吃螞蟻完成({eatGoal} 隻),發事件 {goalEvent}", this);
        if (!string.IsNullOrEmpty(goalEvent)) GuideEvents.Raise(goalEvent);
        hideAt = Time.time + hideAfterGoalSeconds;
    }

    LizardLocomotion locomotion;
    void SetLock(bool on)
    {
        if (locomotion == null) locomotion = FindFirstObjectByType<LizardLocomotion>();
        if (locomotion == null) return;
        if (on) { if (locomotion.MoveBlockedBy == null) locomotion.MoveBlockedBy = PracticeLock; }
        else if (locomotion.MoveBlockedBy == PracticeLock) locomotion.MoveBlockedBy = null;
    }

    void OnDisable() { if (eatGoal > 0) SetLock(false); }

    bool ShouldAppear()
    {
        if (runner == null) return true;
        return runner.IsFinished || (runner.IsRunning && runner.StepIndex + 1 >= appearAtStep);
    }

    float RigScale()
    {
        if (rig == null) rig = GuideRigUtil.FindRig();
        var space = GuideRigUtil.ResolveTrackingSpace(trackingSpace, rig);
        return space != null ? space.lossyScale.x : 1f;
    }

    void Appear()
    {
        if (startPoint == null || endPoint == null)
        {
            Debug.LogError("[Guide] LabAntConveyor 沒有指定起點或終點。", this);
            enabled = false;
            return;
        }
        if ((useHologram || antModel == null) && material == null) Debug.LogWarning("[Guide] LabAntConveyor 沒有指定全息材質,螞蟻會是粉紅色。", this);

        appeared = true;
        if (followPlayer) PlaceLine();
        BuildMesh();
        block = new MaterialPropertyBlock();

        float length = LineLength();
        for (int i = 0; i < count; i++)
        {
            var go = new GameObject($"練習螞蟻 {i + 1}");
            go.transform.SetParent(transform, true);
            var ant = new Ant { distance = length * i / count };
            Place(go.transform, ant.distance, length);   // AntWander.Start 會讀現在的位置和方向

            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            ant.renderer = go.AddComponent<MeshRenderer>();
            ant.renderer.sharedMaterials = MaterialsFor(mesh);
            ant.renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            ant.renderer.receiveShadows = false;
            float parentScale = Mathf.Max(1e-6f, transform.lossyScale.x);
            ant.baseScale = Vector3.one * (modelScale / parentScale);
            go.transform.localScale = ant.baseScale;
            if (flashOnAppear) SpawnFlash(go.transform.position);

            var w = go.AddComponent<AntWander>();
            w.wanderSpeed = 0f;
            w.wanderRadius = 100000f;
            w.fleeTipRadius = 0f;
            w.fleeBodyRadius = 0f;
            w.alarmRadius = 0f;
            w.eatAlarmRadius = 0f;
            w.groundMask = 0;
            w.autoFootOffset = false;
            w.alignToSlope = false;
            w.maxStepHeight = 0f;
            w.path = null;
            w.respawnSeconds = hiddenSeconds;
            ant.wander = w;

            ants.Add(ant);
        }
        Debug.Log($"[Guide] 練習螞蟻出現:{count} 隻,路線 {length / Mathf.Max(0.0001f, RigScale()):F2} 公尺(實際)");
    }

    void BuildMesh()
    {
        float s = RigScale();
        builtScale = s;
        if (antModel != null)
        {
            // 合併好的 AntRoot 網格:依長度(Z)縮放到 antLengthMeters
            mesh = antModel;
            float len = Mathf.Max(1e-6f, mesh.bounds.size.z);
            modelScale = antLengthMeters * s / len;
            meshLift = -mesh.bounds.min.y * modelScale;
        }
        else
        {
            mesh = AntMeshFactory.Create(antLengthMeters * s);
            mesh.name = "練習螞蟻";
            modelScale = 1f;
            meshLift = -mesh.bounds.min.y;
        }
    }

    Material[] MaterialsFor(Mesh m)
    {
        int n = Mathf.Max(1, m.subMeshCount);
        var mats = new Material[n];
        bool hologram = useHologram || antModel == null || modelMaterials == null || modelMaterials.Length == 0;
        for (int i = 0; i < n; i++)
            mats[i] = hologram ? material : modelMaterials[Mathf.Min(i, modelMaterials.Length - 1)];
        return mats;
    }

    bool FadeByAlpha => useHologram || antModel == null || modelMaterials == null || modelMaterials.Length == 0;

    [Tooltip("每隻螞蟻貼著自己腳下的地面爬(地面凹凸不平時不會鑽進地裡)")]
    public bool followGround = true;

    // 從螞蟻上方往下打射線找地面;找不到回傳 NaN(維持直線高度)
    float AntGroundY(Vector3 p, float s)
    {
        Vector3 origin = p + Vector3.up * (0.4f * s);
        float best = float.MaxValue, y = float.NaN;
        int n = Physics.RaycastNonAlloc(origin, Vector3.down, groundHits, 0.9f * s, groundMask, QueryTriggerInteraction.Ignore);
        for (int i = 0; i < n; i++)
        {
            var hit = groundHits[i];
            if (hit.collider.GetComponentInParent<AntTarget>() != null || hit.collider.GetComponentInParent<AntWander>() != null) continue;
            if (hit.distance < best) { best = hit.distance; y = hit.point.y; }
        }
        return y;
    }
    readonly RaycastHit[] groundHits = new RaycastHit[8];

    float LineLength() => Vector3.Distance(startPoint.position, endPoint.position);

    Vector3 Direction()
    {
        Vector3 d = endPoint.position - startPoint.position;
        return d.sqrMagnitude > 1e-8f ? d.normalized : Vector3.forward;
    }

    void Place(Transform t, float distance, float length)
    {
        Vector3 dir = Direction();
        float s = builtScale > 0f ? builtScale : RigScale();
        Vector3 onLine = startPoint.position + dir * Mathf.Clamp(distance, 0f, length);
        if (snapAntsToGround) onLine.y = NearestGroundY(onLine, onLine.y, s);
        t.position = onLine + Vector3.up * (meshLift + liftMeters * s);
        Vector3 flat = new Vector3(dir.x, 0f, dir.z);
        // 面朝前進方向;路線有坡度時頭跟著上下
        t.rotation = flat.sqrMagnitude > 1e-8f ? Quaternion.LookRotation(dir, Vector3.up) : Quaternion.identity;
    }

    void LateUpdate()
    {
        if (!appeared || startPoint == null || endPoint == null) return;

        float dt = Time.deltaTime;
        if (followPlayer) UpdateFollow(dt);

        float length = LineLength();
        if (length < 1e-5f) return;
        float speed = speedMeters * RigScale();
        float fadeDist = Mathf.Min(speed * fadeSeconds, length * 0.5f);

        UpdateFlashes(Time.deltaTime);

        foreach (var ant in ants)
        {
            if (ant.wander == null) continue;

            if (ant.wander.IsEaten || ant.waiting)
            {
                // 被吃掉 / 等起點空出來:藏在地面下很遠(舌頭抓不到看不見的螞蟻),不在線上
                ant.distance = 0f;
                ant.wander.transform.position = startPoint.position + Vector3.down * (length + 10f);
                SetAlpha(ant, 0f);
                if (ant.wander.IsEaten) { ant.wasEaten = true; continue; }
                if (!StartIsClear(ant, length)) continue;            // 起點還有別隻:繼續排隊
                ant.waiting = false;                                  // 起點空了:從起點出發
                Place(ant.wander.transform, 0f, length);
                if (flashOnRespawn) SpawnFlash(ant.wander.transform.position);
            }
            else if (ant.wasEaten)
            {
                ant.wasEaten = false;                                 // AntWander 剛把它顯示回來:先排隊,起點空了才出發
                ant.waiting = true;
                ant.wander.transform.position = startPoint.position + Vector3.down * (length + 10f);
                SetAlpha(ant, 0f);
                continue;
            }
            if (ant.wander.IsCaught) continue;                        // 黏在舌尖上,由 AntWander 跟著舌尖

            ant.distance += speed * dt;
            if (ant.distance >= length) ant.distance -= length;      // 到終點:回起點(淡出/淡入讓它看起來是消失再出現)

            Place(ant.wander.transform, ant.distance, length);

            float a = fadeDist > 1e-6f ? Mathf.Clamp01(Mathf.Min(ant.distance, length - ant.distance) / fadeDist) : 1f;
            SetAlpha(ant, a);
        }
    }

    // 起點附近(含快到終點、馬上要繞回起點的)沒有別隻線上的螞蟻
    bool StartIsClear(Ant self, float length)
    {
        float s = builtScale > 0f ? builtScale : RigScale();
        float minGap = antLengthMeters * s * respawnGapRatio;
        foreach (var other in ants)
        {
            if (other == self || other.wander == null || other.waiting || other.wander.IsEaten || other.wander.IsCaught) continue;
            float d = Mathf.Min(other.distance, length - other.distance);
            if (d < minGap) return false;
        }
        return true;
    }

    void SetAlpha(Ant ant, float fade)
    {
        if (ant.renderer == null) return;
        float f = fade * relocateAlpha;
        if (!FadeByAlpha)
        {
            // 不透明的原本材質沒辦法淡出:改成縮放出現 / 消失
            ant.renderer.transform.localScale = ant.baseScale * Mathf.Max(0.001f, f);
            return;
        }
        Color c = color;
        c.a = opacity * f;
        ant.renderer.GetPropertyBlock(block);
        block.SetColor(BaseColorId, c);
        ant.renderer.SetPropertyBlock(block);
    }

    // ---------- 閃光:一團光從螞蟻位置擴散後淡掉 ----------

    void SpawnFlash(Vector3 pos)
    {
        PlayAppearSound();
        if (flashMaterial == null) return;
        var go = GameObject.CreatePrimitive(PrimitiveType.Sphere);
        go.name = "螞蟻閃光";
        Destroy(go.GetComponent<Collider>());
        go.transform.SetParent(transform, true);
        go.transform.position = pos;
        var r = go.GetComponent<MeshRenderer>();
        r.sharedMaterial = flashMaterial;
        r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        r.receiveShadows = false;
        go.transform.localScale = Vector3.zero;
        flashes.Add(new Flash { t = go.transform, r = r, age = 0f });
    }

    // ---------- 出現音效 ----------

    AudioSource sfxSource;
    float lastSoundAt = -10f;
    static AudioClip generatedPop;

    void PlayAppearSound()
    {
        if (!playAppearSound || Time.time - lastSoundAt < appearSoundGapSeconds) return;
        lastSoundAt = Time.time;
        if (sfxSource == null)
        {
            sfxSource = gameObject.AddComponent<AudioSource>();
            sfxSource.playOnAwake = false;
            sfxSource.spatialBlend = 0f;   // 2D:玩家縮小後 3D 衰減會太小聲
        }
        var clip = appearClip != null ? appearClip : (generatedPop != null ? generatedPop : (generatedPop = MakePop()));
        sfxSource.PlayOneShot(clip, appearVolume);
    }

    // 「啵」:0.16 秒,頻率 500 → 1500 Hz 往上滑,快速起音、指數衰減,加一點高八度泛音
    static AudioClip MakePop()
    {
        const int rate = 44100;
        const float len = 0.16f;
        int n = (int)(rate * len);
        var data = new float[n];
        float phase = 0f;
        for (int i = 0; i < n; i++)
        {
            float t = i / (float)rate;
            float p = t / len;
            float freq = Mathf.Lerp(500f, 1500f, Mathf.Sqrt(p));
            phase += 2f * Mathf.PI * freq / rate;
            float env = Mathf.Min(1f, t / 0.005f) * Mathf.Exp(-p * 5f);
            data[i] = (Mathf.Sin(phase) * 0.8f + Mathf.Sin(phase * 2f) * 0.2f) * env * 0.8f;
        }
        var clip = AudioClip.Create("螞蟻出現(程式產生)", n, 1, rate, false);
        clip.SetData(data, 0);
        return clip;
    }

    void UpdateFlashes(float dt)
    {
        if (flashes.Count == 0) return;
        float s = builtScale > 0f ? builtScale : RigScale();
        float maxSize = antLengthMeters * s * flashSizeRatio / Mathf.Max(1e-6f, transform.lossyScale.x);
        for (int i = flashes.Count - 1; i >= 0; i--)
        {
            var f = flashes[i];
            f.age += dt;
            float p = Mathf.Clamp01(f.age / flashSeconds);
            if (f.t == null || p >= 1f)
            {
                if (f.t != null) Destroy(f.t.gameObject);
                flashes.RemoveAt(i);
                continue;
            }
            f.t.localScale = Vector3.one * (maxSize * Mathf.Lerp(0.2f, 1f, Mathf.Sqrt(p)));
            Color c = flashColor;
            c.a *= 1f - p * p;   // 前段維持亮,後段才淡掉
            f.r.GetPropertyBlock(block);
            block.SetColor(BaseColorId, c);
            f.r.SetPropertyBlock(block);
        }
    }

    // ---------- 跟隨玩家 ----------

    float relocateAlpha = 1f;     // 重新擺放時整排淡出/淡入
    bool relocating;
    Vector3 placedHeadPos;        // 上次擺放時頭的位置(世界)
    float placedYaw;

    Transform ResolveHead()
    {
        if (head != null) return head;
        if (rig == null) rig = GuideRigUtil.FindRig();
        return GuideRigUtil.ResolveHead(null, rig);
    }

    float BodyYaw(Transform h)
    {
        Transform t = bodyReference != null ? bodyReference : h;
        Vector3 f = t.forward; f.y = 0f;
        if (f.sqrMagnitude < 1e-6f) { f = t.up; f.y = 0f; }
        return f.sqrMagnitude < 1e-6f ? 0f : Mathf.Atan2(f.x, f.z) * Mathf.Rad2Deg;
    }

    void UpdateFollow(float dt)
    {
        var h = ResolveHead();
        if (h == null || startPoint == null || endPoint == null) return;
        float s = RigScale();

        if (!relocating && relocateWhenMoving)
        {
            Vector3 d = h.position - placedHeadPos; d.y = 0f;
            bool far = d.magnitude > recenterDistanceMeters * s;
            bool turned = Mathf.Abs(Mathf.DeltaAngle(placedYaw, BodyYaw(h))) > recenterAngleDegrees;
            if (far || turned) relocating = true;
        }

        float step = dt / Mathf.Max(0.01f, relocateFadeSeconds);
        if (relocating)
        {
            relocateAlpha = Mathf.MoveTowards(relocateAlpha, 0f, step);
            if (relocateAlpha <= 0f)
            {
                PlaceLine();
                float length = LineLength();
                for (int i = 0; i < ants.Count; i++)
                {
                    ants[i].distance = length * i / Mathf.Max(1, ants.Count);   // 重新平均排開
                    if (ants[i].wander == null || ants[i].wander.IsEaten) continue;
                    ants[i].waiting = false;                                     // 排隊中的也一起平均排上線
                    if (flashOnRelocate)
                    {
                        Place(ants[i].wander.transform, ants[i].distance, length);
                        SpawnFlash(ants[i].wander.transform.position);
                    }
                }
                relocating = false;
            }
        }
        else relocateAlpha = Mathf.MoveTowards(relocateAlpha, 1f, step);
    }

    // 把起點、終點擺到玩家眼前最近的地面:頭的水平前方 forwardMeters,往下打射線找地面,路線橫在眼前(由左到右)
    void PlaceLine()
    {
        var h = ResolveHead();
        if (h == null || startPoint == null || endPoint == null) return;
        float s = RigScale();
        float bodyYaw = BodyYaw(h);
        // 2026-12-23 使用者:玩家靠牆時,螞蟻不要整條卡在牆裡 → 找有空間的方向(正前方優先),路線兩端碰到牆就縮短、往另一邊延長
        float yaw = bodyYaw, fwdDist = forwardMeters;
        if (avoidWalls) PickOpenDirection(h, bodyYaw, s, out yaw, out fwdDist);
        lineYaw = yaw;
        Vector3 fwd = Quaternion.Euler(0f, yaw, 0f) * Vector3.forward;
        Vector3 right = Quaternion.Euler(0f, yaw, 0f) * Vector3.right;

        Vector3 center = h.position + fwd * (fwdDist * s);
        center.y = GroundY(center, h.position.y, s);

        float left = halfWidthMeters, rightLen = halfWidthMeters;
        if (avoidWalls)
        {
            float total = halfWidthMeters * 2f;
            float freeL = Mathf.Max(0f, WallClear(center, -right, total, s) - wallMarginMeters);
            float freeR = Mathf.Max(0f, WallClear(center, right, total, s) - wallMarginMeters);
            left = Mathf.Min(freeL, halfWidthMeters);
            rightLen = Mathf.Min(freeR, halfWidthMeters);
            float lack = total - left - rightLen;              // 一邊被牆擋住:另一邊延長補回來
            left = Mathf.Min(freeL, left + lack);
            rightLen = Mathf.Min(freeR, total - left);
            if (left + rightLen < minLineMeters)                // 兩邊都很擠:至少留一小段
            {
                left = Mathf.Max(left, minLineMeters * 0.5f);
                rightLen = Mathf.Max(rightLen, minLineMeters * 0.5f);
            }
        }
        startPoint.position = center - right * (left * s);
        endPoint.position = center + right * (rightLen * s);
        // 兩端:從中心地面上方往下找,取高度最接近中心地面的那一層
        // (坡地往上那端的地面可能比頭還高;從頭往下打會穿過地表、打到底下的地洞,螞蟻就跑到地底)
        startPoint.position = new Vector3(startPoint.position.x, NearestGroundY(startPoint.position, center.y, s), startPoint.position.z);
        endPoint.position = new Vector3(endPoint.position.x, NearestGroundY(endPoint.position, center.y, s), endPoint.position.z);

        placedHeadPos = h.position;
        placedYaw = yaw;
    }

    [Header("避開牆壁(2026-12-23)")]
    [Tooltip("打勾 = 正前方被牆擋住時換一個有空間的方向擺螞蟻(並提示玩家轉過去),路線兩端碰到牆就縮短")]
    public bool avoidWalls = true;
    [Tooltip("螞蟻路線離牆至少多遠(實際公尺)")]
    public float wallMarginMeters = 0.08f;
    [Tooltip("路線最短多長(實際公尺)")]
    public float minLineMeters = 0.4f;
    [Tooltip("螞蟻不在正前方時,字幕下方的提示。{0} = 左邊 / 右邊 / 後面")]
    public string turnHintFormat = "螞蟻在你{0}　轉過去看看";
    float lineYaw;

    // 從頭水平看出去(螞蟻的高度),這個方向多遠會碰到牆(實際公尺);不算玩家自己和地面
    float WallClear(Vector3 fromWorld, Vector3 dir, float maxMeters, float s)
    {
        Vector3 o = fromWorld + Vector3.up * (0.06f * s);
        float best = maxMeters;
        foreach (var hit in Physics.RaycastAll(o, dir, maxMeters * s, groundMask, QueryTriggerInteraction.Ignore))
        {
            if (GuideRigUtil.IsPlayer(hit.collider) || hit.collider.GetComponentInParent<AntTarget>() != null) continue;
            if (hit.normal.y > 0.7f) continue;   // 地面
            best = Mathf.Min(best, hit.distance / s);
        }
        return best;
    }

    // 正前方優先;前面太擠就依序試 ±45、±90、±135、180 度,找第一個前方和左右都夠寬的方向
    void PickOpenDirection(Transform h, float bodyYaw, float s, out float yaw, out float fwdDist)
    {
        float need = halfWidthMeters + wallMarginMeters;
        float[] tries = { 0f, -45f, 45f, -90f, 90f, -135f, 135f, 180f };
        float bestScore = -1f; yaw = bodyYaw; fwdDist = forwardMeters;
        foreach (float d in tries)
        {
            float y = bodyYaw + d;
            Vector3 f = Quaternion.Euler(0f, y, 0f) * Vector3.forward;
            Vector3 r = Quaternion.Euler(0f, y, 0f) * Vector3.right;
            Vector3 feet = new Vector3(h.position.x, GroundY(h.position, h.position.y, s), h.position.z);
            float ahead = WallClear(feet, f, forwardMeters + wallMarginMeters, s);
            float dist = Mathf.Clamp(ahead - wallMarginMeters, 0.15f, forwardMeters);
            Vector3 c = feet + f * (dist * s);
            float width = Mathf.Min(WallClear(c, -r, need * 2f, s), need * 2f) + Mathf.Min(WallClear(c, r, need * 2f, s), need * 2f);
            float score = Mathf.Min(width / (need * 2f), 1f) + (ahead >= 0.2f ? 0.5f : 0f) - Mathf.Abs(d) / 1000f;
            if (score > bestScore + 0.01f) { bestScore = score; yaw = y; fwdDist = dist; }
            if (d == 0f && width >= need * 2f * 0.9f && ahead >= forwardMeters) return;   // 正前方夠寬就用
        }
    }

    // 螞蟻不在臉朝的方向時,提示往哪邊轉
    string TurnHint()
    {
        var h = ResolveHead();
        if (h == null || string.IsNullOrEmpty(turnHintFormat)) return "";
        Vector3 f = h.forward; f.y = 0f;
        if (f.sqrMagnitude < 1e-6f) return "";
        float diff = Mathf.DeltaAngle(Mathf.Atan2(f.x, f.z) * Mathf.Rad2Deg, lineYaw);
        if (Mathf.Abs(diff) < 35f) return "";
        string side = Mathf.Abs(diff) > 135f ? "後面" : diff < 0f ? "左邊" : "右邊";
        return string.Format(turnHintFormat, side);
    }

    // 從頭的高度往下打射線,回傳最近的地面高度;打不到就用中心點原本的高度。靶(AntTarget)不算地面
    float GroundY(Vector3 p, float fromY, float s)
    {
        Vector3 origin = new Vector3(p.x, fromY + 0.1f * s, p.z);
        float best = float.MaxValue, y = p.y;
        foreach (var hit in Physics.RaycastAll(origin, Vector3.down, 5f * s + 1f, groundMask, QueryTriggerInteraction.Ignore))
        {
            if (hit.collider.GetComponentInParent<AntTarget>() != null) continue;
            if (hit.distance < best) { best = hit.distance; y = hit.point.y; }
        }
        if (best == float.MaxValue && placedHeadPos != Vector3.zero) return startPoint.position.y;   // 沒打到:維持上次的高度
        return y;
    }

    [Header("貼地")]
    [Tooltip("路線兩端和每隻螞蟻找地面時,往上、往下各找幾公尺(實際)。坡地、地面凸起時螞蟻跟著地面走,不會埋進去")]
    public float groundSearchMeters = 0.5f;
    [Tooltip("打勾 = 每隻螞蟻每幀貼著腳下的地面(路線中間地面凸起也不會埋進去)")]
    public bool snapAntsToGround = true;

    // 在 refY 上下 groundSearchMeters 內找地面,回傳最接近 refY 的那一層;找不到就回傳 refY
    float NearestGroundY(Vector3 p, float refY, float s)
    {
        float range = groundSearchMeters * s;
        Vector3 origin = new Vector3(p.x, refY + range, p.z);
        float bestDiff = float.MaxValue, y = refY;
        foreach (var hit in Physics.RaycastAll(origin, Vector3.down, range * 2f, groundMask, QueryTriggerInteraction.Ignore))
        {
            if (hit.collider.GetComponentInParent<AntTarget>() != null) continue;
            if (hit.collider.GetComponentInParent<OVRCameraRig>() != null) continue;
            float d = Mathf.Abs(hit.point.y - refY);
            if (d < bestDiff) { bestDiff = d; y = hit.point.y; }
        }
        return y;
    }

    void OnDestroy()
    {
        // 只刪自己產生的網格;用專案裡的螞蟻模型(antModel)時不能刪(頭盔上會真的把模型刪掉)
        if (mesh != null && mesh != antModel) Destroy(mesh);
    }

    void OnDrawGizmos()
    {
        if (startPoint == null || endPoint == null) return;
        Gizmos.color = new Color(1f, 1f, 1f, 0.8f);
        Gizmos.DrawLine(startPoint.position, endPoint.position);
        Gizmos.color = Color.green; Gizmos.DrawWireSphere(startPoint.position, 0.005f);
        Gizmos.color = Color.red;   Gizmos.DrawWireSphere(endPoint.position, 0.005f);
    }
}
