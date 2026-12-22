using System;
using System.Collections.Generic;
using UnityEngine;

// AI 引導配音:訂閱場景裡每個 GuideRunner 的 LineChanged,在 VoiceBank 找到語音就用一個 2D AudioSource 播出來。
// 找不到語音的台詞照舊只顯示字幕。每個場景放一個(實驗室、場景1.0 各一個)。
//
// 規則:
//   - 同一個 runner 換下一句(新的一步、換頁、提示、完成句)→ 停掉上一句,播新的一句。
//     玩家提前做完動作 → GuideRunner 換下一句 → 語音立刻被切掉,不會等它講完。
//   - 條件提示結束「回到主台詞」也會發 Main:那一頁不是這一幀剛開始的 → 不重播。
//   - Cleared、runner 被停用、runner 停止 → 停掉。
//   - 不同 runner:優先權大的可以打斷小的;一樣大 = 新的蓋掉舊的;小的打不斷大的(這句就只有字幕)。
//   - 這個 runner 的字幕被隱藏(GuideSubtitle 的 Suppressed,例如天敵關時的主引導)→ 不出聲。
//   - 播放時把 runner.VoiceHoldUntil 設成語音結束的時間:runner 勾了 waitForVoice 的話,自動前進會等語音講完
//     (要先套用 README 裡 GuideRunner 的修改)。
//   - 麥克風保護:播放中和播完後 micGuardTailSeconds 秒內,MicGuardActive = true,
//     BlowMicDetector 不開新的閘門(要先套用 README 裡 BlowMicDetector 的修改)。已經在吹的不受影響。
public class VoiceGuide : MonoBehaviour
{
    [Serializable]
    public class RunnerSlot
    {
        public GuideRunner runner;
        [Tooltip("數字大的可以打斷數字小的;一樣大 = 新的蓋掉舊的")]
        public int priority;
        [Tooltip("這個 runner 的字幕。字幕被隱藏(Suppressed)時不出聲。留空 = 自動找 runner 欄位指向它的 GuideSubtitle")]
        public GuideSubtitle subtitle;
        [NonSerialized] public bool subtitleSearched;
        [Tooltip("這個 runner 的語音播放時,擋住新的吹氣閘門。天敵關要邊聽邊吹,測過喇叭不會誤觸發的話可以關掉")]
        public bool guardMic = true;
    }

    [Tooltip("語音對照表(Assets/Audio/Voice/VoiceBank.asset)")]
    public VoiceBank bank;
    [Tooltip("要配音的 GuideRunner。空的 = 開始時自動加入場景裡全部 GuideRunner(優先權 0)")]
    public List<RunnerSlot> runners = new List<RunnerSlot>();
    [Range(0f, 1f)] public float volume = 1f;

    [Header("哪些台詞要出聲")]
    public bool speakMain = true;
    public bool speakCompleteLine = true;
    [Tooltip("逾時提示、條件提示")]
    public bool speakHints = true;
    [Tooltip("2026-12-22:字幕下方的操作說明(例如「一隻手放在要爬行的高度…」)語音庫有的話,主台詞念完接著念")]
    public bool speakInstructions = true;

    [Header("麥克風保護")]
    public bool micGuard = true;
    [Tooltip("語音播完後再擋幾秒(喇叭餘音)")]
    [Min(0f)] public float micGuardTailSeconds = 0.25f;

    [Header("紀錄")]
    public bool logVoice = true;

    // 目前啟用中的 VoiceGuide(沒有 = null)
    public static VoiceGuide Active { get; private set; }
    // BlowMicDetector 用:現在不要開新的吹氣閘門
    public static bool MicGuardActive => Active != null && Active.micGuard && Time.time < Active.guardUntil;

    public bool IsSpeaking => source != null && current != null;
    public string CurrentId => currentEntry != null ? currentEntry.id : null;

    AudioSource source;
    RunnerSlot current;
    VoiceBank.Entry currentEntry;
    float guardUntil = -1f;
    readonly List<(GuideRunner runner, Action<GuideRunner.LineInfo> handler)> subscriptions = new List<(GuideRunner, Action<GuideRunner.LineInfo>)>();

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics() { Active = null; }

    void Awake()
    {
        source = gameObject.AddComponent<AudioSource>();
        source.playOnAwake = false;
        source.loop = false;
        source.spatialBlend = 0f;   // 2D:3D 在頭盔裡容易聽不清楚(慘叫的經驗)
        source.priority = 0;        // 最高,不會被其他聲音擠掉
        source.dopplerLevel = 0f;

        if (runners.Count == 0)
        {
            foreach (var r in FindObjectsByType<GuideRunner>(FindObjectsInactive.Include, FindObjectsSortMode.None))
                runners.Add(new RunnerSlot { runner = r });
        }
        if (bank == null) Debug.LogWarning("[Voice] 沒有指定 VoiceBank,不會有語音。", this);
    }

