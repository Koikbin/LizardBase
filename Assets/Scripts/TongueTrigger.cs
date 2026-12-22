using UnityEngine;

// 舌頭:吹龍(麥克風 BlowMicDetector,可選深度輔助,見 lengthSource)或右手扳機或鍵盤假輸入 → 舌頭伸出 → 舌頭任何一段碰到能吃的東西就黏住
// (最靠近嘴巴的優先,舌頭停在那裡不穿過去)→ 縮回就吃掉。
// 能吃的東西:螞蟻(AntWander → 毒素)、TongueFood(水珠 → 水分、礦石 → 礦石能量),都實作 ITongueEdible。
// 掛在 TonguePivot。tongue 指向 Tongue 立方體,tip 指向 Tip。
// 注意:這份腳本會自己設定 tongue 的 Scale Z 與 Local Position Z,tip 的 Local Position Z,
// 假設 Tongue 是 TonguePivot 底下的單位立方體、朝 +Z 伸出。
public class TongueTrigger : MonoBehaviour
{
    public Transform tongue;
    public Transform tip;
    [Tooltip("2026-12-22:舌頭粗細倍數,開始時乘在舌頭的 x、y 縮放和舌尖上(長度照舊)。1 = 場景裡設定的粗細")]
    [Min(0.1f)] public float thicknessScale = 1.5f;
    [Tooltip("2026-12-22:勾選 = 開始時把舌頭的方塊網格換成圓柱(沿 Z 軸,兩端有圓蓋),粗細、長度照舊")]
    public bool roundTongue = true;
    [Range(6, 48)] public int roundSegments = 20;
    [Header("舌尖碰到東西會鼓起來(2026-12-22)")]
    [Tooltip("勾選 = 舌尖有一顆圓球(平常跟舌頭一樣粗,把圓柱的尾端收圓);碰到螞蟻、水珠、牆面或地面時鼓起來,離開後縮回")]
    public bool tipBulge = true;
    [Tooltip("碰到東西時舌尖鼓到舌頭粗細的幾倍")]
    [Min(1f)] public float bulgeScale = 1.8f;
    [Tooltip("剛碰到的那一下多鼓多少(之後彈回 Bulge Scale),像軟軟的東西壓上去")]
    [Min(0f)] public float bulgePop = 0.35f;
    [Tooltip("鼓起/縮回的速度(越大越快)")]
    [Min(0.1f)] public float bulgeSpeed = 18f;
    [Tooltip("舌尖離表面多近(舌頭半徑的幾倍)算碰到")]
    [Min(0.5f)] public float bulgeTouchRadius = 1.3f;
    public BlowoutDepthProbe depthInput;
    [Tooltip("用吹龍(深度)控制舌頭。關掉 = 只用右手食指扳機(錄 demo 時比較穩)")]
    public bool useDepth = true;
    [Tooltip("用吹龍時,右手食指扳機也能伸舌頭(兩個取比較大的)")]
    public bool triggerAlsoWorks = true;
    [Tooltip("膨脹校準時右扳機是確認鍵,指定後校準期間扳機不會伸舌頭")]
    public ExpansionInput expansion;

    // 舌頭長度從哪裡來(useDepth 打開時才有作用;關掉 = 只用扳機)
    public enum LengthSource { MicOnly, DepthAssist, DepthOnly }
    [Header("吹龍:麥克風 / 深度")]
    [Tooltip("MicOnly = 只看麥克風閘門,長度跟著 BlowLevel01。\nDepthAssist = 閘門開時,深度有長條就取深度長度和 BlowLevel01 比較長的那個,沒有就用 BlowLevel01;變短有速度上限;閘門關時完全不看深度。\nDepthOnly = 舊行為,只看深度")]
    public LengthSource lengthSource = LengthSource.MicOnly;
    [Tooltip("麥克風吹龍偵測。留空會自動找")]
    public BlowMicDetector micInput;
    [Tooltip("麥克風閘門關閉後舌頭縮回的速度(0~1 長度/秒)。有指定 Depth Input 時用它的 Retract Speed 換算,但至少這麼快(2026-12-21 太晚收回:5→8)")]
    public float micRetractPerSecond = 8f;
    [Tooltip("DepthAssist:閘門開著時舌頭變短的速度上限(0~1 長度/秒)。0 = 不限制。" +
             "2026-11-21 用 15:44 的紀錄模擬:不限制時吹氣中舌頭突然掉 8 次,每秒 5 還有 4 次,每秒 2 = 0 次")]
    public float assistMaxDropPerSecond = 2f;

