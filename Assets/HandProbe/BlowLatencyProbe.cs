using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Text;
using UnityEngine;

// 吹氣 → 舌頭 的延遲量測(probe/hand-tracking 分支,只用在 HandTrackingProbe 場景;Measure 打勾才有作用,不改遊戲腳本)。
// 每一口氣記四個時間(都換算成 Time.time,單位秒):
//   1. sample :麥克風樣本第一次超過振幅門檻(每 Block Samples 個樣本算一次 RMS)。
//               時間 = 這一幀的 Time.time − (麥克風目前位置 − 那個樣本的位置)/ 取樣率。
//               只算到樣本進到 Unity 麥克風緩衝為止,之前的硬體 / Android 延遲量不到(用外部影片量)。
//   2. hidb   :BlowMicDetector 的分析第一次 HiDb > ThresholdDb(只在分析的那一幀會變,所以這裡最多晚 0 幀:本腳本排在它之後執行)
//   3. gate   :閘門打開(BlowMicDetector.LastGateOpenTime)
//   4. tongue :TongueTrigger.Extension 第一次 ≥ Tongue Threshold(預設 10%)的那一幀;同一幀亮起閃光方塊(給慢動作影片對時)
// BlowMicDetector 的 AudioClip 是 private,這裡用反射讀(唯讀,不改那支腳本)。
[DefaultExecutionOrder(100)]   // 在 BlowMicDetector、TongueTrigger(預設 0)之後
public class BlowLatencyProbe : MonoBehaviour
{
    [Tooltip("打勾 = 量測(HUD 上可切換)。關掉時什麼都不做")]
    public bool measure = true;
    public BlowMicDetector mic;
    public TongueTrigger tongue;

    [Header("樣本門檻")]
    [Tooltip("每幾個樣本算一次 RMS(48kHz 時 96 = 2 毫秒)")]
    [Min(8)] public int blockSamples = 96;
    [Tooltip("RMS 超過這個值(0~1 滿刻度)= 吹氣開始。太低會被環境音觸發,太高會晚抓到")]
    public float ampThreshold = 0.02f;
    [Tooltip("下一口氣之前要安靜(閘門關、RMS 低於門檻、舌頭縮回)幾秒")]
    public float quietSeconds = 0.5f;
    [Tooltip("樣本超過門檻後幾秒內閘門沒開 = 不是吹氣(說話、碰撞聲),丟掉這一筆")]
    public float giveUpSeconds = 1.5f;

    [Header("舌頭")]
    [Range(0.01f, 1f)] public float tongueThreshold = 0.1f;

    [Header("閃光(慢動作影片對時)")]
    public Renderer flash;
    public float flashSeconds = 0.12f;

    [Header("紀錄")]
    public bool writeCsv = true;
    [Tooltip("HUD 顯示最近幾筆")]
    public int keepRecent = 10;

    public class Result
    {
        public float sample = float.NaN, hidb = float.NaN, gate = float.NaN, tongue = float.NaN;
        public float Ms(float a, float b) => float.IsNaN(a) || float.IsNaN(b) ? float.NaN : (b - a) * 1000f;
    }

    public readonly List<Result> recent = new List<Result>();
    public int Count { get; private set; }
    public string LogPath { get; private set; }

    static readonly FieldInfo ClipField = typeof(BlowMicDetector).GetField("_clip", BindingFlags.Instance | BindingFlags.NonPublic);
    static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    AudioClip clip;
    int cursor = -1;
    float[] buf = new float[0];
    double blockSum;
    int blockCount;
    float lastRms;

    Result cur;
    bool armed;
    float quietSince;
    bool prevBlowing;
    float flashUntil;
    StreamWriter log;
    readonly StringBuilder sb = new StringBuilder(512);