    void OnEnable()
    {
        Active = this;
        foreach (var s in runners)
        {
            if (s == null || s.runner == null) continue;
            var slot = s;
            Action<GuideRunner.LineInfo> h = info => OnLine(slot, info);
            s.runner.LineChanged += h;
            subscriptions.Add((s.runner, h));
        }
    }

    void OnDisable()
    {
        foreach (var (r, h) in subscriptions) if (r != null) r.LineChanged -= h;
        subscriptions.Clear();
        Stop("VoiceGuide 停用");
        if (Active == this) Active = null;
    }

    void Update()
    {
        if (current == null) return;
        var r = current.runner;
        if (r == null || !r.isActiveAndEnabled || !r.IsRunning) { Stop("引導停止或被停用"); return; }
        if (IsSubtitleHidden(current)) { Stop("字幕被隱藏"); return; }
        // 暫停時 AudioListener.pause,isPlaying 可能變 false,不要當成講完
        if (!AudioListener.pause && !source.isPlaying) Finish();
    }

    // ---------- 收到一句台詞 ----------

    void OnLine(RunnerSlot slot, GuideRunner.LineInfo info)
    {
        var r = slot.runner;
        switch (info.kind)
        {
            case GuideRunner.LineKind.Cleared:
                if (current == slot) Stop("字幕清除");
                return;
            case GuideRunner.LineKind.Main:
                // 條件提示結束回主台詞:這一頁不是這一幀剛開始的 → 不重播
                // (StartStep / NextPage / JumpTo 都是 SetPage 之後同一幀就 Emit)
                if (r.PageStartTime != Time.time) return;
                if (!speakMain) { if (current == slot) Stop("不播主台詞"); return; }
                // 操作說明:等主台詞講完再念(SpeakText 會等)。只念語音庫有的,沒有就不出聲
                if (speakInstructions && bank != null && !string.IsNullOrWhiteSpace(r.InstructionText) && !IsSubtitleHidden(slot))
                {
                    var ins = bank.Find(r.InstructionText);
                    if (ins != null && ins.clip != null) { pendingInstruction = r.InstructionText; pendingInstructionRunner = r; }
                }
                break;
            case GuideRunner.LineKind.CompleteLine:
                if (!speakCompleteLine) { if (current == slot) Stop("不播完成句"); return; }
                break;
            default: // Hint、ConditionalHint
                if (!speakHints) return;
                break;
        }

        if (bank == null) return;

        // 同一個 runner 換了一句 → 上一句一定不要了
        if (current == slot) Stop("換下一句");

        if (string.IsNullOrWhiteSpace(info.text)) { FlushInstruction(); return; }   // 看不見的等待步(只有操作說明時照念說明)
        if (IsSubtitleHidden(slot)) return;

        var e = bank.Find(info.text);
        if (e == null || e.clip == null)
        {
            if (logVoice) Debug.Log($"[Voice] 沒有語音:{OneLine(info.text)}");
            FlushInstruction();
            return;
        }

        if (current != null && current.priority > slot.priority)
        {
            if (logVoice) Debug.Log($"[Voice] {current.runner.name} 正在說話(優先權較高),{r.name} 這句只顯示字幕:{e.id}");
            return;
        }

        Play(slot, e);
        FlushInstruction();
    }

    string pendingInstruction;

    // 主台詞開始播之後才排操作說明(SpeakText 會等主台詞講完)。主台詞沒有語音時也照念
    void FlushInstruction()
    {
        if (string.IsNullOrEmpty(pendingInstruction)) return;
        string t = pendingInstruction;
        pendingInstruction = null;
        var r = pendingInstructionRunner;
        pendingInstructionRunner = null;
        // 等主台詞講完時,如果已經換步驟(例如玩家已經校準完)就不念了
        SpeakText(t, "操作說明", 20f, () => r == null || VoiceBank.Normalize(r.InstructionText) == VoiceBank.Normalize(t));
    }

    GuideRunner pendingInstructionRunner;

    // ---------- 一次只有一個語音 ----------
    // 2026-12-22:主台詞、補充說明(extraSource)、說明面板(InfoPanel)各用自己的 AudioSource,以前會疊在一起。
    // 每個語音開始前呼叫 Claim:停掉其他正在播的語音。

    static AudioSource voiceOwner;

    public static void Claim(AudioSource src, string why)
    {
        if (voiceOwner != null && voiceOwner != src && voiceOwner.isPlaying)
        {
            voiceOwner.Stop();
            if (Active != null && Active.logVoice) Debug.Log($"[Voice] 停掉上一段語音({why})");
            if (Active != null && Active.source == voiceOwner) Active.Stop(why);
        }
        voiceOwner = src;
    }

    /// 有沒有任何語音正在播(except 自己不算)
    public static bool AnyVoicePlaying(AudioSource except = null)
    {
        if (voiceOwner != null && voiceOwner != except && voiceOwner.isPlaying) return true;
        return Active != null && Active.IsSpeaking && Active.source != except;
    }