    // ---- 外部覆寫:舌頭只有一個擁有者(這個腳本)。別的腳本(例如噴射螞蟻 AntLauncher)要控制舌頭時呼叫 SetOverride,
    //      被覆寫期間不讀自己的輸入,舌頭長度 = 外部給的長度;ReleaseOverride 後從當下的長度平滑接回自己的輸入,不會閃。
    object overrideOwner;
    float overrideLength;       // TonguePivot 本地單位(和 maxLength 同單位)
    bool overrideAllowCatch;
    public bool IsOverridden => overrideOwner != null;
    // 目前舌頭長度(TonguePivot 本地單位),外部接手時從這個長度開始,舌頭才不會跳
    public float CurrentLength { get; private set; }

    // owner = 誰在控制;length = 舌頭長度(TonguePivot 本地單位,0 ~ maxLength);allowCatch = 這段時間能不能黏住東西
    public void SetOverride(object owner, float length, bool allowCatch)
    {
        if (owner == null) return;
        overrideOwner = owner;
        overrideLength = Mathf.Clamp(length, 0f, maxLength);
        overrideAllowCatch = allowCatch;
    }

    // 只有目前的擁有者能交還
    public void ReleaseOverride(object owner)
    {
        if (owner != null && overrideOwner == owner) overrideOwner = null;
    }

    public bool DepthStripFound => strip != null && strip.HornFound;
    float blowLength;     // MicOnly / DepthAssist 目前的長度(0~1)
    DepthStripDetector strip;
    float nextMicSearch;   // 下一次可以搜尋 BlowMicDetector 的時間
    float nextStripSearch; // 下一次可以搜尋 DepthStripDetector 的時間

    public float maxLength = 1.5f;
    public float catchDistance = 0.3f;  // 已不使用,改看下面的 Catch Length / Width / Height
    public float smoothing = 18f;       // 越大越跟手,延遲越小
    public float catchAbove = 0.5f;     // t 超過這個才抓
    public float eatBelow = 0.1f;       // t 低於這個才吃
    public float threatAbove = 0.15f;   // t 超過這個,螞蟻才開始怕舌尖

    [Tooltip("舌頭伸過 Catch Above 之後,有幾秒可以黏螞蟻。時間一到就不能再黏,即使舌頭還伸著。")]
    public float strikeWindow = 0.25f;
    [Tooltip("舌頭要縮到比這個值短,下一次伸出才能再出擊。必須小於 Catch Above。")]
    public float rearmBelow = 0.3f;
    [Tooltip("勾選 = 黏到螞蟻後舌頭自動把牠捲回嘴裡(不管還有沒有在吹),Reel In Seconds 秒捲完就吃掉。不勾 = 舊行為(停止吹、舌頭縮回才吃)")]
    public bool autoReelIn = true;
    [Tooltip("捲回嘴裡最少幾秒(真實);距離遠的照 Reel Max Speed 會更久")]
    [Min(0.05f)] public float reelInSeconds = 0.5f;
    [Tooltip("捲回的平均速度上限(真實公尺/秒):遠的螞蟻要花比較久,才看得到牠沿著舌頭回來。0 = 不限制,一律 Reel In Seconds 秒")]
    [Min(0f)] public float reelMaxSpeed = 6f;

    [Tooltip("抓取範圍沿螞蟻身體方向的總長度(公尺)。")]
    public float catchLength = 0.6f;
    [Tooltip("抓取範圍的左右總寬度(公尺)。")]
    public float catchWidth = 0.3f;
    [Tooltip("抓取範圍的上下總高度(公尺)。")]
    public float catchHeight = 0.3f;
    [Tooltip("舌頭上的點在螞蟻橢圓體算出來的值小於這個就算抓到。1 = 剛好在 Catch Length/Width/Height 的橢圓體內;" +
             "1.2 = 每個方向大約放大 1.1 倍(值是距離的平方,√1.2 ≈ 1.095)")]
    public float catchThreshold = 1.2f;

    [Tooltip("沿著舌頭檢查的間隔(公尺,真實大小)。整條舌頭碰到都算,越小越準但越耗效能。")]
    public float catchStep = 0.03f;

    // 舌頭跟著玩家大小縮放(TonguePivot 在相機底下);抓取範圍也跟著縮放
    public float SizeScale => transform.lossyScale.x;

