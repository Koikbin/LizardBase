using UnityEngine;

// 天敵關音效(先用程式產生的簡單聲音頂著;每個欄位放音檔就改用音檔)。
// 2D 播放(不分方向,方向感交給紅暈心跳聲和方向箭頭)。
//   天敵出現   :兩聲往下的警告音
//   準備咬     :往上滑的警告音(放進天敵 HeronThreat.windupClip,從天敵身上播)
//   擋下       :金屬「鏘」(放進天敵 HeronThreat.blockedClip)
//   打中標靶   :短「叮」(一次噴很多隻時,間隔太近的會略過)
//   標靶填滿   :往上三個音
//   扣血       :低沉「咚」+ 雜音
//   過關       :明亮和弦
//   死亡       :往下三個音
//   天敵吃痛   :沙啞往下滑的鳥叫兩聲(2D 播,稍微延遲避開「標靶填滿」;放音檔到 Pain Clip 就用音檔)
public class HeronSfx : MonoBehaviour
{
    [Header("連結(留空 = 自動找)")]
    public HeronLevel level;

    [Header("音檔(留空 = 用程式產生的)")]
    public AudioClip appearClip;
    public AudioClip windupClip;
    public AudioClip blockedClip;
    public AudioClip targetHitClip;
    public AudioClip targetFullClip;
    public AudioClip hpLostClip;
    public AudioClip passClip;
    public AudioClip deadClip;
    [Tooltip("天敵開始吃痛(被打退、啄完甩頭)時的慘叫,從天敵身上播。留空 = 用程式產生的鳥叫")]
    public AudioClip painClip;

    [Header("音量")]
    [Range(0f, 1f)] public float volume = 0.7f;
    [Range(0f, 1f)] public float targetHitVolume = 0.35f;
    [Tooltip("慘叫音量(聲音本身已經壓縮推到接近滿格)")]
    [Range(0f, 1f)] public float painVolume = 1f;
    [Tooltip("吃痛開始後隔幾秒(真實)才叫,避免跟「標靶填滿」的音效疊在一起聽不到")]
    [Min(0f)] public float painDelay = 0.35f;
    [Tooltip("慘叫最短間隔(秒,真實),避免連續吃痛時一直叫")]
    [Min(0f)] public float painMinInterval = 1.5f;
    [Tooltip("打中標靶的「叮」最短間隔(秒)")]
    [Min(0f)] public float targetHitMinInterval = 0.08f;
    [Tooltip("勾選 = 天敵的準備咬/擋下音效欄位是空的時,自動填入這裡的聲音")]
    public bool fillHeronClips = true;

    AudioSource source;
    HeronLevel.Phase lastPhase;
    int lastHits, lastHp;
    float lastHitSound = -10f;
    bool started;
    bool lastPain;
    int lastCounterHits, lastPerfect;
    float lastPainSound = -10f;
    float pendingPainAt = -1f;

    void Awake()
    {
        if (level == null) level = FindFirstObjectByType<HeronLevel>();
        source = gameObject.AddComponent<AudioSource>();
        source.playOnAwake = false;
        source.spatialBlend = 0f;
        source.dopplerLevel = 0f;

        if (appearClip == null) appearClip = Tones("天敵出現", new[] { 523f, 392f }, 0.22f, 0.05f, Wave.Square, 0.5f);
        if (windupClip == null) windupClip = Sweep("準備咬", 300f, 900f, 0.6f);
        if (blockedClip == null) blockedClip = Clang("擋下");
        if (targetHitClip == null) targetHitClip = Tones("打中標靶", new[] { 1568f }, 0.12f, 0f, Wave.Sine, 1f);
        if (targetFullClip == null) targetFullClip = Tones("標靶填滿", new[] { 784f, 988f, 1175f }, 0.12f, 0.02f, Wave.Triangle, 1f);
        if (hpLostClip == null) hpLostClip = Thud("扣血");
        if (passClip == null) passClip = Chord("過關", new[] { 523f, 659f, 784f, 1047f }, 1.2f);
        if (deadClip == null) deadClip = Tones("死亡", new[] { 392f, 330f, 262f }, 0.3f, 0.05f, Wave.Triangle, 1f);
        if (painClip == null) painClip = Squawk("天敵吃痛");

    }

    // 天敵的準備咬/擋下欄位是空的 → 填入這裡的聲音(每幀檢查,天敵晚一點才出現也填得到)
    void FillHeronClips()
    {
        if (!fillHeronClips || level == null || level.heron == null) return;
        var h = level.heron;
        if (h.windupClip == null) h.windupClip = windupClip;
        if (h.blockedClip == null) h.blockedClip = blockedClip;
        if (h.audioSource == null)
        {
            var s = h.gameObject.AddComponent<AudioSource>();
            s.playOnAwake = false;
            h.audioSource = s;
        }
    }

