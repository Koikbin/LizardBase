using System;
using System.IO;
using System.Text;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
#if UNITY_ANDROID
using UnityEngine.Android;
#endif

// 麥克風吹龍偵測：吹龍的聲音集中在 12–17 kHz（峰值約 14 kHz），說話在 4 kHz 以下。
// 每約 50 ms 對最近 2048 個取樣做 FFT（Hann 窗），算 hiDb（12–17 kHz）與 loDb（100–4000 Hz），
// hiDb 夠高、而且比 loDb 高，持續 onsetSeconds 才開閘門；不成立後再等 releaseSeconds 才關。
// 門檻只在一支吹龍、安靜房間調過，噪音環境沒驗證，全部可在 Inspector 調。
//
// 頭盔內（都要先按住修飾鍵，預設左手食指扳機）：Y = HUD 開/關，X = 循環切換 absThresholdDb，
// 左手握把 = 循環切換舌頭的 LengthSource。按住修飾鍵時，ExpansionInput 的 X 校準、LizardLocomotion 的 Y 視角重設與左握把抓地會跳過。
// 卡住保護：閘門連續開超過 maxOpenSeconds 就強制關（底噪不動），安靜 rearmQuietSeconds 後才能再開。
// 紀錄：persistentDataPath/BlowLogs/blowlog_日期_時間.csv（每 0.05 秒一行）
//       與 blowevents_日期_時間.csv（每次閘門開→關一行：開的時間、深度第一次看到長條的時間、差多少）。
// 掛在任一物件上（建議 TonguePivot，和 TongueTrigger 同物件）。tongue / depthProbe 留空會自己找。
public class BlowMicDetector : MonoBehaviour
{
    [Header("麥克風")]
    public int requestedSampleRate = 48000;

    [Header("頻帶（Hz）")]
    public float hiBandMin = 12000f;
    public float hiBandMax = 17000f;
    public float loBandMin = 100f;
    public float loBandMax = 4000f;

    [Header("判斷「有在吹」")]
    [Tooltip("hiDb 至少要超過這個絕對門檻（dBFS）")]
    public float absThresholdDb = -55f;   // 2026-11-21 實測：吹龍的 hiDb 多在 -40 ~ -55，-45 會漏掉一半
    [Tooltip("hiDb 至少要比底噪高這麼多（dB）")]
    public float marginDb = 15f;
    [Tooltip("hiDb - loDb 要大於這個（dB）。用來擋說話")]
    // 2026-11-30：8 → 0。尖銳度已經擋掉吹氣和「ㄈ」，hi-lo 8 反而擋到低音較大的吹龍（嘴沒含緊漏氣時 hi-lo 只有 0~9）。
    // 三次錄音模擬：吹龍覆蓋率 75% → 82%，誤開沒有增加；降到 -5 開始多出誤開
    public float ratioDb = 0f;
    [Tooltip("尖銳度：8~20 kHz 裡最強那一點比中位數強幾 dB。吹龍是純音（很尖），吹氣、發「f」的音是嘶聲（不尖）。" +
             "最近 tonalWindowSeconds 內只要有一次超過這個值就算通過。0 = 不檢查。" +
             "2026-11-21 實測：吹龍多在 27~41，用力吹氣 17~24。" +
             "2026-12-16：28 → 25。12-16 頭盔四支吹龍較不尖，28 時 101 口只抓到 74 口；模擬 25（配合維持 18）抓到 88 口，11-30 吹氣/ㄈ/說話 24 段誤開 0 → 2")]
    public float tonalThresholdDb = 25f;
    [Tooltip("閘門已經開著時，尖銳度只要超過這個值就不關（開門難、維持容易，同 holdMarginDb）。吹到一半變不尖時舌頭不會一伸一縮。" +
             "大於 tonalThresholdDb 時以 tonalThresholdDb 為準。0 = 開著時不檢查尖銳度。2026-12-16 定為 18")]
    public float tonalHoldThresholdDb = 18f;
    [Tooltip("尖銳度看最近幾秒內的最大值（吹的開頭、結尾偶爾不夠尖，不要因此重新計時）")]
    public float tonalWindowSeconds = 0.15f;
    [Tooltip("條件連續成立超過幾秒才開閘門。分析每 0.05 秒一格，0.04 = 1 格就開、0.09 = 2 格。2026-12-21 舌頭反應太慢 0.1→0.09；" +
             "2026-12-22 快速吹一下抓不到 0.09→0.04（兩份紀錄模擬：短的一口 7/11→10/11，不尖的聲音誤開 0/13 不變）")]
    public float onsetSeconds = 0.04f;
    [Tooltip("勾選 = 配音播放中不開新的閘門。2026-12-22 改成不勾：配音檔都是 24 kHz（最高只到 12 kHz），碰不到偵測用的 12~17 kHz，" +
             "擋住反而讓玩家在配音講話時吹不出舌頭（12-22 紀錄：講話中吹了好幾口都被擋掉）")]
    public bool blockWhileVoice = false;
    [Tooltip("條件不成立後再等幾秒才關閘門（吹龍停吹後要時間彈回去）。2026-12-21 舌頭太晚收回 0.3→0.2")]
    public float releaseSeconds = 0.2f;
    [Tooltip("閘門已經開著時，hiDb 只要高於「門檻 − 這個值」就不關（開門難、維持容易）。尖銳度另有 tonalHoldThresholdDb，hi-lo 條件不變。" +
             "2026-11-21 實測：輕輕長吹時吹龍聲在 -54 ~ -62 徘徊，門檻 -55 會一直斷掉；10 dB 時兩口長吹都整口連續，吹氣誤開沒增加")]
    public float holdMarginDb = 10f;
    [Tooltip("卡住保護：閘門連續開超過幾秒就強制關閉，之後要先安靜一下才能再開（底噪不動）。0 = 不限制（注意：正常連續吹超過這個時間也會被切斷）")]
    public float maxOpenSeconds = 10f;   // 2026-11-21 實測有一口氣連續吹 4.6 秒，5 秒太短
    [Tooltip("卡住保護後，hiDb 要連續低於門檻幾秒才能再開閘門")]
    public float rearmQuietSeconds = 0.5f;
    [Tooltip("修飾鍵 + X 循環切換的 absThresholdDb 預設值")]
    public float[] absThresholdPresets = { -35f, -40f, -45f, -50f, -55f };

    [Header("底噪")]
    [Tooltip("取最近幾秒的 hiDb 來算底噪（只在閘門關閉時更新）")]
    public float noiseWindowSeconds = 5f;
    [Tooltip("底噪取最近 hiDb 由小排到大的第幾 %（0.5 = 中位數）。2026-11-21 實測：用中位數時，連續吹氣（閘門有擋掉）會把底噪從 -108 拉到 -52，門檻變 -37；改用 0.2 只看比較安靜的時候，一陣一陣的聲音就不會算進去，一直存在的背景聲照樣量得到")]
    [Range(0f, 1f)] public float noiseFloorPercentile = 0.2f;
    [Tooltip("底噪往目標值靠近的時間常數（秒），越大越慢")]
    public float noiseFloorSmoothSeconds = 1f;