    void Start()
    {
        if (mic == null) mic = FindFirstObjectByType<BlowMicDetector>();
        if (tongue == null) tongue = FindFirstObjectByType<TongueTrigger>();
        if (ClipField == null) Debug.LogError("[BlowLatency] BlowMicDetector 裡找不到 _clip 欄位,量不到樣本時間", this);
        if (flash != null) flash.enabled = false;
        quietSince = Time.time;
    }

    void Update()
    {
        if (flash != null) flash.enabled = Time.time < flashUntil;
        if (!measure || mic == null || tongue == null) return;

        ReadSamples(out float onsetTime);
        float t = Time.time;
        bool blowing = mic.IsBlowing;
        float ext = tongue.Extension;

        // 待命:安靜夠久才開始等下一口氣
        bool quiet = !blowing && lastRms < ampThreshold && ext < 0.02f;
        if (cur == null)
        {
            if (!quiet) quietSince = t;
            else if (t - quietSince >= quietSeconds) armed = true;
        }

        if (cur == null && armed && !float.IsNaN(onsetTime))
        {
            cur = new Result { sample = onsetTime };
            armed = false;
        }
        // 樣本門檻沒抓到(門檻太高)但閘門開了:仍然記後面三段
        if (cur == null && armed && blowing && !prevBlowing)
        {
            cur = new Result();
            armed = false;
        }

        if (cur != null)
        {
            if (float.IsNaN(cur.hidb) && mic.HiDb > mic.ThresholdDb) cur.hidb = t;
            if (float.IsNaN(cur.gate) && blowing) cur.gate = mic.LastGateOpenTime >= 0f ? mic.LastGateOpenTime : t;
            if (!float.IsNaN(cur.gate) && float.IsNaN(cur.tongue) && ext >= tongueThreshold)
            {
                cur.tongue = t;
                flashUntil = t + flashSeconds;
                Finish(cur);
                cur = null;
                quietSince = t;
            }
            else if (float.IsNaN(cur.gate) && !float.IsNaN(cur.sample) && t - cur.sample > giveUpSeconds)
            {
                cur = null;   // 不是吹氣,丟掉
                quietSince = t;
            }
        }
        prevBlowing = blowing;
    }

    // 讀這一幀新進來的麥克風樣本,回傳第一個超過門檻的 block 的時間(沒有 = NaN)
    void ReadSamples(out float onsetTime)
    {
        onsetTime = float.NaN;
        var c = ClipField != null ? ClipField.GetValue(mic) as AudioClip : null;
        if (c != clip) { clip = c; cursor = -1; }
        if (clip == null || !Microphone.IsRecording(null)) return;
        int pos = Microphone.GetPosition(null);
        if (pos < 0) return;
        int total = clip.samples;
        if (cursor < 0) { cursor = pos; return; }
        int count = pos - cursor;
        if (count < 0) count += total;
        if (count <= 0) return;
        int ch = Mathf.Max(1, clip.channels);
        float rate = clip.frequency;

        // 分兩段讀(跨過環狀緩衝結尾時)
        int first = Mathf.Min(count, total - cursor);
        Scan(cursor, first, ch, pos, total, rate, ref onsetTime);
        if (count > first) Scan(0, count - first, ch, pos, total, rate, ref onsetTime);
        cursor = pos;
    }

    void Scan(int start, int n, int ch, int pos, int total, float rate, ref float onsetTime)
    {
        if (buf.Length != n * ch) buf = new float[n * ch];   // GetData 會讀滿整個陣列,長度要剛好
        clip.GetData(buf, start);
        for (int i = 0; i < n; i++)
        {
            float s = buf[i * ch];
            blockSum += s * s;
            blockCount++;
            if (blockCount < blockSamples) continue;
            lastRms = Mathf.Sqrt((float)(blockSum / blockCount));
            blockSum = 0;
            blockCount = 0;
            if (float.IsNaN(onsetTime) && lastRms > ampThreshold)
            {
                int idx = start + i - blockSamples + 1;   // block 開頭的樣本(可能在上一段,繞回緩衝結尾)
                if (idx < 0) idx += total;
                int behind = pos - idx;
                if (behind < 0) behind += total;
                onsetTime = Time.time - behind / rate;
            }
        }
    }