    void Update()
    {
        if (level == null) return;
        FillHeronClips();
        var phase = level.CurrentPhase;
        if (!started) { lastPhase = phase; lastHits = level.Hits; lastHp = level.Hp; started = true; return; }

        if (phase != lastPhase)
        {
            if (lastPhase == HeronLevel.Phase.Idle && phase != HeronLevel.Phase.Idle) Play(appearClip, volume);
            if (phase == HeronLevel.Phase.Passed) Play(passClip, volume);
            if (phase == HeronLevel.Phase.Dead) Play(deadClip, volume);
            // 標靶填滿 → 成功防禦(Hits 已經歸零,改看 LastDefendWasFill)
            if (level.DefendedPhase && !(lastPhase == HeronLevel.Phase.AWindow || lastPhase == HeronLevel.Phase.ARecoil) && level.LastDefendWasFill) Play(targetFullClip, volume);
        }

        int hits = level.Hits;
        if (hits > lastHits && level.TargetActive && Time.unscaledTime - lastHitSound >= targetHitMinInterval)
        {
            Play(targetHitClip, targetHitVolume);
            lastHitSound = Time.unscaledTime;
        }
        int hp = level.Hp;
        if (hp < lastHp && (level.InLevel || phase == HeronLevel.Phase.Dead)) Play(hpLostClip, volume);

        // 反擊:舌頭打中小標靶、完美防禦
        var ct = level.counterTargets;
        int ch = ct != null ? ct.HitSerial : 0;
        if (ch > lastCounterHits) Play(ct != null && ct.HitCount >= ct.Total ? targetFullClip : targetHitClip, ct != null && ct.HitCount >= ct.Total ? volume : Mathf.Max(targetHitVolume, 0.6f));
        lastCounterHits = ch;
        if (level.PerfectSerial > lastPerfect) Play(targetFullClip, volume);
        lastPerfect = level.PerfectSerial;

        // 天敵開始吃痛 → 慘叫(從天敵身上播,有方向感)
        bool pain = level.heron != null && level.heron.PainShaking;
        // 之前從天敵身上的 3D 音源播:天敵在 3.5~4.3 外,音量只剩約 1/4,又跟「標靶填滿」同時,聽不到 → 改 2D、延遲一點
        if (pain && !lastPain && Time.unscaledTime - lastPainSound >= painMinInterval)
        {
            pendingPainAt = Time.unscaledTime + painDelay;
            lastPainSound = Time.unscaledTime;
        }
        if (pendingPainAt >= 0f && Time.unscaledTime >= pendingPainAt)
        {
            pendingPainAt = -1f;
            Play(painClip, painVolume);
            Debug.Log("[HeronSfx] 天敵吃痛慘叫", this);
        }
        lastPain = pain;

        lastPhase = phase;
        lastHits = hits;
        lastHp = hp;
    }

    void Play(AudioClip clip, float vol)
    {
        if (clip != null && source != null) source.PlayOneShot(clip, vol);
    }

    // ---------------- 產生聲音 ----------------
    const int Rate = 44100;
    enum Wave { Sine, Square, Triangle }

    static float Osc(Wave w, float phase)
    {
        float p = phase - Mathf.Floor(phase);
        switch (w)
        {
            case Wave.Square: return p < 0.5f ? 0.6f : -0.6f;
            case Wave.Triangle: return 4f * Mathf.Abs(p - 0.5f) - 1f;
            default: return Mathf.Sin(p * Mathf.PI * 2f);
        }
    }

    static AudioClip Make(string name, float[] data)
    {
        var clip = AudioClip.Create("HeronSfx_" + name, data.Length, 1, Rate, false);
        clip.SetData(data, 0);
        return clip;
    }

    // 一個接一個的音;sustain = 每個音後段保持的比例(1 = 慢慢衰減)
    static AudioClip Tones(string name, float[] freqs, float noteSeconds, float gapSeconds, Wave w, float sustain)
    {
        int note = (int)(noteSeconds * Rate), gap = (int)(gapSeconds * Rate);
        var d = new float[(note + gap) * freqs.Length];
        for (int k = 0; k < freqs.Length; k++)
        {
            int off = k * (note + gap);
            for (int i = 0; i < note; i++)
            {
                float t = i / (float)Rate;
                float u = i / (float)note;
                float env = Mathf.Min(1f, i / (0.005f * Rate)) * Mathf.Pow(1f - u, sustain < 1f ? 0.5f : 1.5f);
                d[off + i] = 0.5f * env * Osc(w, freqs[k] * t);
            }
        }
        return Make(name, d);
    }