    [Header("BlowLevel01")]
    [Tooltip("hiDb 從「維持門檻」到「維持門檻 + 這個值」對應到 0 → 1（預設 -65 ~ -35）")]
    public float levelRangeDb = 30f;
    [Tooltip("BlowLevel 變大時的平滑時間常數（秒）")]
    public float levelAttackSeconds = 0.05f;
    [Tooltip("BlowLevel 變小時的平滑時間常數（秒）")]
    public float levelReleaseSeconds = 0.25f;

    [Header("連動（留空自動找）")]
    public TongueTrigger tongue;
    public BlowoutDepthProbe depthProbe;

    [Header("HUD")]
    [Tooltip("中文字型。留空 = HUD 用英文。在編輯器裡會自動填 Assets/Fonts/NotoSansTC SDF.asset")]
    public TMP_FontAsset font;
    public bool showHud = true;
    [Tooltip("HUD 在眼睛前方幾公尺")]
    public float hudDistance = 1.2f;
    [Tooltip("HUD 比視線中心低幾公尺")]
    public float hudDrop = 0.3f;
    public bool enableControllerKeys = true;
    [Tooltip("偵錯按鍵（X 門檻、Y HUD、左握把 舌頭來源）要先按住這個鍵才有效。預設 = 左手食指扳機（FullTest 裡沒有其他程式用它）")]
    public OVRInput.Button modifierButton = OVRInput.Button.PrimaryIndexTrigger;
    public OVRInput.Controller modifierController = OVRInput.Controller.LTouch;

    [Header("紀錄")]
    public bool writeLog = true;
    public float logInterval = 0.05f;
    public float flushInterval = 2f;
    [Tooltip("把整段麥克風聲音存成 blowaudio_日期_時間.wav（單聲道 16-bit），之後可以離線換門檻重算。blowlog 的 wavSample 欄 = 那一刻錄到第幾個取樣")]
    public bool saveWav = true;
    [Tooltip("測試標記：按住右手 B = BLOW（正在吹）、按住右手 A = TILT（含著吹龍不吹），寫進 blowlog 的 mark 欄。只讀按鍵不攔截；注意 FullTest 裡 B = 地面校準、A = 遊戲結束後重新開始")]
    public bool logMarkers = true;

    [Header("Editor 測試（Link）")]
    [Tooltip("只在 Unity Editor 有效：按住空白鍵 = 在吹（IsBlowing、BlowLevel01 跟著變）。用 Link 測舌頭黏住、雙手往後拉時用；打包到頭盔不會有作用")]
    public bool editorSpaceKeyBlow = true;
    [Tooltip("只在 Unity Editor 有效：鍵盤測試標記，按住 B = BLOW（正在吹）、按住 T = TILT（含著吹龍不吹），寫進 blowlog 的 mark 欄（要先點一下 Game 視窗）。" +
             "分析：python Tools/analyze_blowlog.py")]
    public bool editorKeyMarkers = true;

    // ───── 輸出 ─────
    // 麥克風閘門本身（不含 Editor 空白鍵模擬）
    public bool GateOpen { get; private set; }
    float _micLevel01;
    float _keyLevel01;
    bool _keyHeld, _keyLogged;
    // 對外：麥克風閘門，或 Editor 裡按住空白鍵
    public bool IsBlowing => GateOpen || _keyHeld;
    public float BlowLevel01 => Mathf.Max(_micLevel01, _keyLevel01);
    public float HiDb { get; private set; } = -120f;
    public float LoDb { get; private set; } = -120f;
    // 這次分析的尖銳度，以及最近 tonalWindowSeconds 內的最大值（判斷用的是後者）
    public float TonalDb { get; private set; }
    public float TonalRecentMaxDb { get; private set; }
    public float ThresholdDb { get; private set; }
    // 閘門開著時用的較低門檻（ThresholdDb − holdMarginDb），BlowLevel 也從這裡開始算
    public float HoldThresholdDb => ThresholdDb - Mathf.Max(0f, holdMarginDb);
    // 閘門開著時用的尖銳度門檻（不會比開門門檻高）
    public float TonalHoldDb => Mathf.Min(tonalHoldThresholdDb, tonalThresholdDb);
    public float NoiseFloorDb { get; private set; } = -120f;
    public bool MicRunning => _clip != null && Microphone.IsRecording(null);
    public int SampleRate => _sampleRate;
    public float LastGateOpenTime { get; private set; } = -1f;
    public float LastDepthFirstStripTime { get; private set; } = -1f;
    // 卡住保護後的「重新待命」：hiDb 連續低於門檻 rearmQuietSeconds 之前，閘門不能開
    public bool Rearming { get; private set; }
    // 修飾鍵（預設左手食指扳機）是否按住。ExpansionInput / LizardLocomotion 用它跳過 X / Y / 左握把的遊戲功能。
    // 場景裡沒有啟用中的 BlowMicDetector 時一律 false。
    // 每次讀取都直接查按鍵（不是存上一幀的值），所以不受各腳本 Update 先後順序影響。
    public static bool ModifierHeld =>
        s_active != null && s_active.enableControllerKeys && OVRInput.Get(s_active.modifierButton, s_active.modifierController);
    static BlowMicDetector s_active;

    // 目前啟用中的偵測器（沒有就是 null），給 DepthSnapshot 這類工具用
    public static BlowMicDetector Active => s_active;
    // blowlog 的 t 欄（從開紀錄起算的秒數），其他紀錄可以用它對齊
    public float LogTime => Time.time - _logStart;
    // 讓其他工具在 blowlog 的 event 欄記一筆（例如拍照編號）
    public void LogEvent(string e)
    {
        if (!string.IsNullOrEmpty(e)) AddEvent(e.Replace(',', ' '));
    }

    void OnEnable() { s_active = this; }
    void OnDisable() { if (s_active == this) s_active = null; }

    // 編輯器關掉 Domain Reload 時，上一次 Play 留下的 static 要清掉
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics() { s_active = null; }

    // ───── FFT ─────
    const int N = 2048;
    const float HopSeconds = 0.05f;
    readonly float[] _window = new float[N];
    readonly float[] _re = new float[N];
    readonly float[] _im = new float[N];
    readonly float[] _history = new float[N];   // 最近 N 個取樣（環狀）
    int _historyPos;
    float _powerRef;                             // 滿刻度正弦波在單側頻譜的能量和
    float[] _readBuf = new float[128];
    int _chunk = 128;

    AudioClip _clip;
    int _sampleRate;
    int _channels = 1;
    int _lastMicPos;
    int _pendingSamples;
    int _hopSamples;
    bool _permissionAsked;
    float _nextMicRetry;
    string _micError;

    // 閘門
    // 尖銳度
    float[] _tonalBins;
    readonly float[] _tonalHist = new float[20];
    int _tonalHead, _tonalCount;

    float _condTime;
    float _releaseTime;
    float _openTime;
    float _quietTime;
    float _stuckShownUntil = -1f;
    string _closeReason = "normal";
    bool _voiceBlockLogged;

    // 底噪
    float[] _noiseHist;
    float[] _noiseSort;
    int _noiseCount, _noiseHead;
    bool _noiseInit;