    public float Extension { get; private set; }    // 0~1,平滑後
    public float RawInput { get; private set; }     // 0~1,平滑前
    public ITongueEdible Caught { get; private set; }
    public string CaughtName => Caught != null ? Caught.DisplayName : null;
    public bool StrikeWindowOpen => Time.time < windowEnd;
    bool needRelease;

    bool armed = true;
    float prevExtension;
    float windowEnd = -1f;
    float caughtLength;   // 黏住時的舌頭長度
    bool reeling;         // 正在把黏到的螞蟻捲回嘴裡
    float reelStart, reelFrom, reelDuration;
    readonly System.Collections.Generic.List<ITongueEdible> candidates = new System.Collections.Generic.List<ITongueEdible>();

    void Awake()
    {
        // 舌頭方塊的碰撞體沒有用到(抓東西是用距離判斷),而且舌頭伸出時會擋住玩家的身體(CharacterController 會撞到自己子物件的碰撞體)
        if (tongue != null)
            foreach (var c in tongue.GetComponentsInChildren<Collider>(true)) c.enabled = false;
        if (roundTongue && tongue != null)
        {
            var mf = tongue.GetComponent<MeshFilter>();
            if (mf != null) mf.sharedMesh = BuildCylinderZ(roundSegments);
        }
        if (!Mathf.Approximately(thicknessScale, 1f))
        {
            if (tongue != null) { var s = tongue.localScale; s.x *= thicknessScale; s.y *= thicknessScale; tongue.localScale = s; }
            if (tip != null) tip.localScale *= thicknessScale;
        }
    }

    void OnValidate()
    {
        strikeWindow = Mathf.Max(0f, strikeWindow);
        rearmBelow = Mathf.Clamp(rearmBelow, 0f, Mathf.Max(0f, catchAbove - 0.01f));
    }

    [Tooltip("遊戲中按下左手搖桿(往下壓)切換吹龍偵測開/關;扳機一直都能用。左手把震一下 = 開、震兩下 = 關")]
    public bool allowDepthToggle = true;

    [Header("畫面提示:吹龍偵測開/關")]
    [Tooltip("在視野左下角一直顯示吹龍偵測目前是開還是關")]
    public bool showDepthState = true;
    [Tooltip("提示在頭部座標的位置(公尺,真實大小):x 左右、y 上下、z 前方距離")]
    public Vector3 depthStateOffset = new Vector3(-0.17f, -0.14f, 0.6f);
    public float depthStateFontSize = 0.2f;
    public Color depthOnColor = new Color(0.3f, 1f, 0.4f);
    public Color depthOffColor = new Color(1f, 0.45f, 0.35f);

    TMPro.TextMeshPro depthStateText;
    bool shownDepthState;
    bool hasShownDepthState;

    float buzzUntil = -1f;
    float buzzAgainAt = -1f;

    // 提示掛在頭(TonguePivot 的上層)底下,會跟著視線,也會跟著玩家縮放
    void UpdateDepthStateLabel()
    {
        if (depthStateText == null)
        {
            if (!showDepthState) return;
            Transform head = transform.parent != null ? transform.parent : transform;
            var go = new GameObject("BlowStateLabel");
            go.transform.SetParent(head, false);
            depthStateText = go.AddComponent<TMPro.TextMeshPro>();
            depthStateText.alignment = TMPro.TextAlignmentOptions.Center;
            depthStateText.textWrappingMode = TMPro.TextWrappingModes.NoWrap;
            depthStateText.rectTransform.sizeDelta = new Vector2(0.3f, 0.06f);
            // 永遠畫在最前面,不會被地面擋住
            Material m = depthStateText.fontMaterial;
            m.SetFloat(TMPro.ShaderUtilities.ShaderTag_ZTestMode, (float)UnityEngine.Rendering.CompareFunction.Always);
            m.renderQueue = 4000;
        }

        depthStateText.gameObject.SetActive(showDepthState);
        if (!showDepthState) return;

        depthStateText.transform.localPosition = depthStateOffset;
        depthStateText.transform.localRotation = Quaternion.identity;
        depthStateText.fontSize = depthStateFontSize;

        bool on = useDepth && HasBlowSource();
        if (hasShownDepthState && on == shownDepthState) return;
        hasShownDepthState = true;
        shownDepthState = on;
        depthStateText.text = on ? "BLOW ON" : "BLOW OFF";
        depthStateText.color = on ? depthOnColor : depthOffColor;
    }

