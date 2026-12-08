using UnityEngine;

// 吃掉硬碟(機密資料):掛在場景裡任何一個物件上,Drive 指定硬碟的物件。
//
// 流程:
//   1. 硬碟出現在畫面上(在視野範圍內、夠近、沒被擋住)持續 Seen Hold Seconds → 發出引導事件 drive_seen(只發一次)。
//   2. 舌頭碰到硬碟(整條舌頭任何一段離硬碟外框 ≤ Touch Padding)→ 舌尖黏在硬碟上(接手舌頭 SetOverride,舌頭自動對準硬碟),
//      硬碟外面出現淡淡的白色球,隨時間變濃。要一直吹(或按右扳機)才累積;中斷超過 Dropout Tolerance 就放開、歸零。
//   3. 累積滿 Hold Seconds(預設 2 秒)→ 收起舌頭,硬碟跟著舌尖被吸回嘴裡、邊縮小,白球跟著淡出。
//      收完 → 硬碟隱藏,發出引導事件 drive_eaten。
//
// 舌頭擁有權:跟 TonguePull 一樣用 TongueTrigger.SetOverride / ReleaseOverride。每幀先 ReleaseOverride(this) 再看 IsOverridden,
//   還是 true = 別人(噴螞蟻、失溫死亡、舌頭拉動)拿走 → 中止。
// 硬碟的 Transform 原點可能不在模型中間(匯入的模型常見),所以吸回時先在外框中心建一個空物件,把硬碟掛到它底下再移動/縮小。
//
// Editor 沒頭盔:空白鍵 = 吹(DebugInput)。
[DefaultExecutionOrder(-10)]   // 比 TongueTrigger 早:這一幀接手舌頭,TongueTrigger 同一幀就用覆寫長度
public class DataDriveEat : MonoBehaviour
{
    [Header("硬碟")]
    [Tooltip("要被吃掉的硬碟物件。留空 = 這個物件自己")]
    public Transform drive;

    [Header("參考(留空會自動找)")]
    public TongueTrigger tongue;
    public BlowMicDetector mic;
    public ExpansionInput expansion;
    [Tooltip("判斷「畫面出現硬碟」用的鏡頭。留空 = Camera.main")]
    public Camera viewCamera;

    [Header("看見硬碟")]
    public string seenEvent = "drive_seen";
    [Tooltip("硬碟中心在畫面內的範圍(0~1,0.1 = 離畫面邊緣 10% 以內不算)")]
    [Range(0f, 0.45f)] public float screenMargin = 0.12f;
    [Tooltip("離鏡頭這麼近以內才算看到(公尺,世界)。玩家縮放 0.25 時,世界 2 m ≈ 蜥蜴感覺 8 m")]
    public float seenDistance = 2f;
    [Tooltip("連續看到這麼久(秒)才發事件")]
    public float seenHoldSeconds = 0.3f;
    [Tooltip("勾選 = 鏡頭到硬碟之間被別的碰撞體擋住就不算看到")]
    public bool requireLineOfSight = true;

    [Header("舌頭碰硬碟")]
    [Tooltip("舌頭離硬碟外框這麼近就算碰到(公尺,真實;會乘上玩家縮放)")]
    public float touchPadding = 0.03f;
    [Tooltip("舌頭至少伸出這麼多(0~1)才開始偵測")]
    public float minExtension = 0.03f;
    [Tooltip("碰著多久(秒)才吸回")]
    public float holdSeconds = 2f;
    [Tooltip("吹氣中斷不超過這麼久(秒),進度暫停不歸零;超過就放開")]
    public float dropoutTolerance = 0.3f;
    [Tooltip("右手食指扳機也算吹(跟 TonguePull 一樣)")]
    public bool triggerCountsAsBlow = true;
    [Range(0f, 1f)] public float triggerThreshold = 0.5f;