    // 深度
    DepthStripDetector _strip;
    float _nextStripSearch;
    bool _prevStrip;
    float _stripRiseTime = -1f;
    float _gateOpenAt = -1f;
    float _depthFirstInGate = -1f;

    // 紀錄
    StreamWriter _log, _events;
    float _nextLogAt, _nextFlushAt, _logStart;
    string _pendingEvent;
    string _logDir, _stamp;

    // 原始錄音
    FileStream _wav;
    byte[] _wavBytes = new byte[256];
    readonly byte[] _wavHeader = new byte[44];
    long _wavSamples;
    int _wavRate;
    int _wavIndex;
    float _lastReadTime = -1f;
    readonly StringBuilder _sb = new StringBuilder(256);

    // HUD
    GameObject _hudRoot;
    Image _hudBg, _barFill;
    TextMeshProUGUI _hudText;
    bool _zh;
    static readonly Color GateOn = new Color(0.10f, 0.55f, 0.20f, 0.88f);
    static readonly Color GateOff = new Color(0.25f, 0.25f, 0.25f, 0.88f);

    void Start()
    {
#if UNITY_EDITOR
        if (font == null) font = UnityEditor.AssetDatabase.LoadAssetAtPath<TMP_FontAsset>(FontPath);
#endif
        _zh = font != null;
        if (tongue == null) tongue = FindAnyObjectByType<TongueTrigger>();
        if (depthProbe == null) depthProbe = FindAnyObjectByType<BlowoutDepthProbe>();

        for (int i = 0; i < N; i++)
            _window[i] = 0.5f * (1f - Mathf.Cos(2f * Mathf.PI * i / (N - 1)));
        double sumW2 = 0;
        for (int i = 0; i < N; i++) sumW2 += _window[i] * _window[i];
        // Parseval：振幅 1 的正弦波，單側頻譜 |X|² 總和 ≈ N · (0.5 · Σw²) / 2
        _powerRef = (float)(N * sumW2 / 4.0);

        int histLen = Mathf.Max(5, Mathf.RoundToInt(noiseWindowSeconds / HopSeconds));
        _noiseHist = new float[histLen];
        _noiseSort = new float[histLen];

        ThresholdDb = absThresholdDb;
        if (writeLog) OpenLogs();
        BuildHud();
    }

    // ───────────── 麥克風 ─────────────

    bool HasPermission()
    {
#if UNITY_ANDROID && !UNITY_EDITOR
        return Permission.HasUserAuthorizedPermission(Permission.Microphone);
#else
        return true;
#endif
    }

    void EnsureMic()
    {
        if (MicRunning) return;
        if (Time.unscaledTime < _nextMicRetry) return;
        _nextMicRetry = Time.unscaledTime + 2f;

        if (!HasPermission())
        {
#if UNITY_ANDROID && !UNITY_EDITOR
            // 和相機權限同時要時，系統可能吃掉其中一個對話框，所以沒拿到就每 2 秒再要一次（拒絕後系統不會再跳）
            Permission.RequestUserPermission(Permission.Microphone);
#endif
            _permissionAsked = true;
            _micError = _zh ? "沒有麥克風權限" : "No microphone permission";
            return;
        }
        if (Microphone.devices.Length == 0)
        {
            _micError = _zh ? "找不到麥克風" : "No microphone device";
            return;
        }

        _clip = Microphone.Start(null, true, 1, requestedSampleRate);
        if (_clip == null)
        {
            _micError = _zh ? "麥克風開不起來" : "Microphone.Start failed";
            return;
        }
        _sampleRate = _clip.frequency;
        _channels = Mathf.Max(1, _clip.channels);
        _hopSamples = Mathf.Max(1, Mathf.RoundToInt(_sampleRate * HopSeconds));
        _lastMicPos = 0;
        _pendingSamples = 0;
        // 找能整除 clip 長度的 chunk（48000 → 128）
        _chunk = 128;
        while (_chunk > 1 && _clip.samples % _chunk != 0) _chunk >>= 1;
        _readBuf = new float[_chunk * _channels];
        _micError = null;
        if (_sampleRate < 2f * hiBandMax)
            _micError = (_zh ? "取樣率太低：" : "Sample rate too low: ") + _sampleRate;
        Debug.Log($"[BlowMic] mic started rate={_sampleRate} ch={_channels} permissionAsked={_permissionAsked}");
        _lastReadTime = Time.unscaledTime;
        OpenWav();
    }

    // 從上次位置讀到現在的位置（環狀），放進 _history
    void ReadNewSamples()
    {
        int pos = Microphone.GetPosition(null);
        if (pos < 0) return;
        // 麥克風緩衝只有 1 秒：兩次讀取隔太久（載入、卡頓），中間的聲音會被蓋掉，wav 會少一段
        float now = Time.unscaledTime;
        if (_lastReadTime >= 0f && now - _lastReadTime > 0.9f)
            AddEvent($"mic_gap({now - _lastReadTime:F2}s)");
        _lastReadTime = now;
        int total = _clip.samples;
        int count = pos - _lastMicPos;
        if (count < 0) count += total;
        // 每次只讀整數個 chunk（chunk 整除 clip 長度，所以一個 chunk 不會跨過結尾），剩下的下個 frame 再讀
        count -= count % _chunk;
        if (count <= 0) return;

        int zeroWait = Mathf.RoundToInt(_sampleRate * dropoutWaitSeconds);
        int read = 0;
        for (int done = 0; done < count; done += _chunk)
        {
            _clip.GetData(_readBuf, _lastMicPos);   // GetData 會讀滿整個陣列，所以陣列長度固定 = chunk
            float peak = 0f;
            for (int i = 0; i < _readBuf.Length; i++) { float v = Mathf.Abs(_readBuf[i]); if (v > peak) peak = v; }
            bool allZero = peak == 0f;
            // 2026-12-22 掉格:麥克風回報的位置有時比實際寫進去的資料超前,讀到整段 0(錄音裡吹氣中間出現約 0.09 秒全零)。
            // 離寫入位置還很近的全零區塊先不讀,下個 frame 再讀,通常資料就到了;等太久還是 0 才當成真的沒聲音
            // 只在前一塊還有聲音時才等(安靜房間本來就會有整塊 0,不能每次都等,會讓吹的開頭變慢)
            if (allZero && _lastChunkPeak > dropoutLoudPeak && count - done <= zeroWait) break;
            int slot = (_historyPos / _chunk) % _zeroChunk.Length;
            _zeroChunk[slot] = allZero;
            _chunkPeak[slot] = peak;
            _lastChunkPeak = peak;
            for (int i = 0; i < _chunk; i++)
            {
                _history[_historyPos] = _readBuf[i * _channels];
                _historyPos = (_historyPos + 1) % N;
            }
            WriteWavChunk();
            _lastMicPos = (_lastMicPos + _chunk) % total;
            read += _chunk;
        }
        _pendingSamples += read;
    }

    // ───────────── 每 frame ─────────────