    void OnDestroy()
    {
        if (depthStateText != null) Destroy(depthStateText.gameObject);
    }

    void UpdateDepthToggle()
    {
        if (allowDepthToggle && OVRInput.GetDown(OVRInput.Button.PrimaryThumbstick, OVRInput.Controller.LTouch))
        {
            useDepth = !useDepth;
            Debug.Log("[TongueTrigger] 吹龍偵測 " + (useDepth ? "開" : "關"));
            Buzz();
            buzzAgainAt = useDepth ? -1f : Time.unscaledTime + 0.3f;   // 關 = 震兩下
        }
        if (buzzAgainAt > 0f && Time.unscaledTime >= buzzAgainAt) { buzzAgainAt = -1f; Buzz(); }
        if (buzzUntil > 0f && Time.unscaledTime >= buzzUntil)
        {
            buzzUntil = -1f;
            OVRInput.SetControllerVibration(0f, 0f, OVRInput.Controller.LTouch);
        }
    }

    void Buzz()
    {
        OVRInput.SetControllerVibration(1f, 0.8f, OVRInput.Controller.LTouch);
        buzzUntil = Time.unscaledTime + 0.15f;
    }

    void Update()
    {
        UpdateDepthToggle();
        UpdateDepthStateLabel();
        bool reelDone = false;
        if (IsOverridden)
        {
            // 被覆寫:不讀自己的輸入,長度直接用外部給的(外部自己會平滑)
            float ext = maxLength > 0f ? overrideLength / maxLength : 0f;
            RawInput = ext;
            Extension = ext;
            blowLength = ext;   // 交還後從現在的長度開始縮回,不會用到覆寫前的舊值而突然伸出
        }
        else
        {
            RawInput = ReadInput();
            if (reeling && Caught != null)
            {
                // 黏到螞蟻:舌頭從黏到的長度捲回嘴裡(一開始慢一點),螞蟻黏在舌尖沿著舌頭回來,到嘴裡才吃掉
                float u = Mathf.Clamp01((Time.time - reelStart) / reelDuration);
                Extension = Mathf.Lerp(reelFrom, 0f, Mathf.Pow(u, 1.5f));
                reelDone = u >= 1f;
            }
            else
            {
                reeling = false;
                float k = 1f - Mathf.Exp(-smoothing * Time.deltaTime);
                Extension = Mathf.Lerp(Extension, RawInput, k);
            }
        }

        float len = Extension * maxLength;
        // 黏住東西後,舌頭停在黏到的位置,不會穿過去繼續伸長(縮回照常)
        if (Caught != null) len = Mathf.Min(len, caughtLength);
        if (tongue != null)
        {
            var s = tongue.localScale; s.z = Mathf.Max(0.001f, len); tongue.localScale = s;
            var p = tongue.localPosition; p.z = len * 0.5f; tongue.localPosition = p;
        }
        if (tip != null)
        {
            var tp = tip.localPosition; tp.z = len; tip.localPosition = tp;
        }
        CurrentLength = len;

        AntWander.Threat = (Extension > threatAbove && tip != null) ? tip : null;

        // 黏過東西後:要停止吹氣(輸入也低於 Rearm Below)才能再黏,一直吹著不會捲回後又自動黏下一個
        if (Extension < rearmBelow && (!needRelease || RawInput < rearmBelow)) { armed = true; needRelease = false; }

        // 由下往上跨過 catchAbove 的那一幀才開窗口,每次伸出只開一次
        if (armed && prevExtension <= catchAbove && Extension > catchAbove)
        {
            windowEnd = Time.time + strikeWindow;
            armed = false;
        }
        prevExtension = Extension;

        bool catchAllowed = !IsOverridden || overrideAllowCatch;
        if (Caught == null && catchAllowed && StrikeWindowOpen && Extension > catchAbove && tip != null)
            TryCatch();
        // 自動捲回時要真的捲到嘴裡才吃(Eat Below × 8 公尺的舌頭 = 離嘴 0.8 公尺就消失);不是自動捲回才看 Eat Below
        else if (Caught != null && (reeling && !IsOverridden ? reelDone : Extension < eatBelow))
        {
            reeling = false;
            var eaten = Caught;
            Caught = null;
            eaten.OnEaten();
        }
    }

