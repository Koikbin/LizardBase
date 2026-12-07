using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEngine;

// 噴射螞蟻(瀑布版):
// - 真的在吹(BlowSource.IsRawBlowing)而且 Power01 >= minPower 時,每秒 emitRate 隻螞蟻從舌尖噴出。
//   容許中斷期間(IsBlowing 但沒有 IsRawBlowing)不噴。
// - 每隻噴出的那一刻讀 Power01 算初速:射程 = Lerp(minRange, maxRange, Power01),初速 = sqrt(射程 × 重力)。
//   minRange / maxRange 是「45 度、平地」的理論射程,實際射程還要看仰角和發射高度。
// - 方向 = 視線水平方向,仰角 = 視線俯仰 + extraElevationDeg(夾在 min~max),再加 spreadAngle 圓錐內的隨機散布。
// - 舌頭長度 = 平滑後的 Power01 × tongueMaxLength;沒在吹時快速縮回。
// - 記錄:每次「連續吹」(IsBlowing 從 true 到 false)寫一行摘要到 launch_bursts.txt,
//   要等這次噴出的每一隻都有結果(命中 / 落地 / 超時 / 回收)才寫。logEachAnt 打開才逐隻寫 launch_ants.txt。
// - 彈藥無限。
public class AntLauncher : MonoBehaviour
{
    public BlowSource source;
    public AntSwarm swarm;
    [Tooltip("視線(頭)。瞄準用它的 forward")]
    public Transform aimHead;
    [Tooltip("舌頭方塊(Mouth 底下,朝 +Z 伸出的單位立方體)")]
    public Transform tongue;
    [Tooltip("舌尖(Mouth 底下),螞蟻從這裡噴出")]
    public Transform tip;

    [Header("舌頭擁有者(場景 1)")]
    [Tooltip("打勾 = 直接改 Tongue / Tip(AntLaunch 測試場景)。不勾 = 不碰舌頭,改呼叫 Tongue Owner 的 SetOverride(舌頭只有一個擁有者)")]
    public bool driveTongue = true;
    [Tooltip("Drive Tongue 不勾時:吃東西的舌頭(TongueTrigger)。噴模式時接手它的長度,離開噴模式就交還")]
    public TongueTrigger tongueOwner;
    [Tooltip("吃/噴切換。留空 = 一直是噴模式(測試場景)")]
    public AntShootMode mode;

    [Header("噴出")]
    [Tooltip("每秒噴出幾隻")]
    public float emitRate = 15f;
    [Tooltip("散布圓錐的半角(度)")]
    public float spreadAngle = 6f;
    [Tooltip("Power01 低於這個值不噴")]
    public float minPower = 0.05f;

    [Header("舌頭(Mouth 的本地單位,FullTest 的 Max Length 是 4)")]
    public float tongueMaxLength = 2f;
    [Tooltip("越大越跟手")]
    public float tongueSmoothing = 12f;
    [Tooltip("舌頭從最長縮回到 0 要幾秒")]
    public float retractSeconds = 0.12f;

    [Header("舌頭長度跟吹龍(深度)")]
    [Tooltip("吹龍深度偵測。指定後,吹的時候深度看得到吹龍就用吹龍長度(Length01),看不到就用力道。只影響舌頭長度,不影響噴不噴")]
    public BlowoutDepthProbe depthProbe;
    public bool tongueFollowsDepth = true;

    [Header("瞄準")]
    public float extraElevationDeg = 15f;
    public float minElevationDeg = -60f;
    public float maxElevationDeg = 75f;

    [Header("彈道(世界單位)")]
    [Tooltip("Power01 = 0 時的理論射程(45 度、平地)")]
    public float minRange = 0.5f;
    [Tooltip("Power01 = 1 時的理論射程(45 度、平地)")]
    public float maxRange = 8f;
    public float gravity = 9.81f;

    [Header("記錄")]
    public bool writeLogFile = true;
    public string burstLogFileName = "launch_bursts.txt";
    [Tooltip("打開才逐隻記錄到 launch_ants.txt")]
    public bool logEachAnt = false;
    public string antLogFileName = "launch_ants.txt";