    void Update()
    {
        HandleKeys();
        EnsureMic();

        if (MicRunning)
        {
            ReadNewSamples();
            if (_hopSamples > 0 && _pendingSamples >= _hopSamples)
            {
                int hops = _pendingSamples / _hopSamples;
                _pendingSamples -= hops * _hopSamples;
                // 卡頓時一次補好幾個 hop：只算最新的一個窗，但閘門計時用實際經過的時間
                Analyze(hops * _hopSamples / (float)_sampleRate);
            }
        }
        else if (GateOpen)
        {
            SetGate(false);
        }

        UpdateEditorKeyBlow();
        UpdateDepthEvents();
        WriteLogRow();
        RefreshHud();
    }

    // Editor 專用：按住空白鍵模擬吹氣（不經過麥克風閘門，不寫閘門事件）
    void UpdateEditorKeyBlow()
    {
        bool held = false;
#if UNITY_EDITOR && ENABLE_INPUT_SYSTEM
        var kb = UnityEngine.InputSystem.Keyboard.current;
        held = editorSpaceKeyBlow && kb != null && kb.spaceKey.isPressed;
#endif
        _keyHeld = held;
        float target = held ? 1f : 0f;
        float tau = target > _keyLevel01 ? levelAttackSeconds : levelReleaseSeconds;
        float k = tau <= 0f ? 1f : 1f - Mathf.Exp(-Time.deltaTime / tau);
        _keyLevel01 = Mathf.Lerp(_keyLevel01, target, k);
        if (!held && _keyLevel01 < 0.01f) _keyLevel01 = 0f;
        if (held && !_keyLogged)
        {
            _keyLogged = true;
            Debug.Log("[BlowMic] Editor：空白鍵模擬吹氣（editorSpaceKeyBlow，打包後無效）");
        }
    }

    [Header("麥克風掉格(2026-12-22)")]
    [Tooltip("讀到全零的區塊時,離麥克風寫入位置這麼近(秒)就先不讀、下個 frame 再讀(資料可能還沒寫進去)。會多一點點延遲,只在掉格時發生")]
    [Min(0f)] public float dropoutWaitSeconds = 0.12f;
    [Tooltip("分析的窗裡有一段全零、其他地方又有聲音 = 掉格:這一格不改變閘門(不開、不關、不重新計時),吹到一半不會斷、快速吹一下不會被打斷計時")]
    public bool ignoreDropoutFrames = true;
    [Tooltip("前後有聲音(峰值超過這個,0~1)時,中間的全零區塊才算掉格。安靜房間的整塊 0 不算")]
    [Range(0.001f, 0.2f)] public float dropoutLoudPeak = 0.01f;
    readonly bool[] _zeroChunk = new bool[64];
    readonly float[] _chunkPeak = new float[64];
    float _lastChunkPeak;
    float _lastDropoutEvent = -10f;
    public int DropoutFrames { get; private set; }

    // 分析窗(最近 N 個取樣)裡有全零區塊、也有非零區塊
    bool WindowHasDropout()
    {
        int chunks = Mathf.Min(_zeroChunk.Length, N / Mathf.Max(1, _chunk));
        bool anyZero = false, anyLoud = false;
        for (int i = 0; i < chunks; i++) { if (_zeroChunk[i]) anyZero = true; else if (_chunkPeak[i] > dropoutLoudPeak) anyLoud = true; }
        return anyZero && anyLoud;
    }

    void Analyze(float dt)
    {
        for (int i = 0; i < N; i++)
        {
            _re[i] = _history[(_historyPos + i) % N] * _window[i];
            _im[i] = 0f;
        }
        Fft(_re, _im);

        HiDb = BandDb(hiBandMin, hiBandMax);
        LoDb = BandDb(loBandMin, loBandMax);
        TonalDb = Tonality(8000f, 20000f);
        // 最近 tonalWindowSeconds 的尖銳度最大值
        int keep = Mathf.Clamp(Mathf.RoundToInt(tonalWindowSeconds / HopSeconds), 1, _tonalHist.Length);
        _tonalHist[_tonalHead] = TonalDb;
        _tonalHead = (_tonalHead + 1) % _tonalHist.Length;
        if (_tonalCount < _tonalHist.Length) _tonalCount++;
        float tmax = float.MinValue;
        for (int i = 1; i <= Mathf.Min(keep, _tonalCount); i++)
            tmax = Mathf.Max(tmax, _tonalHist[(_tonalHead - i + _tonalHist.Length) % _tonalHist.Length]);
        TonalRecentMaxDb = tmax;

        // 掉格:這一格的數字不可靠,閘門維持原狀(不開、不關、計時不歸零),底噪也不更新
        if (ignoreDropoutFrames && WindowHasDropout())
        {
            DropoutFrames++;
            if (Time.unscaledTime - _lastDropoutEvent > 1f) { _lastDropoutEvent = Time.unscaledTime; AddEvent("mic_dropout"); }
            if (GateOpen) _openTime += dt;
            return;
        }

        // 底噪：閘門關閉時才更新；配音播放中也不更新（不要把配音當成底噪）
        bool voiceGuard = blockWhileVoice && VoiceGuide.MicGuardActive;
        if (!GateOpen && !voiceGuard) PushNoise(HiDb, dt);
        ThresholdDb = Mathf.Max(absThresholdDb, NoiseFloorDb + marginDb);

        // 開門要過 ThresholdDb、尖銳度 tonalThresholdDb；已經開著只要過 HoldThresholdDb、TonalHoldDb
        float tonalNeed = GateOpen ? TonalHoldDb : tonalThresholdDb;
        bool cond = HiDb > (GateOpen ? HoldThresholdDb : ThresholdDb) && (HiDb - LoDb) > ratioDb
                    && (tonalThresholdDb <= 0f || tonalNeed <= 0f || TonalRecentMaxDb > tonalNeed);
        // 配音播放中不開新的閘門（已經開著的照常維持，玩家正在吹不會被切斷）
        if (voiceGuard && !GateOpen && cond)
        {
            cond = false;
            if (!_voiceBlockLogged) { AddEvent("voice_block"); _voiceBlockLogged = true; }
        }
        if (!voiceGuard) _voiceBlockLogged = false;
        if (Rearming)
        {
            // 卡住保護後：要先安靜一段時間才能再開
            _condTime = 0f;
            if (HiDb < ThresholdDb)
            {
                _quietTime += dt;
                if (_quietTime >= rearmQuietSeconds)
                {
                    Rearming = false;
                    AddEvent("rearmed");
                }
            }
            else _quietTime = 0f;
        }
        else if (cond)
        {
            _condTime += dt;
            _releaseTime = 0f;
            if (!GateOpen && _condTime > onsetSeconds) SetGate(true);
        }
        else
        {
            _condTime = 0f;
            if (GateOpen)
            {
                _releaseTime += dt;
                if (_releaseTime > releaseSeconds) SetGate(false);
            }
        }

        if (GateOpen)
        {
            _openTime += dt;
            if (maxOpenSeconds > 0f && _openTime > maxOpenSeconds) ForceClose();
        }

        float target = GateOpen ? Mathf.Clamp01((HiDb - HoldThresholdDb) / Mathf.Max(0.01f, levelRangeDb)) : 0f;
        float tau = target > _micLevel01 ? levelAttackSeconds : levelReleaseSeconds;
        float k = tau <= 0f ? 1f : 1f - Mathf.Exp(-dt / tau);
        _micLevel01 = Mathf.Lerp(_micLevel01, target, k);
    }