    void Finish(Result r)
    {
        Count++;
        recent.Add(r);
        while (recent.Count > keepRecent) recent.RemoveAt(0);
        Debug.Log($"[BlowLatency] #{Count} 樣本→HiDb {r.Ms(r.sample, r.hidb):F0}ms  HiDb→閘門 {r.Ms(r.hidb, r.gate):F0}ms  " +
                  $"閘門→舌頭{tongueThreshold:P0} {r.Ms(r.gate, r.tongue):F0}ms  合計 {r.Ms(r.sample, r.tongue):F0}ms");
        if (!writeCsv) return;
        if (log == null)
        {
            string dir = Path.Combine(Application.persistentDataPath, "HandProbe");
            Directory.CreateDirectory(dir);
            LogPath = Path.Combine(dir, $"latency_{System.DateTime.Now:yyyyMMdd_HHmmss}.csv");
            log = new StreamWriter(LogPath, false, new UTF8Encoding(false));
            log.WriteLine("index,t_sample,t_hidb,t_gate,t_tongue,ms_sample_to_hidb,ms_hidb_to_gate,ms_gate_to_tongue,ms_total,frame_ms,amp_threshold,tongue_threshold");
        }
        log.WriteLine(string.Join(",", Count.ToString(Inv), F(r.sample, "F4"), F(r.hidb, "F4"), F(r.gate, "F4"), F(r.tongue, "F4"),
            F(r.Ms(r.sample, r.hidb)), F(r.Ms(r.hidb, r.gate)), F(r.Ms(r.gate, r.tongue)), F(r.Ms(r.sample, r.tongue)),
            F(Time.smoothDeltaTime * 1000f), F(ampThreshold, "F3"), F(tongueThreshold, "F2")));
        log.Flush();
    }

    static string F(float v, string fmt = "F1") => float.IsNaN(v) ? "" : v.ToString(fmt, Inv);

    // HUD 用的摘要
    public string Summary
    {
        get
        {
            sb.Clear();
            sb.Append($"<b>吹氣延遲</b> {Count} 筆  RMS {lastRms:F3}/{ampThreshold:F3}{(armed ? " 待命" : cur != null ? " 量測中" : " 等安靜")}\n");
            if (recent.Count == 0) return sb.ToString();
            float a = 0, b = 0, c = 0, d = 0; int na = 0, nb = 0, nc = 0, nd = 0;
            foreach (var r in recent)
            {
                Acc(r.Ms(r.sample, r.hidb), ref a, ref na); Acc(r.Ms(r.hidb, r.gate), ref b, ref nb);
                Acc(r.Ms(r.gate, r.tongue), ref c, ref nc); Acc(r.Ms(r.sample, r.tongue), ref d, ref nd);
            }
            var last = recent[recent.Count - 1];
            sb.Append($"最近 樣本→HiDb {last.Ms(last.sample, last.hidb):F0} →閘門 {last.Ms(last.hidb, last.gate):F0} →舌頭 {last.Ms(last.gate, last.tongue):F0} 合計 <b>{last.Ms(last.sample, last.tongue):F0}</b> ms\n");
            sb.Append($"平均({recent.Count}) {Avg(a, na):F0} / {Avg(b, nb):F0} / {Avg(c, nc):F0} 合計 <b>{Avg(d, nd):F0}</b> ms\n");
            return sb.ToString();
        }
    }

    static void Acc(float v, ref float sum, ref int n) { if (!float.IsNaN(v)) { sum += v; n++; } }
    static float Avg(float sum, int n) => n > 0 ? sum / n : float.NaN;

    void OnDisable() { if (log != null) { log.Dispose(); log = null; } }
}