    public int TotalEmitted { get; private set; }
    public int TotalHits { get; private set; }
    public int TotalVolumeHits { get; private set; }   // 打中天敵(AntHitVolume)
    public int CurrentBurstEmitted => current != null ? current.emitted : 0;
    public string LastBurstText { get; private set; } = "-";
    public float Fps { get; private set; }

    class Burst
    {
        public int id;
        public string wallTime;
        public float startTime, endTime, holdSeconds;
        public bool ended;
        public int emitted, pending, hits, volumeHits, missGround, missTimeout, recycled;
        public int powerSamples, depthSeenSamples;
        public float powerSum, powerMin = float.MaxValue, powerMax = float.MinValue;
        public readonly SortedDictionary<string, int> hitTargets = new SortedDictionary<string, int>();
    }

    readonly Dictionary<int, Burst> openBursts = new Dictionary<int, Burst>();
    Burst current;
    int nextBurstId;
    float emitAccumulator;
    float length;
    float smoothedTongue01;
    float fpsSmoothed;
    DepthStripDetector strip;   // BlowoutDepthProbe 執行時才建立
    float nextStripSearch;

    // 深度此刻看得到吹龍
    public bool DepthHornSeen
    {
        get
        {
            if (depthProbe == null) return false;
            if (strip == null && Time.unscaledTime >= nextStripSearch)
            {
                nextStripSearch = Time.unscaledTime + 1f;
                strip = FindAnyObjectByType<DepthStripDetector>();
            }
            return strip != null && strip.HornFound;
        }
    }

    string BurstLogPath => Path.Combine(Application.persistentDataPath, burstLogFileName);
    string AntLogPath => Path.Combine(Application.persistentDataPath, antLogFileName);

    void OnEnable()
    {
        if (source != null) { source.OnBlowStart += HandleBlowStart; source.OnBlowEnd += HandleBlowEnd; }
        if (swarm != null) swarm.Resolved += HandleResolved;
    }

    void OnDisable()
    {
        if (source != null) { source.OnBlowStart -= HandleBlowStart; source.OnBlowEnd -= HandleBlowEnd; }
        if (swarm != null) swarm.Resolved -= HandleResolved;
        OnDisable_ReleaseTongue();
    }

    void Start()
    {
        if (writeLogFile) Debug.Log("[AntLaunch] 摘要記錄:" + BurstLogPath + (logEachAnt ? ",逐隻記錄:" + AntLogPath : ""));
        if (driveTongue) ApplyTongue();
    }

    bool overriding;   // 目前接手了 tongueOwner 的舌頭

    // 噴模式開始:從舌頭現在的長度接手(不跳);離開噴模式:交還,下次從 0 開始算
    void UpdateTongueOwnership(bool shootMode)
    {
        if (driveTongue || tongueOwner == null) return;
        if (shootMode && !overriding)
        {
            overriding = true;
            length = tongueOwner.CurrentLength;
            smoothedTongue01 = tongueMaxLength > 0f ? Mathf.Clamp01(length / tongueMaxLength) : 0f;
        }
        else if (!shootMode && overriding)
        {
            overriding = false;
            tongueOwner.ReleaseOverride(this);
            length = 0f;
            smoothedTongue01 = 0f;
        }
    }

    void OnDisable_ReleaseTongue()
    {
        if (overriding && tongueOwner != null) tongueOwner.ReleaseOverride(this);
        overriding = false;
    }

    void OnApplicationQuit()
    {
        // 結束時還沒寫的摘要照寫,標成 incomplete
        foreach (var b in new List<Burst>(openBursts.Values)) WriteBurst(b, true);
        openBursts.Clear();
    }