    // 尖銳度（dB）：頻帶裡最強那一格的能量 / 中位數。純音很高，嘶聲很低
    float Tonality(float fMin, float fMax)
    {
        float binHz = _sampleRate / (float)N;
        int k0 = Mathf.Max(1, Mathf.CeilToInt(fMin / binHz));
        int k1 = Mathf.Min(N / 2 - 1, Mathf.FloorToInt(fMax / binHz));
        int n = k1 - k0 + 1;
        if (n < 3) return 0f;
        if (_tonalBins == null || _tonalBins.Length < n) _tonalBins = new float[n];
        float peak = 0f;
        for (int k = k0; k <= k1; k++)
        {
            float p = _re[k] * _re[k] + _im[k] * _im[k];
            _tonalBins[k - k0] = p;
            if (p > peak) peak = p;
        }
        Array.Sort(_tonalBins, 0, n);
        float median = _tonalBins[n / 2];
        return 10f * Mathf.Log10((peak + 1e-20f) / (median + 1e-20f));
    }

    float BandDb(float fMin, float fMax)
    {
        float binHz = _sampleRate / (float)N;
        int k0 = Mathf.Max(1, Mathf.CeilToInt(fMin / binHz));
        int k1 = Mathf.Min(N / 2 - 1, Mathf.FloorToInt(fMax / binHz));
        if (k1 < k0) return -120f;
        double p = 0;
        for (int k = k0; k <= k1; k++) p += _re[k] * _re[k] + _im[k] * _im[k];
        return Mathf.Max(-120f, 10f * Mathf.Log10((float)(p / _powerRef) + 1e-12f));
    }

    void PushNoise(float db, float dt)
    {
        _noiseHist[_noiseHead] = db;
        _noiseHead = (_noiseHead + 1) % _noiseHist.Length;
        if (_noiseCount < _noiseHist.Length) _noiseCount++;

        float target = Percentile(_noiseHist, _noiseCount, noiseFloorPercentile);

        if (!_noiseInit || _noiseCount < 10)
        {
            NoiseFloorDb = target;   // 剛開始資料少，直接用
            _noiseInit = true;
        }
        else
        {
            float k = noiseFloorSmoothSeconds <= 0f ? 1f : 1f - Mathf.Exp(-dt / noiseFloorSmoothSeconds);
            NoiseFloorDb = Mathf.Lerp(NoiseFloorDb, target, k);
        }
    }

    // 由小排到大後第 p（0~1）位置的值
    float Percentile(float[] src, int count, float p)
    {
        if (count <= 0) return NoiseFloorDb;
        Array.Copy(src, _noiseSort, count);   // 兩個環狀陣列長度都和 _noiseSort 一樣
        Array.Sort(_noiseSort, 0, count);
        int i = Mathf.Clamp(Mathf.FloorToInt(Mathf.Clamp01(p) * count), 0, count - 1);
        return _noiseSort[i];
    }

    // 卡住保護：強制關閘門，底噪直接換成最近這段（含閘門開著的時候）hiDb 的中位數，進入重新待命
    // 卡住保護：強制關閘門，進入重新待命（hiDb 要先安靜 rearmQuietSeconds 才能再開）。
    // 不動底噪：2026-11-21 一口吹 5.1 秒觸發時，舊做法把底噪換成最近 5 秒的中位數（-108 → -24，門檻 -9），
    // 之後幾秒什麼都吹不開；改用第 20% 也是 -27（5 秒全是吹龍聲）。
    // 真正持續的噪音：閘門關著時底噪照常更新，幾秒內就會升到噪音的程度，門檻跟著提高，待命自然解除。
    void ForceClose()
    {
        AddEvent($"stuck_force_close(open {_openTime:F1}s floor {NoiseFloorDb:F1})");   // 不能有逗號（CSV）
        Debug.Log($"[BlowMic] 卡住保護：閘門開了 {_openTime:F1} 秒，強制關閉，底噪維持 {NoiseFloorDb:F1}");
        _closeReason = "stuck";
        SetGate(false);

        Rearming = true;
        _quietTime = 0f;
        _condTime = 0f;
        _stuckShownUntil = Time.time + 3f;
    }

    void SetGate(bool open)
    {
        GateOpen = open;
        _releaseTime = 0f;
        _openTime = 0f;
        float t = Time.time;
        if (open)
        {
            _gateOpenAt = t;
            LastGateOpenTime = t;
            // 深度在閘門開之前就已經看到長條：記長條開始的時間（差值會是負的 = 深度比較早）
            _depthFirstInGate = _prevStrip ? _stripRiseTime : -1f;
            if (_depthFirstInGate >= 0f) LastDepthFirstStripTime = _depthFirstInGate;
            AddEvent("gate_open");
        }
        else
        {
            AddEvent("gate_close");
            WriteGateEvent(_gateOpenAt, t, _depthFirstInGate, _closeReason);
            _closeReason = "normal";
            _gateOpenAt = -1f;
            _depthFirstInGate = -1f;
        }
    }

    void UpdateDepthEvents()
    {
        // 由 BlowoutDepthProbe 執行時建立，所以要一直找；場景裡沒有深度偵測（例如 MicTest）時每秒找一次就好
        if (_strip == null && Time.unscaledTime >= _nextStripSearch)
        {
            _nextStripSearch = Time.unscaledTime + 1f;
            _strip = FindAnyObjectByType<DepthStripDetector>();
        }
        bool found = _strip != null && _strip.HornFound;
        if (found && !_prevStrip)
        {
            _stripRiseTime = Time.time;
            AddEvent("depth_strip_on");
            if (GateOpen && _depthFirstInGate < 0f)
            {
                _depthFirstInGate = Time.time;
                LastDepthFirstStripTime = Time.time;
                AddEvent("depth_first_in_gate");
            }
        }
        _prevStrip = found;
    }

    // 原地 radix-2 FFT（長度須為 2 的次方）
    static void Fft(float[] re, float[] im)
    {
        int n = re.Length;
        for (int i = 1, j = 0; i < n; i++)
        {
            int bit = n >> 1;
            for (; (j & bit) != 0; bit >>= 1) j ^= bit;
            j ^= bit;
            if (i < j)
            {
                float t = re[i]; re[i] = re[j]; re[j] = t;
                t = im[i]; im[i] = im[j]; im[j] = t;
            }
        }
        for (int len = 2; len <= n; len <<= 1)
        {
            double ang = -2.0 * Math.PI / len;
            float wr = (float)Math.Cos(ang), wi = (float)Math.Sin(ang);
            int half = len >> 1;
            for (int i = 0; i < n; i += len)
            {
                float cr = 1f, ci = 0f;
                for (int k = 0; k < half; k++)
                {
                    int a = i + k, b = a + half;
                    float xr = re[b] * cr - im[b] * ci;
                    float xi = re[b] * ci + im[b] * cr;
                    re[b] = re[a] - xr; im[b] = im[a] - xi;
                    re[a] += xr; im[a] += xi;
                    float ncr = cr * wr - ci * wi;
                    ci = cr * wi + ci * wr;
                    cr = ncr;
                }
            }
        }
    }