    [Header("白色球")]
    [Tooltip("球的半徑 = 硬碟外框半徑 x 這個倍數")]
    public float glowRadiusScale = 1.35f;
    public Color glowColor = Color.white;
    [Tooltip("剛碰到時的透明度")]
    [Range(0f, 1f)] public float glowStartAlpha = 0.06f;
    [Tooltip("滿 2 秒時的透明度")]
    [Range(0f, 1f)] public float glowEndAlpha = 0.6f;
    [Tooltip("微微脈動的幅度(半徑比例)")]
    public float glowPulse = 0.04f;
    [Tooltip("球的材質(支援透明的材質)。留空用 Sprites/Default")]
    public Material glowMaterial;

    [Header("吸回")]
    [Tooltip("舌頭收回、硬碟被吸進嘴巴的時間(秒)")]
    public float suckSeconds = 0.6f;
    [Tooltip("硬碟吸到嘴巴時縮成原本的幾倍")]
    public float endScale = 0.05f;
    public string eatenEvent = "drive_eaten";

    [Header("震動")]
    [Range(0f, 1f)] public float holdHapticAmplitude = 0.2f;
    [Range(0f, 1f)] public float holdHapticFrequency = 0.4f;
    [Range(0f, 1f)] public float eatHapticAmplitude = 0.8f;
    public float eatHapticSeconds = 0.15f;

    [Header("音效(空的就不播)")]
    public AudioClip eatSound;
    [Range(0f, 1f)] public float eatVolume = 1f;

    [Header("除錯")]
    public bool logEvents = true;

    public enum State { Idle, Holding, Sucking, WaitTriggerUp, Done }
    public State CurrentState => state;

    State state = State.Idle;
    bool seenRaised;
    float seenTimer;
    Transform pivot;
    Quaternion pivotRestRotation;
    bool pivotAimed;
    Renderer[] driveRenderers;
    Collider[] driveColliders;
    Bounds driveBounds;
    float holdProgress;
    float lastBlowTime;
    float suckT;
    float suckStartLength;
    Transform suckRoot;       // 吸回時硬碟掛在這底下
    Vector3 suckStartPos;
    Vector3 suckStartScale;
    GameObject glow;
    Material glowMat;
    float glowRadius;
    float glowAlpha;
    bool hapticOn;
    float eatHapticUntil = -1f;
    AudioSource audioSource;
    float nextSearch;
    readonly RaycastHit[] hits = new RaycastHit[16];

    float SizeScale => pivot != null ? Mathf.Max(0.0001f, pivot.lossyScale.z) : 1f;
    Vector3 Mouth => pivot.position;

    void Start()
    {
        if (drive == null) drive = transform;
        CacheDrive();
        FindRefs(true);
        audioSource = gameObject.AddComponent<AudioSource>();
        audioSource.playOnAwake = false;
        audioSource.spatialBlend = 0f;
    }

    void CacheDrive()
    {
        driveRenderers = drive.GetComponentsInChildren<Renderer>(true);
        driveColliders = drive.GetComponentsInChildren<Collider>(true);
        driveBounds = ComputeBounds();
        Log($"硬碟 {drive.name} 外框中心 {driveBounds.center:F3} 大小 {driveBounds.size:F3}");
        if (driveRenderers.Length == 0)
            Debug.LogWarning($"[DataDriveEat] {drive.name} 底下沒有 Renderer,用 Transform 位置當硬碟中心", this);
    }

    Bounds ComputeBounds()
    {
        bool init = false;
        var b = new Bounds(drive.position, Vector3.zero);
        foreach (var r in driveRenderers)
        {
            if (r == null || !r.enabled) continue;
            // 空的網格(大小 0)外框中心在模型原點,可能離硬碟很遠;算進來外框會變超大(2026-12-09 白球變 12 m、把玩家推出牆外)
            var rb = r.bounds;
            if (rb.size.sqrMagnitude < 1e-10f) continue;
            if (!init) { b = rb; init = true; } else b.Encapsulate(rb);
        }
        return b;
    }