    // 重來時:放掉黏住的東西(不吃掉)
    public void DropCaught()
    {
        if (Caught is AntWander ant) ant.Release();
        Caught = null;
        reeling = false;
    }

    float ReadInput()
    {
        if (DebugInput.Active) return DebugInput.Blow01;
        // 右手食指扳機:按多深舌頭伸多長(膨脹校準時扳機是確認鍵,不伸舌頭)
        float trigger = (expansion != null && expansion.IsCalibrating) ? 0f
            : OVRInput.Get(OVRInput.Axis1D.PrimaryIndexTrigger, OVRInput.Controller.RTouch);
        if (useDepth && HasBlowSource())
        {
            float blow = ReadBlow01();
            return triggerAlsoWorks ? Mathf.Max(blow, trigger) : blow;
        }
        return trigger;
    }

    bool HasBlowSource()
    {
        if (lengthSource == LengthSource.DepthOnly) return depthInput != null;
        // 沒找到時每 1 秒才搜尋一次整個場景(FullTest 很大,不要每幀找)
        if (micInput == null && Time.unscaledTime >= nextMicSearch)
        {
            nextMicSearch = Time.unscaledTime + 1f;
            micInput = FindAnyObjectByType<BlowMicDetector>();
        }
        return micInput != null;
    }

    // 吹龍輸入 0~1。舌頭完全由吹氣控制,沒有自動縮回計時
    float ReadBlow01()
    {
        if (lengthSource == LengthSource.DepthOnly)
        {
            blowLength = 0f;
            return Mathf.Clamp01(depthInput.Length01);
        }

        if (micInput.IsBlowing)
        {
            float target = micInput.BlowLevel01;
            if (lengthSource == LengthSource.DepthAssist && depthInput != null)
            {
                // 由 BlowoutDepthProbe 執行時建立;沒找到時每 1 秒才搜尋一次整個場景
                if (strip == null && Time.unscaledTime >= nextStripSearch)
                {
                    nextStripSearch = Time.unscaledTime + 1f;
                    strip = FindAnyObjectByType<DepthStripDetector>();
                }
                // 取深度和麥克風比較長的那個:深度只能讓舌頭變長。
                // 2026-11-21 實測:深度有時把完全伸出的吹龍量成 0(047 號),直接用深度會讓舌頭縮一下又彈出;
                // 停吹後吹龍還伸著但不出聲時(071 號),深度比麥克風準。
                if (DepthStripFound) target = Mathf.Max(target, depthInput.Length01);
                target = Mathf.Clamp01(target);
                // 變長立刻跟上;變短最多每秒 assistMaxDropPerSecond,深度一下看得到一下看不到時舌頭不會突然掉
                blowLength = (target >= blowLength || assistMaxDropPerSecond <= 0f)
                    ? target
                    : Mathf.MoveTowards(blowLength, target, assistMaxDropPerSecond * Time.deltaTime);
            }
            else
            {
                blowLength = Mathf.Clamp01(target);
            }
        }
        else
        {
            // 閘門關閉:照深度那邊的 retractSpeed(公尺/秒)換算成 0~1 長度/秒縮回;深度完全不看
            float rate = micRetractPerSecond;
            if (depthInput != null)
            {
                float span = depthInput.Extended - depthInput.Retracted;
                if (depthInput.retractSpeed > 0f && span > 0.0001f) rate = Mathf.Max(micRetractPerSecond, depthInput.retractSpeed / span);
            }
            blowLength = Mathf.MoveTowards(blowLength, 0f, rate * Time.deltaTime);
        }
        return blowLength;
    }

    // 點在螞蟻的抓取範圍內時小於 1(已經除以 catchThreshold,其他地方一律用「小於 1」判斷);橢圓體的長軸沿著身體方向。
    public float CatchValue(AntWander ant, Vector3 point)
    {
        Vector3 off = point - ant.transform.position;
        Vector3 forward = ant.BodyForward;
        Vector3 side = Vector3.Cross(Vector3.up, forward);

        float k = SizeScale;
        float x = Vector3.Dot(off, forward) / (catchLength * 0.5f * k);
        float y = off.y / (catchHeight * 0.5f * k);
        float z = Vector3.Dot(off, side) / (catchWidth * 0.5f * k);
        return (x * x + y * y + z * z) / Mathf.Max(0.0001f, catchThreshold);
    }