    // ───────────── 按鍵 ─────────────

    void HandleKeys()
    {
        // 一定要按住修飾鍵才有效。按住時 ExpansionInput（X 校準）、LizardLocomotion（Y 視角重設、左握把抓地）會跳過
        if (!ModifierHeld) return;
        // 修飾鍵 + Y：HUD 開關
        if (OVRInput.GetDown(OVRInput.Button.Two, OVRInput.Controller.LTouch))
            showHud = !showHud;
        // 修飾鍵 + X：循環切換 absThresholdDb
        if (OVRInput.GetDown(OVRInput.Button.One, OVRInput.Controller.LTouch) && absThresholdPresets.Length > 0)
        {
            int nearest = 0;
            for (int i = 1; i < absThresholdPresets.Length; i++)
                if (Mathf.Abs(absThresholdPresets[i] - absThresholdDb) < Mathf.Abs(absThresholdPresets[nearest] - absThresholdDb))
                    nearest = i;
            absThresholdDb = absThresholdPresets[(nearest + 1) % absThresholdPresets.Length];
            AddEvent("abs_threshold_" + absThresholdDb.ToString("F0"));
        }
        // 修飾鍵 + 左手握把：循環切換舌頭來源
        if (tongue != null && OVRInput.GetDown(OVRInput.Button.PrimaryHandTrigger, OVRInput.Controller.LTouch))
        {
            int count = Enum.GetValues(typeof(TongueTrigger.LengthSource)).Length;
            tongue.lengthSource = (TongueTrigger.LengthSource)(((int)tongue.lengthSource + 1) % count);
            AddEvent("source_" + tongue.lengthSource);
        }
    }

    // ───────────── 紀錄 ─────────────

    void OpenLogs()
    {
        try
        {
            string dir = Path.Combine(Application.persistentDataPath, "BlowLogs");
            Directory.CreateDirectory(dir);
            string stamp = DateTime.Now.ToString("yyyyMMdd_HHmmss");
            _logDir = dir;
            _stamp = stamp;
            _log = new StreamWriter(Path.Combine(dir, $"blowlog_{stamp}.csv"), false, new UTF8Encoding(false), 65536);
            _log.WriteLine("t,hiDb,loDb,tonalDb,thresholdDb,noiseFloorDb,isBlowing,blowLevel,depthStrip,depthImageLength,depthLength01,tongueInput,tongueExtension,lengthSource,rearming,mark,wavSample,event,gate");
            _events = new StreamWriter(Path.Combine(dir, $"blowevents_{stamp}.csv"), false, new UTF8Encoding(false), 4096);
            _events.WriteLine("gateOpen_t,gateClose_t,depthFirstStrip_t,depthMinusGate_s,closeReason");
            _logStart = Time.time;
            _nextLogAt = Time.unscaledTime;
            _nextFlushAt = Time.unscaledTime + flushInterval;
            Debug.Log("[BlowMic] log dir " + dir);
        }
        catch (Exception e)
        {
            Debug.LogError("[BlowMic] 無法開紀錄檔：" + e.Message);
            _log = null; _events = null;
        }
    }

    void AddEvent(string e)
    {
        _pendingEvent = string.IsNullOrEmpty(_pendingEvent) ? e : _pendingEvent + ";" + e;
    }

    float Rel(float t) => t < 0f ? -1f : t - _logStart;

    void WriteGateEvent(float open, float close, float depth, string reason)
    {
        if (_events == null || open < 0f) return;
        string d = depth >= 0f ? Rel(depth).ToString("F3") : "";
        string diff = depth >= 0f ? (depth - open).ToString("F3") : "";
        _events.WriteLine($"{Rel(open):F3},{Rel(close):F3},{d},{diff},{reason}");
    }

    void WriteLogRow()
    {
        if (_log == null) return;
        float now = Time.unscaledTime;
        if (now >= _nextLogAt)
        {
            _nextLogAt = Mathf.Max(_nextLogAt + logInterval, now);   // 掉幀時不補寫多行
            bool strip = _strip != null && _strip.HornFound;
            _sb.Clear();
            _sb.Append((Time.time - _logStart).ToString("F3")).Append(',')
               .Append(HiDb.ToString("F1")).Append(',')
               .Append(LoDb.ToString("F1")).Append(',')
               .Append(TonalDb.ToString("F1")).Append(',')
               .Append(ThresholdDb.ToString("F1")).Append(',')
               .Append(NoiseFloorDb.ToString("F1")).Append(',')
               .Append(IsBlowing ? 1 : 0).Append(',')
               .Append(BlowLevel01.ToString("F3")).Append(',')
               .Append(strip ? 1 : 0).Append(',')
               .Append(_strip != null ? _strip.ImageLength.ToString("F1") : "").Append(',')
               .Append(depthProbe != null ? depthProbe.Length01.ToString("F3") : "").Append(',')
               .Append(tongue != null ? tongue.RawInput.ToString("F3") : "").Append(',')
               .Append(tongue != null ? tongue.Extension.ToString("F3") : "").Append(',')
               .Append(tongue != null ? tongue.lengthSource.ToString() : "").Append(',')
               .Append(Rearming ? 1 : 0).Append(',')
               .Append(CurrentMark()).Append(',')
               .Append(_wav != null ? _wavSamples.ToString() : "").Append(',')
               .Append(_pendingEvent ?? "").Append(',')
               .Append(GateOpen ? 1 : 0);   // 只有麥克風閘門（isBlowing 會含 Editor 空白鍵）
            _log.WriteLine(_sb.ToString());
            _pendingEvent = null;
        }
        if (now >= _nextFlushAt)
        {
            _nextFlushAt = now + flushInterval;
            _log.Flush();
            _events?.Flush();
            PatchWavHeader();
        }
    }

    // 按住右手 B = BLOW、右手 A = TILT（兩個都按算 BLOW）
    // Editor 裡另外可以用鍵盤：按住 B = BLOW、按住 T = TILT（editorKeyMarkers；A 已被 DebugInput 的 WASD 用掉）
    string CurrentMark()
    {
        if (!logMarkers) return "";
        if (OVRInput.Get(OVRInput.Button.Two, OVRInput.Controller.RTouch)) return "BLOW";
#if UNITY_EDITOR && ENABLE_INPUT_SYSTEM
        var kb = UnityEngine.InputSystem.Keyboard.current;
        bool keys = editorKeyMarkers && kb != null;
        if (keys && kb.bKey.isPressed) return "BLOW";
#endif
        if (OVRInput.Get(OVRInput.Button.One, OVRInput.Controller.RTouch)) return "TILT";
#if UNITY_EDITOR && ENABLE_INPUT_SYSTEM
        if (keys && kb.tKey.isPressed) return "TILT";
#endif
        return "";
    }

    void CloseLogs()
    {
        if (GateOpen) WriteGateEvent(_gateOpenAt, Time.time, _depthFirstInGate, "end");   // 結束時閘門還開著
        _log?.Flush(); _log?.Dispose(); _log = null;
        _events?.Flush(); _events?.Dispose(); _events = null;
        CloseWav();
    }