    void FindRefs(bool logMissing)
    {
        if (tongue == null) tongue = FindFirstObjectByType<TongueTrigger>();
        if (mic == null && tongue != null) mic = tongue.micInput;
        if (mic == null) mic = FindFirstObjectByType<BlowMicDetector>();
        if (expansion == null && tongue != null) expansion = tongue.expansion;
        if (tongue != null && pivot == null) pivot = tongue.transform;
        if (logMissing && tongue == null)
            Debug.LogError("[DataDriveEat] 找不到 TongueTrigger,硬碟吃不到", this);
    }

    void OnDisable()
    {
        if (state == State.Holding || state == State.Sucking || state == State.WaitTriggerUp)
        {
            if (tongue != null) tongue.ReleaseOverride(this);
            RestorePivot();
            if (state != State.WaitTriggerUp) state = State.Idle;
        }
        StopHaptics();
    }

    void OnDestroy()
    {
        if (glow != null) Destroy(glow);
        if (glowMat != null) Destroy(glowMat);
    }

    // ---------- 每幀 ----------

    void Update()
    {
        if (drive == null) return;
        if (tongue == null)
        {
            if (Time.unscaledTime >= nextSearch) { nextSearch = Time.unscaledTime + 1f; FindRefs(false); }
            return;
        }
        float dt = Time.deltaTime;
        if (dt <= 0f) return;   // 暫停選單

        if (state != State.Done && state != State.Sucking) TickSeen(dt);

        if (state == State.Holding || state == State.Sucking || state == State.WaitTriggerUp)
        {
            tongue.ReleaseOverride(this);
            if (tongue.IsOverridden) { Abort("舌頭被其他系統接手"); return; }
        }

        switch (state)
        {
            case State.Idle: TickIdle(); break;
            case State.Holding: TickHolding(dt); break;
            case State.Sucking: TickSucking(dt); break;
            case State.WaitTriggerUp: TickWaitTriggerUp(); break;
        }
        UpdateHaptics();
    }

    void LateUpdate()
    {
        if (pivot == null) return;
        // 黏住、吸回時舌頭一直對準硬碟(頭轉了也一樣)
        if (state == State.Holding || state == State.Sucking)
        {
            Vector3 target = state == State.Holding ? driveBounds.center : (suckRoot != null ? suckRoot.position : driveBounds.center);
            Vector3 d = target - Mouth;
            if (d.sqrMagnitude > 1e-8f)
            {
                Transform head = pivot.parent;
                pivot.rotation = Quaternion.LookRotation(d, head != null ? head.up : Vector3.up);
                pivotAimed = true;
            }
        }
        UpdateGlowTransform();
    }

    // ---------- 看見硬碟 ----------

    void TickSeen(float dt)
    {
        if (seenRaised) return;
        if (IsDriveOnScreen()) seenTimer += dt; else seenTimer = 0f;
        if (seenTimer < seenHoldSeconds) return;
        seenRaised = true;
        Log($"硬碟出現在畫面上,發出 {seenEvent}");
        if (!string.IsNullOrEmpty(seenEvent)) GuideEvents.Raise(seenEvent);
    }

    bool IsDriveOnScreen()
    {
        if (viewCamera == null) viewCamera = Camera.main;
        if (viewCamera == null) return false;
        Vector3 c = driveBounds.center;
        Vector3 camPos = viewCamera.transform.position;
        float dist = Vector3.Distance(camPos, c);
        if (dist > seenDistance) return false;
        Vector3 vp = viewCamera.WorldToViewportPoint(c);
        if (vp.z <= 0f) return false;
        if (vp.x < screenMargin || vp.x > 1f - screenMargin || vp.y < screenMargin || vp.y > 1f - screenMargin) return false;
        if (!requireLineOfSight) return true;

        // 鏡頭到硬碟中心之間,第一個碰到的(不算玩家自己)要是硬碟自己,或什麼都沒碰到
        Vector3 dir = (c - camPos) / Mathf.Max(1e-5f, dist);
        int n = Physics.RaycastNonAlloc(camPos, dir, hits, dist, ~(1 << 2), QueryTriggerInteraction.Ignore);
        Transform player = tongue != null ? tongue.transform.root : null;
        float best = float.MaxValue;
        Collider first = null;
        for (int i = 0; i < n; i++)
        {
            var h = hits[i];
            if (h.collider == null || h.distance >= best) continue;
            if (player != null && h.collider.transform.IsChildOf(player)) continue;
            best = h.distance;
            first = h.collider;
        }
        if (first == null) return true;
        if (first.transform.IsChildOf(drive)) return true;
        // 擋住的東西在硬碟外框裡(例如硬碟自己的碰撞體掛在別處)也算看到
        return driveBounds.Contains(camPos + dir * best);
    }