    void Update()
    {
        float dt = Time.unscaledDeltaTime;
        if (dt > 0f) fpsSmoothed = Mathf.Lerp(fpsSmoothed <= 0f ? 1f / dt : fpsSmoothed, 1f / dt, 0.1f);
        Fps = fpsSmoothed;

        bool shootMode = mode == null || mode.ShootMode;
        UpdateTongueOwnership(shootMode);

        bool blowing = source != null && source.IsBlowing;
        bool raw = source != null && source.IsRawBlowing;
        float power = source != null ? source.Power01 : 0f;

        // 舌頭:吹的時候平滑跟著目標長度(深度看得到吹龍 = 吹龍長度,否則 = Power01),沒在吹時快速縮回
        bool hornSeen = DepthHornSeen;
        if (blowing)
        {
            float target01 = (tongueFollowsDepth && hornSeen) ? Mathf.Clamp01(depthProbe.Length01) : power;
            smoothedTongue01 = Mathf.Lerp(smoothedTongue01, target01, 1f - Mathf.Exp(-tongueSmoothing * Time.deltaTime));
            length = smoothedTongue01 * tongueMaxLength;
        }
        else
        {
            smoothedTongue01 = 0f;
            float speed = tongueMaxLength / Mathf.Max(0.01f, retractSeconds);
            length = Mathf.MoveTowards(length, 0f, speed * Time.deltaTime);
            // 接手 TongueTrigger 的舌頭時(場景 1):平滑值跟著目前長度,下一次開始吹時從現在的長度接著長,不會掉到 0 再長(會閃)。
            // 測試場景(driveTongue)維持原本的行為
            if (!driveTongue && tongueMaxLength > 0f) smoothedTongue01 = length / tongueMaxLength;
        }
        if (driveTongue) ApplyTongue();
        else if (overriding) tongueOwner.SetOverride(this, length, false);   // 噴的時候舌頭不黏東西

        // 力道統計:真的在吹的每一幀都取樣
        if (current != null && raw)
        {
            current.powerSamples++;
            current.powerSum += power;
            current.powerMin = Mathf.Min(current.powerMin, power);
            current.powerMax = Mathf.Max(current.powerMax, power);
            if (depthProbe != null && hornSeen) current.depthSeenSamples++;
        }

        // 噴出
        if (current != null && raw && power >= minPower && swarm != null && tip != null && aimHead != null)
        {
            emitAccumulator += emitRate * Time.deltaTime;
            while (emitAccumulator >= 1f)
            {
                emitAccumulator -= 1f;
                EmitOne(power);
            }
        }
        else
        {
            emitAccumulator = 1f;   // 下次一開始噴就先出一隻
        }
    }

    void ApplyTongue()
    {
        if (tongue != null)
        {
            var s = tongue.localScale; s.z = Mathf.Max(0.001f, length); tongue.localScale = s;
            var p = tongue.localPosition; p.z = length * 0.5f; tongue.localPosition = p;
            tongue.gameObject.SetActive(length > 0.001f);
        }
        if (tip != null)
        {
            var tp = tip.localPosition; tp.z = length; tip.localPosition = tp;
        }
    }

    void EmitOne(float power)
    {
        float range = Mathf.Lerp(minRange, maxRange, power);
        float speed = Mathf.Sqrt(Mathf.Max(0f, range) * gravity);

        Vector3 f = aimHead.forward;
        Vector3 flat = new Vector3(f.x, 0f, f.z);
        if (flat.sqrMagnitude < 1e-6f)
        {
            // 正上方或正下方:用頭的 up 當水平方向
            Vector3 u = aimHead.up;
            flat = new Vector3(u.x, 0f, u.z) * (f.y > 0f ? -1f : 1f);
            if (flat.sqrMagnitude < 1e-6f) flat = Vector3.forward;
        }
        float headPitch = Mathf.Atan2(f.y, flat.magnitude) * Mathf.Rad2Deg;
        float elev = Mathf.Clamp(headPitch + extraElevationDeg, minElevationDeg, maxElevationDeg);
        flat.Normalize();
        Vector3 dir = flat * Mathf.Cos(elev * Mathf.Deg2Rad) + Vector3.up * Mathf.Sin(elev * Mathf.Deg2Rad);
        dir = RandomInCone(dir, spreadAngle);

        swarm.Spawn(tip.position, dir * speed, gravity, current.id, power);
        current.emitted++;
        current.pending++;
        TotalEmitted++;
    }

    // 圓錐內均勻分布(依立體角),不是上下、左右各自隨機
    static Vector3 RandomInCone(Vector3 axis, float halfAngleDeg)
    {
        if (halfAngleDeg <= 0f) return axis;
        float cosMax = Mathf.Cos(halfAngleDeg * Mathf.Deg2Rad);
        float cosT = Mathf.Lerp(1f, cosMax, UnityEngine.Random.value);
        float sinT = Mathf.Sqrt(Mathf.Max(0f, 1f - cosT * cosT));
        float phi = UnityEngine.Random.value * 2f * Mathf.PI;
        Vector3 ortho = Vector3.Cross(axis, Mathf.Abs(axis.y) < 0.99f ? Vector3.up : Vector3.right).normalized;
        Vector3 ortho2 = Vector3.Cross(axis, ortho);
        return (axis * cosT + (ortho * Mathf.Cos(phi) + ortho2 * Mathf.Sin(phi)) * sinT).normalized;
    }