    // 整條舌頭都算:從嘴巴往舌尖每隔 catchStep 取一個點,第一個碰到東西的點就抓那個東西
    // (最靠近嘴巴的優先),舌頭停在那個長度,不會穿過去。
    void TryCatch()
    {
        Transform space = tip.parent != null ? tip.parent : transform;
        Vector3 tipLocal = tip.localPosition;
        float len = tipLocal.z;
        float step = Mathf.Max(0.005f, catchStep * SizeScale / Mathf.Max(0.0001f, space.lossyScale.z));   // 換成 TonguePivot 座標
        int count = Mathf.Max(1, Mathf.CeilToInt(len / step));

        // 先篩出舌頭附近的東西,避免每個點都把全部螞蟻、水珠算一遍
        var segment = new Bounds(space.TransformPoint(new Vector3(tipLocal.x, tipLocal.y, 0f)), Vector3.zero);
        segment.Encapsulate(tip.position);
        segment.Expand(2f * Mathf.Max(catchLength, catchWidth, catchHeight) * SizeScale);
        candidates.Clear();
        foreach (var a in AntWander.All) if (segment.Contains(a.transform.position)) candidates.Add(a);
        foreach (var f in TongueFood.All) if (segment.Intersects(f.WorldBounds())) candidates.Add(f);
        if (candidates.Count == 0) return;

        for (int i = 1; i <= count; i++)
        {
            float z = Mathf.Min(len, i * step);
            Vector3 p = space.TransformPoint(new Vector3(tipLocal.x, tipLocal.y, z));
            ITongueEdible best = null;
            float bestD = 1f;
            foreach (var e in candidates) Consider(e, p, ref best, ref bestD);
            if (best == null) continue;

            caughtLength = z;
            // 舌尖先移到抓到的位置,讓 OnCaught 黏在正確的地方
            tip.localPosition = new Vector3(tipLocal.x, tipLocal.y, z);
            best.OnCaught(tip);
            Caught = best;
            // 一次伸出只能黏一個:關掉這次的窗口,要縮回(低於 Rearm Below)再伸出才會再黏
            // (2026-12-21 使用者:吃完第一隻時窗口還開著,舌頭又伸出去就掃到第二隻)
            windowEnd = 0f;
            armed = false;
            needRelease = true;
            if (autoReelIn)
            {
                reeling = true;
                reelStart = Time.time;
                reelDuration = Mathf.Max(0.05f, reelInSeconds, reelMaxSpeed > 0f ? z / reelMaxSpeed : 0f);
                reelFrom = maxLength > 0f ? Mathf.Min(Extension, z / maxLength) : 0f;
            }
            return;
        }
    }

    void Consider(ITongueEdible e, Vector3 tipPos, ref ITongueEdible best, ref float bestD)
    {
        if (!e.CanBeCaught) return;
        float d = e.CatchValue(this, tipPos);
        if (d < bestD) { bestD = d; best = e; }
    }

    Transform bulge;
    Renderer tongueRenderer, bulgeRenderer;
    float bulgeNow = 1f, bulgeVel;
    bool wasTouching;
    readonly Collider[] bulgeHits = new Collider[8];
    Transform bodyRoot;