    // ---------- 待命:舌頭碰到硬碟 ----------

    void TickIdle()
    {
        if (tongue.IsOverridden || tongue.Caught != null) return;
        if (!IsBlowing()) return;
        if (tongue.Extension < minExtension || tongue.tip == null) return;

        driveBounds = ComputeBounds();
        float pad = touchPadding * SizeScale;
        var padded = driveBounds;
        padded.Expand(pad * 2f);

        // 從嘴巴沿舌頭到舌尖,第一個進到硬碟外框(加 padding)的點
        Vector3 a = Mouth, b = tongue.tip.position;
        float len = Vector3.Distance(a, b);
        if (len <= 1e-5f) return;
        float step = Mathf.Max(0.002f, 0.01f * SizeScale);
        int count = Mathf.Max(1, Mathf.CeilToInt(len / step));
        for (int i = 1; i <= count; i++)
        {
            Vector3 p = Vector3.Lerp(a, b, (float)i / count);
            if (!padded.Contains(p)) continue;
            StartHolding();
            return;
        }
    }

    void StartHolding()
    {
        state = State.Holding;
        holdProgress = 0f;
        lastBlowTime = Time.time;
        pivotRestRotation = pivot.localRotation;
        pivotAimed = false;
        SetTongueToDrive();
        ShowGlow();
        Log("舌頭碰到硬碟,開始累積");
        // 還沒判定「看到」就碰到了(例如從很近的角度):補發看到的事件,台詞才不會漏掉
        if (!seenRaised)
        {
            seenRaised = true;
            Log($"碰到時還沒發過 {seenEvent},補發");
            if (!string.IsNullOrEmpty(seenEvent)) GuideEvents.Raise(seenEvent);
        }
    }

    void TickHolding(float dt)
    {
        if (!drive.gameObject.activeInHierarchy) { Release("硬碟不見了"); return; }
        driveBounds = ComputeBounds();
        if (Vector3.Distance(Mouth, driveBounds.center) - BoundsRadius() > tongue.maxLength * SizeScale)
        {
            Release("離硬碟太遠");
            return;
        }
        SetTongueToDrive();

        if (IsBlowing())
        {
            lastBlowTime = Time.time;
            holdProgress += dt;
            if (holdProgress >= holdSeconds) { StartSucking(); return; }
        }
        else if (Time.time - lastBlowTime > dropoutTolerance)
        {
            Release($"吹氣中斷超過 {dropoutTolerance:F2} 秒");
            return;
        }
        float k = holdSeconds > 0f ? Mathf.Clamp01(holdProgress / holdSeconds) : 1f;
        glowAlpha = Mathf.Lerp(glowStartAlpha, glowEndAlpha, k * k * (3f - 2f * k));
    }

    // 舌尖停在硬碟表面(從嘴巴往硬碟中心那條線碰到外框的地方)
    void SetTongueToDrive()
    {
        Vector3 c = driveBounds.center;
        Vector3 d = c - Mouth;
        float dist = d.magnitude;
        float surface = dist;
        if (dist > 1e-5f)
        {
            var ray = new Ray(Mouth, d / dist);
            float enter;
            if (driveBounds.IntersectRay(ray, out enter) && enter > 0f) surface = enter;
        }
        tongue.SetOverride(this, surface / SizeScale, false);
    }

    void Release(string why)
    {
        Log($"放開:{why}");
        HideGlow();
        tongue.ReleaseOverride(this);
        RestorePivot();
        StopHaptics();
        state = State.Idle;
    }

    // ---------- 吸回 ----------