    void HandleBlowStart()
    {
        current = new Burst
        {
            id = ++nextBurstId,
            wallTime = DateTime.Now.ToString("yyyy-MM-ddTHH:mm:ss.fff", CultureInfo.InvariantCulture),
            startTime = Time.time,
        };
        openBursts[current.id] = current;
        emitAccumulator = 1f;
    }

    void HandleBlowEnd(float holdSeconds)
    {
        if (current == null) return;
        current.ended = true;
        current.endTime = Time.time;
        current.holdSeconds = holdSeconds;
        Debug.Log($"[AntLaunch] 吹完 #{current.id}:{holdSeconds:F2} 秒,噴出 {current.emitted} 隻,等落地後寫摘要");
        var b = current;
        current = null;
        TryFinish(b);
    }

    void HandleResolved(AntSwarm.Result r)
    {
        if (r.hitTarget != null) TotalHits++;
        if (r.hitVolume != null) TotalVolumeHits++;
        if (logEachAnt && writeLogFile) WriteAnt(r);

        if (!openBursts.TryGetValue(r.burstId, out var b)) return;
        b.pending--;
        switch (r.result)
        {
            case "hit":
                b.hits++;
                string n = r.hitTarget != null ? r.hitTarget.name : "?";
                b.hitTargets[n] = b.hitTargets.TryGetValue(n, out int c) ? c + 1 : 1;
                break;
            case "hit_volume": b.volumeHits++; break;
            case "miss_ground": b.missGround++; break;
            case "miss_timeout": b.missTimeout++; break;
            case "recycled": b.recycled++; break;
        }
        TryFinish(b);
    }

    void TryFinish(Burst b)
    {
        if (!b.ended || b.pending > 0) return;
        openBursts.Remove(b.id);
        WriteBurst(b, false);
    }

    const string BurstHeader = "start_time\tburst\thold_s\tspan_s\temitted\tpower_avg\tpower_min\tpower_max\t" +
                               "hits\theron_hits\tmiss_ground\tmiss_timeout\trecycled\thit_targets\tdepth_seen_ratio\tstatus";

    void WriteBurst(Burst b, bool incomplete)
    {
        float avg = b.powerSamples > 0 ? b.powerSum / b.powerSamples : 0f;
        float min = b.powerSamples > 0 ? b.powerMin : 0f;
        float max = b.powerSamples > 0 ? b.powerMax : 0f;
        float span = (b.ended ? b.endTime : Time.time) - b.startTime;

        var targets = new StringBuilder();
        foreach (var kv in b.hitTargets)
        {
            if (targets.Length > 0) targets.Append(';');
            targets.Append(kv.Key).Append(':').Append(kv.Value);
        }
        string hitText = targets.Length > 0 ? targets.ToString() : "-";

        LastBurstText = $"#{b.id} {b.holdSeconds:F2}s  ants {b.emitted}  hits {b.hits}";
        Debug.Log($"[AntLaunch] 摘要 #{b.id}:吹 {b.holdSeconds:F2} 秒,噴出 {b.emitted} 隻," +
                  $"力道 平均 {avg:F2} / 最小 {min:F2} / 最大 {max:F2},命中 {b.hits}({hitText}),打中天敵 {b.volumeHits}," +
                  $"落地 {b.missGround}、超時 {b.missTimeout}、回收 {b.recycled}" + (incomplete ? "(未完成)" : ""));

        if (!writeLogFile) return;
        string line = string.Join("\t",
            b.wallTime, b.id.ToString(CultureInfo.InvariantCulture),
            F(b.holdSeconds), F(span), b.emitted.ToString(CultureInfo.InvariantCulture),
            F(avg), F(min), F(max),
            b.hits.ToString(CultureInfo.InvariantCulture), b.volumeHits.ToString(CultureInfo.InvariantCulture),
            b.missGround.ToString(CultureInfo.InvariantCulture),
            b.missTimeout.ToString(CultureInfo.InvariantCulture), b.recycled.ToString(CultureInfo.InvariantCulture),
            hitText,
            depthProbe != null && b.powerSamples > 0 ? F((float)b.depthSeenSamples / b.powerSamples) : "-",
            incomplete ? "incomplete" : "complete");
        Append(BurstLogPath, BurstHeader, line);
    }