    void LateUpdate()
    {
        if (!tipBulge || tongue == null || tip == null) { if (bulge != null) bulge.gameObject.SetActive(false); return; }
        if (bulge == null)
        {
            var mf = tongue.GetComponent<MeshFilter>();
            tongueRenderer = tongue.GetComponent<Renderer>();
            if (mf == null || tongueRenderer == null) { tipBulge = false; return; }
            var go = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            go.name = "舌尖鼓起(執行時產生)";
            Destroy(go.GetComponent<Collider>());
            bulge = go.transform;
            bulge.SetParent(tongue.parent, false);
            bulgeRenderer = go.GetComponent<Renderer>();
            bulgeRenderer.sharedMaterials = tongueRenderer.sharedMaterials;
            bulgeRenderer.shadowCastingMode = tongueRenderer.shadowCastingMode;
            go.layer = tongue.gameObject.layer;
            var loco = GetComponentInParent<LizardLocomotion>();
            bodyRoot = loco != null ? loco.transform : transform.root;
        }
        bool visible = tongueRenderer.enabled && tongueRenderer.gameObject.activeInHierarchy && CurrentLength > tongue.localScale.x * 0.5f;
        bulge.gameObject.SetActive(visible);
        if (!visible) { bulgeNow = 1f; bulgeVel = 0f; wasTouching = false; return; }

        // 舌頭粗細(TonguePivot 座標)→ 世界半徑
        float thick = Mathf.Max(tongue.localScale.x, tongue.localScale.y);
        float worldRadius = thick * 0.5f * tongue.parent.lossyScale.x;
        bool touching = Caught != null;
        if (!touching)
        {
            int n = Physics.OverlapSphereNonAlloc(tip.position, worldRadius * bulgeTouchRadius, bulgeHits, ~0, QueryTriggerInteraction.Ignore);
            for (int i = 0; i < n && !touching; i++)
            {
                var c = bulgeHits[i];
                if (c == null || (bodyRoot != null && c.transform.IsChildOf(bodyRoot))) continue;
                touching = true;
            }
        }
        if (touching && !wasTouching) bulgeVel += bulgePop * bulgeSpeed;   // 剛碰到:彈一下
        wasTouching = touching;
        float target = touching ? bulgeScale : 1f;
        // 彈簧:往目標拉、帶一點阻尼,會稍微超過再回來
        float k = bulgeSpeed * bulgeSpeed, d = 2f * 0.55f * bulgeSpeed;
        bulgeVel += (k * (target - bulgeNow) - d * bulgeVel) * Time.deltaTime;
        bulgeNow = Mathf.Max(0.5f, bulgeNow + bulgeVel * Time.deltaTime);

        bulge.localPosition = new Vector3(tongue.localPosition.x, tongue.localPosition.y, CurrentLength);
        bulge.localRotation = tongue.localRotation;
        bulge.localScale = Vector3.one * thick * bulgeNow;
    }

    void OnDisable() { if (bulge != null) bulge.gameObject.SetActive(false); }

    // 單位圓柱:直徑 1、沿 Z 從 -0.5 到 0.5(跟 Unity 方塊一樣大小和中心),所以縮放和位置的算法都不用改
    static Mesh cylinderCache;
    static Mesh BuildCylinderZ(int seg)
    {
        if (cylinderCache != null && cylinderCache.vertexCount == (seg + 1) * 2 + (seg + 2) * 2) return cylinderCache;
        var v = new System.Collections.Generic.List<Vector3>();
        var n = new System.Collections.Generic.List<Vector3>();
        var uv = new System.Collections.Generic.List<Vector2>();
        var tri = new System.Collections.Generic.List<int>();
        for (int i = 0; i <= seg; i++)
        {
            float a = i * Mathf.PI * 2f / seg;
            var d = new Vector3(Mathf.Cos(a), Mathf.Sin(a), 0f);
            v.Add(d * 0.5f + Vector3.back * 0.5f); n.Add(d); uv.Add(new Vector2((float)i / seg, 0f));
            v.Add(d * 0.5f + Vector3.forward * 0.5f); n.Add(d); uv.Add(new Vector2((float)i / seg, 1f));
        }
        for (int i = 0; i < seg; i++)
        {
            int b = i * 2;
            tri.Add(b); tri.Add(b + 2); tri.Add(b + 1);
            tri.Add(b + 1); tri.Add(b + 2); tri.Add(b + 3);
        }
        for (int cap = 0; cap < 2; cap++)
        {
            float z = cap == 0 ? -0.5f : 0.5f;
            var nz = cap == 0 ? Vector3.back : Vector3.forward;
            int c = v.Count;
            v.Add(new Vector3(0f, 0f, z)); n.Add(nz); uv.Add(new Vector2(0.5f, 0.5f));
            for (int i = 0; i <= seg; i++)
            {
                float a = i * Mathf.PI * 2f / seg;
                v.Add(new Vector3(Mathf.Cos(a) * 0.5f, Mathf.Sin(a) * 0.5f, z)); n.Add(nz);
                uv.Add(new Vector2(0.5f + Mathf.Cos(a) * 0.5f, 0.5f + Mathf.Sin(a) * 0.5f));
            }
            for (int i = 0; i < seg; i++)
            {
                if (cap == 0) { tri.Add(c); tri.Add(c + 2 + i); tri.Add(c + 1 + i); }
                else { tri.Add(c); tri.Add(c + 1 + i); tri.Add(c + 2 + i); }
            }
        }
        var m = new Mesh { name = "TongueCylinder" };
        m.SetVertices(v); m.SetNormals(n); m.SetUVs(0, uv); m.SetTriangles(tri, 0);
        m.RecalculateBounds();
        cylinderCache = m;
        return m;
    }
}