    void StartSucking()
    {
        state = State.Sucking;
        suckT = 0f;
        suckStartLength = tongue.CurrentLength;
        glowAlpha = glowEndAlpha;

        // 在外框中心建一個空物件,硬碟掛上去,之後移動/縮小這個空物件
        driveBounds = ComputeBounds();
        var go = new GameObject("硬碟吸回中");
        suckRoot = go.transform;
        suckRoot.position = driveBounds.center;
        suckRoot.rotation = Quaternion.identity;
        drive.SetParent(suckRoot, true);
        suckStartPos = suckRoot.position;
        suckStartScale = suckRoot.localScale;
        // 碰撞體先關掉,不要在飛回嘴巴時撞到玩家
        foreach (var c in driveColliders) if (c != null) c.enabled = false;

        if (eatSound != null) audioSource.PlayOneShot(eatSound, eatVolume);
        SetHaptics(0.8f, eatHapticAmplitude);
        eatHapticUntil = Time.time + eatHapticSeconds;
        Log("滿 2 秒,收起舌頭、硬碟吸回");
    }

    void TickSucking(float dt)
    {
        suckT += dt / Mathf.Max(0.01f, suckSeconds);
        float t = Mathf.Clamp01(suckT);
        float e = t * t;   // 一開始慢,越靠近嘴巴越快

        float length = Mathf.Lerp(suckStartLength, 0f, e);
        tongue.SetOverride(this, length, false);

        // 硬碟跟著舌尖回到嘴巴
        Vector3 tipPos = Mouth + pivot.forward * length * SizeScale;
        if (suckRoot != null)
        {
            suckRoot.position = Vector3.Lerp(suckStartPos, tipPos, Mathf.Clamp01(e * 1.2f));
            suckRoot.localScale = suckStartScale * Mathf.Lerp(1f, endScale, e);
        }
        glowAlpha = Mathf.Lerp(glowEndAlpha, 0f, t);

        if (t < 1f) return;

        // 吃掉了
        HideGlow();
        HideDrive();
        RestorePivot();
        tongue.SetOverride(this, 0f, false);
        state = State.WaitTriggerUp;
        Log($"硬碟吃掉了,發出 {eatenEvent}");
        if (!string.IsNullOrEmpty(eatenEvent)) GuideEvents.Raise(eatenEvent);
    }

    // 收完後扳機還按著就先不交還(否則 TongueTrigger 讀到右扳機,舌頭馬上又彈出去)
    void TickWaitTriggerUp()
    {
        if (RightTriggerHeld()) { tongue.SetOverride(this, 0f, false); return; }
        tongue.ReleaseOverride(this);
        state = State.Done;
    }

    void Abort(string why)
    {
        Log($"中止:{why}");
        HideGlow();
        RestorePivot();
        StopHaptics();
        if (state == State.Sucking)
        {
            // 已經在吸回途中:直接算吃掉,不要讓硬碟停在半空中
            HideDrive();
            state = State.Done;
            if (!string.IsNullOrEmpty(eatenEvent)) GuideEvents.Raise(eatenEvent);
            return;
        }
        state = state == State.WaitTriggerUp ? State.Done : State.Idle;
    }

    // 硬碟吃掉後藏起來:只關畫面、燈光、碰撞,不關物件本身。
    // 這個腳本掛在硬碟上,關掉物件 = 腳本也停了,會停在「等扳機放開」一直鎖著舌頭(2026-12-09 的 bug)
    void HideDrive()
    {
        if (drive == null) return;
        foreach (var r in drive.GetComponentsInChildren<Renderer>(true)) r.enabled = false;
        foreach (var l in drive.GetComponentsInChildren<Light>(true)) l.enabled = false;
        foreach (var c in drive.GetComponentsInChildren<Collider>(true)) c.enabled = false;
        // 硬碟不是掛在自己身上(Drive 指到別的物件)時,可以直接關掉
        if (drive != transform && !transform.IsChildOf(drive)) drive.gameObject.SetActive(false);
    }

    void RestorePivot()
    {
        if (pivot != null && pivotAimed) pivot.localRotation = pivotRestRotation;
        pivotAimed = false;
    }