    void Play(RunnerSlot slot, VoiceBank.Entry e)
    {
        if (current != null) Stop("被別的引導蓋掉");

        Claim(source, "主台詞 " + e.id);
        source.Stop();
        source.clip = e.clip;
        source.volume = volume;
        source.Play();
        current = slot;
        currentEntry = e;

        float end = Time.time + e.clip.length;
        slot.runner.VoiceHoldUntil = end;
        if (slot.guardMic) guardUntil = Mathf.Max(guardUntil, end + micGuardTailSeconds);

        if (e.seconds > 0f && e.clip.length > e.seconds + 0.05f && logVoice)
            Debug.LogWarning($"[Voice] {e.id} 語音 {e.clip.length:F1} 秒,比顯示時間 {e.seconds:F1} 秒長,可能被切掉");
        if (logVoice) Debug.Log($"[Voice] 播放 {e.id}({e.clip.length:F1} 秒,{slot.runner.name})");
        BlowMicDetector.Active?.LogEvent("voice_start_" + e.id);
    }

    // 自然講完
    void Finish()
    {
        if (current == null) return;
        if (current.runner != null) current.runner.VoiceHoldUntil = -1f;
        BlowMicDetector.Active?.LogEvent("voice_end_" + (currentEntry != null ? currentEntry.id : ""));
        current = null;
        currentEntry = null;
    }

    // ---------- 不是引導台詞的文字(例如字幕下面的補充說明「校準地面」提醒):直接念 ----------

    AudioSource extraSource;

    /// 念一句語音庫裡有的文字(不經過 GuideRunner)。引導正在說話就等它講完(最多 maxWait 秒)。沒有語音回傳 false
    public bool SpeakText(string text, string why, float maxWait = 8f, System.Func<bool> stillWanted = null)
    {
        if (bank == null || string.IsNullOrWhiteSpace(text)) return false;
        var e = bank.Find(text);
        if (e == null || e.clip == null)
        {
            if (logVoice) Debug.Log($"[Voice] 沒有語音(補充說明):{OneLine(text)}");
            return false;
        }
        StartCoroutine(SpeakTextRoutine(e, why, Time.time + maxWait, stillWanted));
        return true;
    }

    System.Collections.IEnumerator SpeakTextRoutine(VoiceBank.Entry e, string why, float giveUpAt, System.Func<bool> stillWanted)
    {
        while (AnyVoicePlaying() && Time.time < giveUpAt) yield return null;
        if (stillWanted != null && !stillWanted())
        {
            if (logVoice) Debug.Log($"[Voice] 不念 {e.id}({why}:已經換下一步)");
            yield break;
        }
        if (extraSource == null)
        {
            extraSource = gameObject.AddComponent<AudioSource>();
            extraSource.playOnAwake = false;
            extraSource.spatialBlend = 0f;
            extraSource.priority = 0;
            extraSource.dopplerLevel = 0f;
        }
        if (IsSpeaking) Stop("補充說明要念了");
        Claim(extraSource, why + " " + e.id);
        extraSource.Stop();
        extraSource.clip = e.clip;
        extraSource.volume = volume;
        extraSource.Play();
        guardUntil = Mathf.Max(guardUntil, Time.time + e.clip.length + micGuardTailSeconds);
        if (logVoice) Debug.Log($"[Voice] 播放 {e.id}({e.clip.length:F1} 秒,{why})");
    }

    // 被切掉
    public void Stop(string why)
    {
        if (current == null) return;
        if (source != null) source.Stop();
        if (current.runner != null) current.runner.VoiceHoldUntil = -1f;
        if (current.guardMic) guardUntil = Mathf.Min(guardUntil, Time.time + micGuardTailSeconds);
        if (logVoice) Debug.Log($"[Voice] 停止 {CurrentId}({why})");
        BlowMicDetector.Active?.LogEvent("voice_stop_" + CurrentId);
        current = null;
        currentEntry = null;
    }

    // ---------- 字幕是否被隱藏 ----------
    // 天敵關會 GuideSubtitle.SetSuppressed(true) 藏起主引導的字幕,但主 GuideRunner 照常前進。字幕藏著就不出聲。

    bool IsSubtitleHidden(RunnerSlot s)
    {
        if (s.subtitle == null && !s.subtitleSearched)
        {
            s.subtitleSearched = true;
            foreach (var sub in FindObjectsByType<GuideSubtitle>(FindObjectsInactive.Include, FindObjectsSortMode.None))
                if (sub.runner == s.runner) { s.subtitle = sub; break; }
            if (s.subtitle == null) s.subtitle = s.runner.GetComponent<GuideSubtitle>();
            if (s.subtitle == null && logVoice)
                Debug.LogWarning($"[Voice] {s.runner.name} 找不到對應的 GuideSubtitle,字幕被隱藏時語音不會跟著靜音。", this);
        }
        return s.subtitle != null && s.subtitle.Suppressed;
    }

    static string OneLine(string s) => s == null ? "" : s.Replace("\n", " / ");
}