    static AudioClip Sweep(string name, float f0, float f1, float seconds)
    {
        int n = (int)(seconds * Rate);
        var d = new float[n];
        float phase = 0f;
        for (int i = 0; i < n; i++)
        {
            float u = i / (float)n;
            float f = Mathf.Lerp(f0, f1, u * u);
            phase += f / Rate;
            float env = Mathf.Min(1f, i / (0.02f * Rate)) * (u < 0.85f ? 1f : (1f - u) / 0.15f);
            // 加一點顫音,比較像警告
            float trem = 0.75f + 0.25f * Mathf.Sin(u * seconds * 18f * Mathf.PI * 2f);
            d[i] = 0.4f * env * trem * (Osc(Wave.Square, phase) * 0.5f + Osc(Wave.Sine, phase) * 0.5f);
        }
        return Make(name, d);
    }

    // 沙啞的鳥叫:鋸齒波從高往下滑 + 顫音 + 雜音,叫兩聲(第二聲短一點、低一點)
    static AudioClip Squawk(string name)
    {
        float[] lens = { 0.42f, 0.3f };
        float[] f0s = { 1500f, 1250f }, f1s = { 650f, 600f };
        float gap = 0.08f;
        int total = (int)((lens[0] + gap + lens[1]) * Rate);
        var d = new float[total];
        var rnd = new System.Random(11);
        int off = 0;
        for (int k = 0; k < 2; k++)
        {
            int n = (int)(lens[k] * Rate);
            float phase = 0f;
            for (int i = 0; i < n && off + i < total; i++)
            {
                float u = i / (float)n, t = i / (float)Rate;
                float f = Mathf.Lerp(f0s[k], f1s[k], Mathf.Sqrt(u)) * (1f + 0.06f * Mathf.Sin(t * 38f * Mathf.PI * 2f));
                phase += f / Rate;
                float p = phase - Mathf.Floor(phase);
                float saw = 2f * p - 1f;
                float harm = Mathf.Sin(phase * 3f * Mathf.PI * 2f) * 0.3f;
                float noise = (float)(rnd.NextDouble() * 2 - 1);
                float env = Mathf.Min(1f, i / (0.01f * Rate)) * Mathf.Pow(1f - u, 0.7f);
                d[off + i] = 0.75f * env * (0.6f * saw + harm + 0.35f * noise);
            }
            off += n + (int)(gap * Rate);
        }
        // 壓縮:tanh 推大聲、再拉到接近滿格(慘叫要比其他音效突出)
        float peak = 0f;
        for (int i = 0; i < d.Length; i++) { d[i] = (float)System.Math.Tanh(d[i] * 3f); peak = Mathf.Max(peak, Mathf.Abs(d[i])); }
        if (peak > 1e-4f) for (int i = 0; i < d.Length; i++) d[i] *= 0.98f / peak;
        return Make(name, d);
    }

    static AudioClip Clang(string name)
    {
        float seconds = 0.5f;
        int n = (int)(seconds * Rate);
        var d = new float[n];
        var rnd = new System.Random(7);
        float[] partials = { 880f, 1320f, 2093f, 2790f };
        for (int i = 0; i < n; i++)
        {
            float t = i / (float)Rate;
            float s = 0f;
            for (int k = 0; k < partials.Length; k++) s += Mathf.Sin(partials[k] * t * Mathf.PI * 2f) * Mathf.Exp(-t * (6f + k * 4f)) / (k + 1);
            float noise = (float)(rnd.NextDouble() * 2 - 1) * Mathf.Exp(-t * 60f);
            d[i] = 0.45f * (s + 0.6f * noise);
        }
        return Make(name, d);
    }

    static AudioClip Thud(string name)
    {
        float seconds = 0.35f;
        int n = (int)(seconds * Rate);
        var d = new float[n];
        var rnd = new System.Random(3);
        float phase = 0f;
        for (int i = 0; i < n; i++)
        {
            float t = i / (float)Rate;
            float f = Mathf.Lerp(140f, 50f, t / seconds);
            phase += f / Rate;
            float body = Mathf.Sin(phase * Mathf.PI * 2f) * Mathf.Exp(-t * 9f);
            float noise = (float)(rnd.NextDouble() * 2 - 1) * Mathf.Exp(-t * 25f);
            d[i] = 0.7f * body + 0.25f * noise;
        }
        return Make(name, d);
    }

    static AudioClip Chord(string name, float[] freqs, float seconds)
    {
        int n = (int)(seconds * Rate);
        var d = new float[n];
        for (int i = 0; i < n; i++)
        {
            float t = i / (float)Rate;
            float s = 0f;
            for (int k = 0; k < freqs.Length; k++)
            {
                float start = k * 0.06f;
                if (t < start) continue;
                float tt = t - start;
                s += Mathf.Sin(freqs[k] * tt * Mathf.PI * 2f) * Mathf.Min(1f, tt / 0.01f) * Mathf.Exp(-tt * 2.5f);
            }
            d[i] = 0.25f * s;
        }
        return Make(name, d);
    }
}