    float BoundsRadius() => driveBounds.extents.magnitude;

    // ---------- 白色球 ----------

    void ShowGlow()
    {
        if (glow == null)
        {
            glow = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            glow.name = "硬碟白色球";
            // 立刻拿掉碰撞體(Destroy 要等到這一幀結束,這一幀內玩家的 CharacterController 會被它推開)
            var col = glow.GetComponent<Collider>();
            if (col != null) DestroyImmediate(col);
            Material mat = glowMaterial;
            if (mat == null)
            {
                var sh = Shader.Find("Sprites/Default");
                if (sh != null) mat = new Material(sh);
            }
            else mat = new Material(mat);
            glowMat = mat;
            var r = glow.GetComponent<Renderer>();
            if (glowMat != null) r.sharedMaterial = glowMat;
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            r.receiveShadows = false;
        }
        glowRadius = BoundsRadius() * glowRadiusScale;
        glowAlpha = glowStartAlpha;
        glow.SetActive(true);
        UpdateGlowTransform();
    }

    void HideGlow()
    {
        if (glow != null) glow.SetActive(false);
    }

    void UpdateGlowTransform()
    {
        if (glow == null || !glow.activeSelf) return;
        Vector3 c = driveBounds.center;
        float s = 1f;
        if (state == State.Sucking && suckRoot != null)
        {
            c = suckRoot.position;
            s = suckRoot.localScale.x / Mathf.Max(1e-5f, suckStartScale.x);
        }
        float pulse = 1f + glowPulse * Mathf.Sin(Time.time * 6f);
        glow.transform.position = c;
        glow.transform.localScale = Vector3.one * (glowRadius * 2f * s * pulse);
        if (glowMat != null)
        {
            var col = glowColor;
            col.a = glowAlpha;
            glowMat.color = col;
        }
    }

    // ---------- 輸入、震動 ----------

    bool IsBlowing()
    {
        if (DebugInput.Active) return DebugInput.Blow01 > 0.1f;
        if (tongue.useDepth && mic != null && mic.isActiveAndEnabled && mic.IsBlowing) return true;
        return triggerCountsAsBlow && RightTriggerExtendsTongue()
            && OVRInput.Get(OVRInput.Axis1D.PrimaryIndexTrigger, OVRInput.Controller.RTouch) >= triggerThreshold;
    }

    bool RightTriggerExtendsTongue()
    {
        if (expansion != null && expansion.IsCalibrating) return false;
        return tongue.triggerAlsoWorks || !tongue.useDepth;
    }

    bool RightTriggerHeld()
    {
        if (DebugInput.Active) return false;
        if (expansion != null && expansion.IsCalibrating) return false;
        return OVRInput.Get(OVRInput.Axis1D.PrimaryIndexTrigger, OVRInput.Controller.RTouch) >= triggerThreshold;
    }

    void UpdateHaptics()
    {
        if (eatHapticUntil > 0f)
        {
            if (Time.time < eatHapticUntil) return;
            eatHapticUntil = -1f;
            StopHaptics();
        }
        bool light = state == State.Holding && Time.time - lastBlowTime < 0.05f;
        if (light) SetHaptics(holdHapticFrequency, holdHapticAmplitude);
        else if (hapticOn) StopHaptics();
    }

    void SetHaptics(float freq, float amp)
    {
        if (DebugInput.Active) return;
        OVRInput.SetControllerVibration(freq, amp, OVRInput.Controller.LTouch);
        OVRInput.SetControllerVibration(freq, amp, OVRInput.Controller.RTouch);
        hapticOn = amp > 0f;
    }

    void StopHaptics()
    {
        if (!hapticOn) return;
        OVRInput.SetControllerVibration(0f, 0f, OVRInput.Controller.LTouch);
        OVRInput.SetControllerVibration(0f, 0f, OVRInput.Controller.RTouch);
        hapticOn = false;
    }

    void Log(string msg)
    {
        if (logEvents) Debug.Log("[DataDriveEat] " + msg, this);
    }
}