    void OnApplicationPause(bool paused)
    {
        if (paused) { _log?.Flush(); _events?.Flush(); PatchWavHeader(); }
    }

    // ───────────── 原始錄音 wav ─────────────

    void OpenWav()
    {
        if (!saveWav || _logDir == null) return;
        if (_wav != null)
        {
            // 麥克風重開：取樣率一樣就接著寫同一個檔（中間會少一段，event 欄有記），不一樣就開新檔
            if (_wavRate == _sampleRate) { AddEvent("mic_restart"); return; }
            CloseWav();
        }
        try
        {
            string name = $"blowaudio_{_stamp}" + (_wavIndex > 0 ? $"_{_wavIndex}" : "") + ".wav";
            _wavIndex++;
            _wav = new FileStream(Path.Combine(_logDir, name), FileMode.Create, FileAccess.Write, FileShare.Read, 65536);
            _wavRate = _sampleRate;
            _wavSamples = 0;
            WriteWavHeaderBytes();
            _wav.Write(_wavHeader, 0, 44);
            AddEvent("wav_start(" + name + ")");
            Debug.Log("[BlowMic] wav " + name + " rate=" + _wavRate);
        }
        catch (Exception e)
        {
            Debug.LogError("[BlowMic] 無法開 wav：" + e.Message);
            _wav = null;
        }
    }

    // 剛讀進 _readBuf 的 chunk（只取第一聲道）轉 16-bit 寫進 wav
    void WriteWavChunk()
    {
        if (_wav == null) return;
        int bytes = _chunk * 2;
        if (_wavBytes.Length < bytes) _wavBytes = new byte[bytes];
        for (int i = 0; i < _chunk; i++)
        {
            short v = (short)(Mathf.Clamp(_readBuf[i * _channels], -1f, 1f) * 32767f);
            _wavBytes[2 * i] = (byte)(v & 0xff);
            _wavBytes[2 * i + 1] = (byte)((v >> 8) & 0xff);
        }
        try
        {
            _wav.Write(_wavBytes, 0, bytes);
            _wavSamples += _chunk;
        }
        catch (Exception e)
        {
            Debug.LogError("[BlowMic] 寫 wav 失敗，停止錄音檔：" + e.Message);
            try { _wav.Dispose(); } catch { }
            _wav = null;
        }
    }

    void WriteWavHeaderBytes()
    {
        int dataLen = (int)Math.Min(int.MaxValue - 36, _wavSamples * 2);
        var h = _wavHeader;
        void Ascii(int at, string s) { for (int i = 0; i < 4; i++) h[at + i] = (byte)s[i]; }
        void I32(int at, int v) { h[at] = (byte)v; h[at + 1] = (byte)(v >> 8); h[at + 2] = (byte)(v >> 16); h[at + 3] = (byte)(v >> 24); }
        void I16(int at, int v) { h[at] = (byte)v; h[at + 1] = (byte)(v >> 8); }
        Ascii(0, "RIFF"); I32(4, 36 + dataLen); Ascii(8, "WAVE");
        Ascii(12, "fmt "); I32(16, 16); I16(20, 1); I16(22, 1);          // PCM、單聲道
        I32(24, _wavRate); I32(28, _wavRate * 2); I16(32, 2); I16(34, 16);
        Ascii(36, "data"); I32(40, dataLen);
    }

    // 定時把目前長度寫回檔頭：App 被直接關掉時，wav 最多只少最後幾秒，還是打得開
    void PatchWavHeader()
    {
        if (_wav == null) return;
        try
        {
            long end = _wav.Position;
            WriteWavHeaderBytes();
            _wav.Position = 0;
            _wav.Write(_wavHeader, 0, 44);
            _wav.Position = end;
            _wav.Flush();
        }
        catch (Exception e) { Debug.LogError("[BlowMic] 更新 wav 檔頭失敗：" + e.Message); }
    }

    void CloseWav()
    {
        if (_wav == null) return;
        PatchWavHeader();
        try { _wav.Dispose(); } catch { }
        _wav = null;
    }

    void OnDestroy()
    {
        CloseLogs();
        if (_clip != null) Microphone.End(null);
        if (_hudRoot != null) Destroy(_hudRoot);
    }

    // ───────────── HUD ─────────────

    void BuildHud()
    {
        Transform anchor = null;
        var rig = FindAnyObjectByType<OVRCameraRig>();
        if (rig != null) anchor = rig.centerEyeAnchor;
        if (anchor == null && Camera.main != null) anchor = Camera.main.transform;
        if (anchor == null) { Debug.LogWarning("[BlowMic] 找不到 CenterEyeAnchor，HUD 沒建立"); return; }

        // 世界座標 Canvas，1 單位 = 1 mm（跟著 rig 縮放，玩家看起來的大小不變），0.5 m × 0.3 m
        _hudRoot = new GameObject("BlowMicHUD", typeof(RectTransform));
        _hudRoot.layer = 2; // Ignore Raycast
        _hudRoot.transform.SetParent(anchor, false);
        _hudRoot.transform.localPosition = new Vector3(0f, -hudDrop, hudDistance);
        _hudRoot.transform.localRotation = Quaternion.identity;
        _hudRoot.transform.localScale = Vector3.one * 0.001f;
        var canvas = _hudRoot.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.WorldSpace;
        canvas.sortingOrder = 200;
        ((RectTransform)_hudRoot.transform).sizeDelta = new Vector2(500f, 300f);

        // 永遠畫在最前面，不被地面、牆擋住
        var uiMat = new Material(Canvas.GetDefaultCanvasMaterial());
        uiMat.SetInt("unity_GUIZTestMode", (int)UnityEngine.Rendering.CompareFunction.Always);
        uiMat.renderQueue = 4000;

        _hudBg = MakeImage("Background", _hudRoot.transform, GateOff, Vector2.zero, Vector2.one, uiMat);
        var barBack = MakeImage("LevelBar", _hudBg.transform, new Color(0f, 0f, 0f, 0.6f),
                                new Vector2(0.04f, 0.05f), new Vector2(0.96f, 0.13f), uiMat);
        _barFill = MakeImage("Fill", barBack.transform, new Color(0.4f, 1f, 0.4f, 1f),
                             Vector2.zero, new Vector2(0f, 1f), uiMat);

        var go = new GameObject("Text", typeof(RectTransform));
        go.layer = 2;
        go.transform.SetParent(_hudBg.transform, false);
        var rt = (RectTransform)go.transform;
        rt.anchorMin = new Vector2(0f, 0.15f); rt.anchorMax = new Vector2(1f, 1f);
        rt.offsetMin = new Vector2(16f, 0f); rt.offsetMax = new Vector2(-16f, -8f);
        _hudText = go.AddComponent<TextMeshProUGUI>();
        if (font != null) _hudText.font = font;
        _hudText.fontSize = 24;
        _hudText.enableAutoSizing = true;
        _hudText.fontSizeMax = 24;
        _hudText.fontSizeMin = 12;
        _hudText.alignment = TextAlignmentOptions.TopLeft;
        _hudText.textWrappingMode = TextWrappingModes.Normal;
        _hudText.richText = true;
        _hudText.raycastTarget = false;
        _hudText.color = Color.white;
        var tm = _hudText.fontMaterial;   // 產生實例，不改共用字型材質
        tm.SetFloat(ShaderUtilities.ShaderTag_ZTestMode, (float)UnityEngine.Rendering.CompareFunction.Always);
        tm.renderQueue = 4001;
    }