    const string AntHeader = "time\tburst\tant\tpower01\tresult\thit_target\torigin_x\torigin_y\torigin_z\t" +
                             "land_x\tland_y\tland_z\tnearest_target\tland_dist_to_nearest\tclosest_target\tclosest_approach\tflight_s";

    void WriteAnt(AntSwarm.Result r)
    {
        AntTarget nearest = null;
        float nearestDist = float.MaxValue;
        foreach (var t in AntTarget.All)
        {
            float d = Vector3.Distance(r.landing, t.Center);
            if (d < nearestDist) { nearestDist = d; nearest = t; }
        }
        if (nearest == null) nearestDist = -1f;

        string line = string.Join("\t",
            DateTime.Now.ToString("yyyy-MM-ddTHH:mm:ss.fff", CultureInfo.InvariantCulture),
            r.burstId.ToString(CultureInfo.InvariantCulture), r.serial.ToString(CultureInfo.InvariantCulture),
            F(r.power01), r.result,
            r.hitTarget != null ? r.hitTarget.name : (r.hitVolume != null ? r.hitVolume.name : "-"),
            F(r.origin.x), F(r.origin.y), F(r.origin.z),
            F(r.landing.x), F(r.landing.y), F(r.landing.z),
            nearest != null ? nearest.name : "-", F(nearestDist),
            r.closestTarget != null ? r.closestTarget.name : "-", F(r.closestApproach),
            F(r.flightSeconds));
        Append(AntLogPath, AntHeader, line);
    }

    static void Append(string path, string header, string line)
    {
        try
        {
            // 舊檔的欄位和現在不同(程式改版過):舊檔改名保留,重新開一個
            if (File.Exists(path))
            {
                string first;
                using (var r = new StreamReader(path)) first = r.ReadLine();
                if (first != header)
                {
                    string old = Path.Combine(Path.GetDirectoryName(path),
                        Path.GetFileNameWithoutExtension(path) + "_old_" + DateTime.Now.ToString("yyyyMMdd_HHmmss", CultureInfo.InvariantCulture) + Path.GetExtension(path));
                    File.Move(path, old);
                    Debug.Log("[AntLaunch] 記錄欄位改過,舊檔改名為 " + old);
                }
            }
            if (!File.Exists(path)) File.WriteAllText(path, header + "\n");
            File.AppendAllText(path, line + "\n");
        }
        catch (Exception e)
        {
            Debug.LogError("[AntLaunch] 寫記錄失敗:" + e.Message);
        }
    }

    static string F(float v) => v.ToString("F3", CultureInfo.InvariantCulture);

    // 天敵身上黏了幾隻 / 上限,被迫停住時加 STUNNED。沒有天敵就不顯示
    string HeronLine
    {
        get
        {
            if (AntHitVolume.All.Count == 0) return "";
            var v = AntHitVolume.All[0];
            return $"on heron: {v.StuckCount}/{v.maxStuck}{(v.IsStunned ? "  STUNNED" : "")}\n";
        }
    }

    public string StatusText =>
        $"power: {(source != null ? source.Power01 : 0f):F2}\n" +
        $"emitted: {CurrentBurstEmitted} (total {TotalEmitted})  hits: {TotalHits}  heron: {TotalVolumeHits}\n" +
        $"alive: {(swarm != null ? swarm.AliveCount : 0)}  flying: {(swarm != null ? swarm.FlyingCount : 0)}\n" +
        HeronLine +
        $"ant size: {(swarm != null ? swarm.antLength : 0f):F3} (R stick up/down)\n" +
        (depthProbe != null ? $"horn depth: {(DepthHornSeen ? "SEEN" : "-")}  len {depthProbe.Length01:F2}\n" : "") +
        $"last: {LastBurstText}\n" +
        $"fps: {Fps:F0}";
}