    static Image MakeImage(string name, Transform parent, Color color, Vector2 min, Vector2 max, Material mat)
    {
        var go = new GameObject(name, typeof(RectTransform));
        go.layer = 2;
        go.transform.SetParent(parent, false);
        var rt = (RectTransform)go.transform;
        rt.anchorMin = min; rt.anchorMax = max;
        rt.offsetMin = Vector2.zero; rt.offsetMax = Vector2.zero;
        var img = go.AddComponent<Image>();
        img.color = color;
        img.material = mat;
        img.raycastTarget = false;
        return img;
    }

    string ModifierLabel()
    {
        if (modifierButton == OVRInput.Button.PrimaryIndexTrigger && modifierController == OVRInput.Controller.LTouch)
            return _zh ? "左手食指扳機" : "L-trigger";
        return $"{modifierController} {modifierButton}";
    }

    void RefreshHud()
    {
        if (_hudRoot == null) return;
        if (_hudRoot.activeSelf != showHud) _hudRoot.SetActive(showHud);
        if (!showHud) return;

        _hudBg.color = IsBlowing ? GateOn : GateOff;
        var frt = _barFill.rectTransform;
        frt.anchorMax = new Vector2(Mathf.Clamp01(BlowLevel01), 1f);

        bool strip = _strip != null && _strip.HornFound;
        // 場景裡沒有舌頭 / 深度偵測（例如 MicTest）時顯示「無」
        string none = _zh ? "無" : "none";
        string src = tongue != null ? tongue.lengthSource.ToString() : none;
        string stripText = _strip == null ? none : (strip ? (_zh ? "有" : "YES") : (_zh ? "沒有" : "no"));
        bool blowOn = tongue == null || tongue.useDepth;
        bool stuck = Rearming || Time.time < _stuckShownUntil;
        string mod = ModifierLabel();
        string mark = CurrentMark();

        _sb.Clear();
        if (_zh)
        {
            _sb.Append($"<b>閘門 {(IsBlowing ? "開" : "關")}</b>   BlowLevel {BlowLevel01:F2}\n");
            _sb.Append($"hi {HiDb:F1} dB   lo {LoDb:F1} dB   差 {HiDb - LoDb:F1}\n");
            if (tonalThresholdDb > 0f) _sb.Append($"尖銳度 {TonalRecentMaxDb:F1}（開 > {tonalThresholdDb:F0}　維持 > {TonalHoldDb:F0}）\n");
            _sb.Append($"門檻 {ThresholdDb:F1}（abs {absThresholdDb:F0} / 底噪 {NoiseFloorDb:F1} + {marginDb:F0}）　維持 {HoldThresholdDb:F1}\n");
            _sb.Append($"舌頭來源 {src}   深度長條 {stripText}\n");
            if (logMarkers) _sb.Append($"標記 {(mark.Length > 0 ? $"<color=#FFFF60>{mark}</color>" : "無")}{(_wav != null ? $"   錄音 {_wavSamples / (float)Mathf.Max(1, _wavRate):F0} 秒" : "")}\n");
            if (logMarkers && editorKeyMarkers && Application.isEditor) _sb.Append("<size=70%>鍵盤標記：按住 B = 在吹、T = 含著不吹（先點 Game 視窗）</size>\n");
            if (!blowOn) _sb.Append("<color=#FFB040>吹龍偵測已關（左搖桿按下開啟）</color>\n");
            if (stuck) _sb.Append($"<color=#FFD020>卡住保護：閘門已強制關閉{(Rearming ? $"，等安靜 {rearmQuietSeconds:F1} 秒再開" : "")}</color>\n");
            if (!string.IsNullOrEmpty(_micError)) _sb.Append($"<color=#FF6060>{_micError}</color>\n");
            _sb.Append($"<size=70%>{(ModifierHeld ? "<color=#80FFFF>" : "")}按住 {mod} ＋　X 門檻　Y 隱藏 HUD　左握把 切換來源{(ModifierHeld ? "</color>" : "")}</size>");
        }
        else
        {
            _sb.Append($"<b>GATE {(IsBlowing ? "OPEN" : "closed")}</b>   level {BlowLevel01:F2}\n");
            _sb.Append($"hi {HiDb:F1} dB   lo {LoDb:F1} dB   diff {HiDb - LoDb:F1}\n");
            if (tonalThresholdDb > 0f) _sb.Append($"tonal {TonalRecentMaxDb:F1} (open > {tonalThresholdDb:F0}  hold > {TonalHoldDb:F0})\n");
            _sb.Append($"thr {ThresholdDb:F1} (abs {absThresholdDb:F0} / floor {NoiseFloorDb:F1} + {marginDb:F0})  hold {HoldThresholdDb:F1}\n");
            _sb.Append($"source {src}   depth strip {stripText}\n");
            if (logMarkers) _sb.Append($"mark {(mark.Length > 0 ? $"<color=#FFFF60>{mark}</color>" : "-")}{(_wav != null ? $"   rec {_wavSamples / (float)Mathf.Max(1, _wavRate):F0}s" : "")}\n");
            if (logMarkers && editorKeyMarkers && Application.isEditor) _sb.Append("<size=70%>Keys: hold B = blowing, T = holding horn (click Game view first)</size>\n");
            if (!blowOn) _sb.Append("<color=#FFB040>Blow input OFF (press left stick)</color>\n");
            if (stuck) _sb.Append($"<color=#FFD020>STUCK GUARD: gate forced closed{(Rearming ? $", waiting {rearmQuietSeconds:F1}s quiet" : "")}</color>\n");
            if (!string.IsNullOrEmpty(_micError)) _sb.Append($"<color=#FF6060>{_micError}</color>\n");
            _sb.Append($"<size=70%>{(ModifierHeld ? "<color=#80FFFF>" : "")}Hold {mod} +  X threshold  Y hide HUD  L-grip source{(ModifierHeld ? "</color>" : "")}</size>");
        }
        _hudText.text = _sb.ToString();
    }

#if UNITY_EDITOR
    const string FontPath = "Assets/Fonts/NotoSansTC SDF.asset";

    // 掛上元件時 font 空的就自動填中文字型（存場景後實機才會帶到）
    void OnValidate()
    {
        if (font != null || Application.isPlaying) return;
        var f = UnityEditor.AssetDatabase.LoadAssetAtPath<TMP_FontAsset>(FontPath);
        if (f == null) return;
        font = f;
        UnityEditor.EditorApplication.delayCall += () =>
        {
            if (this == null || Application.isPlaying) return;
            UnityEditor.EditorUtility.SetDirty(this);
            if (gameObject.scene.IsValid())
                UnityEditor.SceneManagement.EditorSceneManager.MarkSceneDirty(gameObject.scene);
        };
    }
#endif
}
