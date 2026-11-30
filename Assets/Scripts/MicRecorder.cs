using System;
using System.Collections;
using System.IO;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
#if UNITY_ANDROID
using UnityEngine.Android;
#endif

// 吹龍聲音偵測 第 1 步：在 Quest 3 上錄不同情境的聲音，存成 wav，拉回電腦看頻譜。
// 用法：放在新場景 MicTest 的任一物件上（場景裡要有 OVRCameraRig）。
// 按任一手把扳機 -> 倒數 -> 手把震一下 -> 開始錄 clipSeconds 秒 -> 震一下 = 結束並存檔。
// 每按一次扳機錄下一段，順序固定（見 Steps）。按 A 重錄剛剛那一步（舊檔保留）。
// 視線前方有文字面板（Start 時用程式建立，掛在 CenterEyeAnchor 底下），顯示步驟、說明、狀態、音量。
// 字型：font 留空時，在編輯器裡會自動填入 Assets/Fonts/NotoSansTC SDF.asset（要存場景）；
//       實機上 font 還是空的話，面板改用英文（預設字型沒有中文）。
public class MicRecorder : MonoBehaviour
{
    [Tooltip("每段錄幾秒")] public float clipSeconds = 10f;
    [Tooltip("按下扳機後等幾秒才開始錄（避開按鍵聲）")] public float countdownSeconds = 3f;
    public int requestedSampleRate = 48000;

    [Header("畫面提示")]
    [Tooltip("中文字型。留空 = 面板用英文")] public TMP_FontAsset font;
    [Tooltip("面板在眼睛前方幾公尺")] public float panelDistance = 1.5f;
    [Tooltip("面板比視線中心低幾公尺")] public float panelDrop = 0.2f;
    [Tooltip("存檔後 peak 低於這個值 = 視為沒收到聲音")] public float silentPeak = 0.001f;

    struct Step
    {
        public string file, zhTitle, zhHow, enTitle, enHow;
        public Step(string file, string zhTitle, string zhHow, string enTitle, string enHow)
        { this.file = file; this.zhTitle = zhTitle; this.zhHow = zhHow; this.enTitle = enTitle; this.enHow = enHow; }
    }

    // 錄音順序。檔名會帶 file 標籤。
    static readonly Step[] Steps =
    {
        new Step("1_quiet",             "安靜",           "什麼都不要做、不要說話",
                 "Quiet",               "Do nothing, don't talk"),
        new Step("2_speech",            "說話",           "用正常音量念一段話",
                 "Speech",              "Read some text at normal volume"),
        new Step("3_hold_horn_no_blow", "含著吹龍，不吹", "吹龍含在嘴裡，只輕輕呼吸",
                 "Horn in mouth, no blow", "Hold the horn in your mouth, just breathe gently"),
        new Step("4_blow",              "吹龍",           "吹 1 秒、停 1 秒，重複",
                 "Blow",                "Blow 1 s, stop 1 s, repeat"),
        new Step("5_noise_only",        "噪音",           "先開始放現場噪音，不要吹、不要說話",
                 "Noise only",          "Start the venue noise first. Don't blow, don't talk"),
        new Step("6_noise_blow",        "噪音＋吹龍",     "噪音繼續放，吹 1 秒、停 1 秒，重複",
                 "Noise + blow",        "Keep the noise playing. Blow 1 s, stop 1 s, repeat"),
    };

    enum State { Waiting, Countdown, Recording, Saved }

    int _index;          // 下一個要錄的步驟
    int _lastStep = -1;  // 最近一次存檔成功的步驟（A 重錄用）
    int _curStep;        // 正在錄（或剛存完）的步驟
    bool _busy;
    string _dir;

    State _state = State.Waiting;
    int _countdownNum;
    float _recRemaining;
    float _liveLevel;    // 0~1，音量條用
    float _livePeak;
    string _lastFile;
    float _lastPeak, _lastRms;
    string _errorMsg;
    bool _zh;

    // 面板
    Image _bg, _barFill;
    GameObject _barRoot;
    TextMeshProUGUI _header, _how, _status, _stats, _footer;
    float[] _liveBuf;

    static readonly Color BgGray   = new Color(0.25f, 0.25f, 0.25f, 0.9f);
    static readonly Color BgYellow = new Color(0.95f, 0.78f, 0.05f, 0.9f);
    static readonly Color BgRed    = new Color(0.75f, 0.08f, 0.08f, 0.9f);
    static readonly Color BgGreen  = new Color(0.10f, 0.55f, 0.20f, 0.9f);

    IEnumerator Start()
    {
#if UNITY_EDITOR
        if (font == null) font = UnityEditor.AssetDatabase.LoadAssetAtPath<TMP_FontAsset>(FontPath);
#endif
        _zh = font != null;
        if (!_zh) Debug.LogWarning("[MicRecorder] 沒有指定中文字型，面板改用英文", this);
        BuildHud();

        _dir = Path.Combine(Application.persistentDataPath, "MicClips");
        Directory.CreateDirectory(_dir);
#if UNITY_ANDROID && !UNITY_EDITOR
        if (!Permission.HasUserAuthorizedPermission(Permission.Microphone))
        {
            Permission.RequestUserPermission(Permission.Microphone);
            float t = 0f;
            while (!Permission.HasUserAuthorizedPermission(Permission.Microphone) && t < 30f)
            {
                t += Time.unscaledDeltaTime;
                yield return null;
            }
            if (!Permission.HasUserAuthorizedPermission(Permission.Microphone))
                _errorMsg = _zh ? "沒有麥克風權限，請到設定開啟" : "No microphone permission - enable it in Settings";
        }
#endif
        if (Microphone.devices.Length == 0)
            _errorMsg = _zh ? "找不到麥克風裝置" : "No microphone device found";
        Debug.Log("[MicRecorder] ready. devices=" + string.Join(",", Microphone.devices) + " dir=" + _dir);
        yield break;
    }

    void Update()
    {
        if (!_busy)
        {
            if (_index < Steps.Length &&
                OVRInput.GetDown(OVRInput.Button.PrimaryIndexTrigger | OVRInput.Button.SecondaryIndexTrigger,
                                 OVRInput.Controller.Touch))
            {
                StartCoroutine(RecordOne(_index));
            }
            else if (_lastStep >= 0 && OVRInput.GetDown(OVRInput.RawButton.A))
            {
                StartCoroutine(RecordOne(_lastStep));   // 重錄上一步，新檔名帶新時間，舊檔保留
            }
        }
        RefreshHud();
    }

    IEnumerator RecordOne(int step)
    {
        _busy = true;
        _curStep = step;
        _errorMsg = null;
        string label = Steps[step].file;
        Debug.Log("[MicRecorder] " + label + " countdown");

        _state = State.Countdown;
        float cd = countdownSeconds;
        while (cd > 0f)
        {
            _countdownNum = Mathf.CeilToInt(cd);
            cd -= Time.deltaTime;
            yield return null;
        }
        _countdownNum = 0;              // 0 = 「準備」

        yield return Buzz();            // 震一下 = 準備開始
        yield return new WaitForSeconds(0.4f); // 等震動聲音過去

        AudioClip clip = Microphone.Start(null, false, Mathf.CeilToInt(clipSeconds) + 1, requestedSampleRate);
        if (clip == null)
        {
            Debug.LogError("[MicRecorder] Microphone.Start returned null (權限? 裝置?)");
            _errorMsg = _zh ? "麥克風開不起來（權限？裝置？）" : "Microphone.Start failed (permission? device?)";
            _state = State.Waiting;
            _busy = false;
            yield break;
        }

        float waited = 0f;
        while (Microphone.GetPosition(null) <= 0 && waited < 3f)
        {
            waited += Time.unscaledDeltaTime;
            yield return null;
        }
        Debug.Log("[MicRecorder] mic started after " + waited.ToString("F3") + "s, recording " + label);

        _state = State.Recording;
        float elapsed = 0f;
        while (elapsed < clipSeconds)
        {
            _recRemaining = clipSeconds - elapsed;
            UpdateLiveLevel(clip);
            elapsed += Time.deltaTime;
            yield return null;
        }

        int pos = Microphone.GetPosition(null);
        Microphone.End(null);

        float[] data = new float[pos * clip.channels];
        clip.GetData(data, 0);

        float peak = 0f;
        double sumSq = 0.0;
        for (int i = 0; i < data.Length; i++)
        {
            float a = Mathf.Abs(data[i]);
            if (a > peak) peak = a;
            sumSq += data[i] * data[i];
        }
        float rms = data.Length > 0 ? (float)Math.Sqrt(sumSq / data.Length) : 0f;

        string fileName = label + "_" + DateTime.Now.ToString("HHmmss") + ".wav";
        string path = Path.Combine(_dir, fileName);
        WriteWav(path, data, clip.frequency, clip.channels);
        Debug.Log("[MicRecorder] saved " + path + " rate=" + clip.frequency + " ch=" + clip.channels +
                  " samples=" + data.Length + " peak=" + peak.ToString("F3") + " rms=" + rms.ToString("F4"));

        _lastFile = fileName;
        _lastPeak = peak;
        _lastRms = rms;
        _lastStep = step;
        _index = Mathf.Max(_index, step + 1);
        _state = State.Saved;

        yield return Buzz();            // 震一下 = 這段結束
        _busy = false;
    }

    // 讀最近 1024 個取樣，算即時音量
    void UpdateLiveLevel(AudioClip clip)
    {
        int pos = Microphone.GetPosition(null);
        const int frames = 1024;
        int ch = clip.channels;
        if (_liveBuf == null || _liveBuf.Length != frames * ch) _liveBuf = new float[frames * ch];
        int start = Mathf.Clamp(pos - frames, 0, Mathf.Max(0, clip.samples - frames));
        clip.GetData(_liveBuf, start);

        float peak = 0f;
        double sumSq = 0.0;
        for (int i = 0; i < _liveBuf.Length; i++)
        {
            float a = Mathf.Abs(_liveBuf[i]);
            if (a > peak) peak = a;
            sumSq += _liveBuf[i] * _liveBuf[i];
        }
        float rms = (float)Math.Sqrt(sumSq / _liveBuf.Length);
        float db = 20f * Mathf.Log10(Mathf.Max(rms, 1e-6f));   // -60 dB ~ 0 dB 對應到 0 ~ 1
        _liveLevel = Mathf.Clamp01((db + 60f) / 60f);
        _livePeak = peak;
    }

    IEnumerator Buzz()
    {
        OVRInput.SetControllerVibration(1f, 0.6f, OVRInput.Controller.LTouch);
        OVRInput.SetControllerVibration(1f, 0.6f, OVRInput.Controller.RTouch);
        yield return new WaitForSeconds(0.25f);
        OVRInput.SetControllerVibration(0f, 0f, OVRInput.Controller.LTouch);
        OVRInput.SetControllerVibration(0f, 0f, OVRInput.Controller.RTouch);
    }

    // ───────────── 面板 ─────────────

    void BuildHud()
    {
        Transform anchor = null;
        var rig = FindAnyObjectByType<OVRCameraRig>();
        if (rig != null) anchor = rig.centerEyeAnchor;
        if (anchor == null && Camera.main != null) anchor = Camera.main.transform;
        if (anchor == null)
        {
            Debug.LogError("[MicRecorder] 找不到 CenterEyeAnchor / Main Camera，面板沒建立", this);
            return;
        }

        // 世界座標 Canvas：1 單位 = 1 mm，面板 0.8 m × 0.5 m
        var canvasGO = new GameObject("MicRecorderHUD", typeof(RectTransform));
        canvasGO.layer = 2; // Ignore Raycast
        canvasGO.transform.SetParent(anchor, false);
        canvasGO.transform.localPosition = new Vector3(0f, -panelDrop, panelDistance);
        canvasGO.transform.localRotation = Quaternion.identity;
        canvasGO.transform.localScale = Vector3.one * 0.001f;
        var canvas = canvasGO.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.WorldSpace;
        canvas.sortingOrder = 100;
        ((RectTransform)canvasGO.transform).sizeDelta = new Vector2(800f, 500f);

        _bg = MakeImage("Background", canvasGO.transform, BgGray, new Vector2(0f, 0f), new Vector2(1f, 1f));

        //                                         下緣  上緣   字級
        _header = MakeText("Header", _bg.transform, 0.84f, 0.98f, 46, TextAlignmentOptions.Left, FontStyles.Bold);
        _how    = MakeText("How",    _bg.transform, 0.68f, 0.84f, 34, TextAlignmentOptions.Left, FontStyles.Normal);
        _status = MakeText("Status", _bg.transform, 0.36f, 0.68f, 52, TextAlignmentOptions.Center, FontStyles.Bold);

        // 音量條
        _barRoot = MakeImage("LevelBar", _bg.transform, new Color(0f, 0f, 0f, 0.6f),
                             new Vector2(0.05f, 0.29f), new Vector2(0.95f, 0.35f)).gameObject;
        _barFill = MakeImage("Fill", _barRoot.transform, new Color(0.3f, 1f, 0.3f, 1f),
                             new Vector2(0f, 0f), new Vector2(0f, 1f));

        // 數據列加深色底，紅字在綠底上也看得清楚
        var statsBack = MakeImage("StatsBack", _bg.transform, new Color(0f, 0f, 0f, 0.55f),
                                  new Vector2(0.02f, 0.14f), new Vector2(0.98f, 0.28f));
        _stats  = MakeText("Stats",  statsBack.transform, 0f, 1f, 30, TextAlignmentOptions.Center, FontStyles.Normal);
        _footer = MakeText("Footer", _bg.transform, 0.01f, 0.14f, 30, TextAlignmentOptions.Center, FontStyles.Normal);
    }

    static Image MakeImage(string name, Transform parent, Color color, Vector2 min, Vector2 max)
    {
        var go = new GameObject(name, typeof(RectTransform));
        go.layer = parent.gameObject.layer;
        go.transform.SetParent(parent, false);
        var rt = (RectTransform)go.transform;
        rt.anchorMin = min; rt.anchorMax = max;
        rt.offsetMin = Vector2.zero; rt.offsetMax = Vector2.zero;
        var img = go.AddComponent<Image>();
        img.color = color;
        img.raycastTarget = false;
        return img;
    }

    TextMeshProUGUI MakeText(string name, Transform parent, float minY, float maxY, float size,
                             TextAlignmentOptions align, FontStyles style)
    {
        var go = new GameObject(name, typeof(RectTransform));
        go.layer = parent.gameObject.layer;
        go.transform.SetParent(parent, false);
        var rt = (RectTransform)go.transform;
        rt.anchorMin = new Vector2(0f, minY); rt.anchorMax = new Vector2(1f, maxY);
        rt.offsetMin = new Vector2(24f, 0f); rt.offsetMax = new Vector2(-24f, 0f);
        var t = go.AddComponent<TextMeshProUGUI>();
        if (font != null) t.font = font;
        t.fontSize = size;
        t.enableAutoSizing = true;
        t.fontSizeMax = size;
        t.fontSizeMin = size * 0.5f;
        t.alignment = align;
        t.fontStyle = style;
        t.textWrappingMode = TextWrappingModes.Normal;
        t.richText = true;
        t.raycastTarget = false;
        t.color = Color.white;
        return t;
    }

    void RefreshHud()
    {
        if (_bg == null) return;

        bool allDone = _index >= Steps.Length;
        int shown = (_state == State.Waiting) ? Mathf.Min(_index, Steps.Length - 1) : _curStep;
        Step s = Steps[shown];

        _header.text = $"{shown + 1} / {Steps.Length}   {(_zh ? s.zhTitle : s.enTitle)}";
        _how.text = _zh ? s.zhHow : s.enHow;

        Color bg;
        string status;
        switch (_state)
        {
            case State.Countdown:
                bg = BgYellow;
                status = _countdownNum > 0
                    ? $"{(_zh ? "倒數" : "Starting in")}  <size=260%>{_countdownNum}</size>"
                    : (_zh ? "準備…" : "Get ready…");
                break;
            case State.Recording:
                bg = BgRed;
                status = _zh ? $"錄音中　剩餘 {Mathf.CeilToInt(_recRemaining)} 秒"
                             : $"RECORDING   {Mathf.CeilToInt(_recRemaining)} s left";
                break;
            case State.Saved:
                bg = BgGreen;
                status = (allDone ? (_zh ? "<size=130%>全部完成</size>\n" : "<size=130%>ALL DONE</size>\n") : "")
                       + (_zh ? "已存檔 " : "Saved ") + $"<size=60%>{_lastFile}</size>";
                break;
            default:
                bg = BgGray;
                status = allDone ? (_zh ? "全部完成" : "ALL DONE")
                       : (_zh ? "等待：按扳機開始" : "Waiting: press trigger to start");
                break;
        }
        _bg.color = bg;
        _status.text = status;

        // 黃底用黑字，其他用白字
        Color fg = _state == State.Countdown ? Color.black : Color.white;
        _header.color = fg; _how.color = fg; _status.color = fg; _footer.color = fg;

        // 音量條：錄音中才顯示
        bool rec = _state == State.Recording;
        _barRoot.SetActive(rec);
        if (rec)
        {
            var frt = _barFill.rectTransform;
            frt.anchorMax = new Vector2(_liveLevel, 1f);
            _barFill.color = _livePeak > 0.95f ? new Color(1f, 0.6f, 0.1f) : new Color(0.3f, 1f, 0.3f);
        }

        // 數據列
        string stats;
        if (!string.IsNullOrEmpty(_errorMsg))
            stats = $"<color=#FF5050>{_errorMsg}</color>";
        else if (rec)
            stats = (_zh ? "即時音量 " : "Live level ") + $"peak {_livePeak:F3}";
        else if (_lastStep >= 0)
        {
            stats = $"{(_zh ? "上一段" : "Last")} ({_lastStep + 1}/{Steps.Length})  peak {_lastPeak:F3}   rms {_lastRms:F4}";
            if (_lastPeak < silentPeak)
                stats += _zh ? "\n<color=#FF5050>沒收到聲音，請檢查麥克風權限</color>"
                             : "\n<color=#FF5050>No sound captured - check microphone permission</color>";
        }
        else stats = "";
        _stats.text = stats;

        // 底部提示
        string footer = "";
        if (!_busy)
        {
            if (_state == State.Saved && !allDone)
            {
                Step n = Steps[_index];
                footer = _zh ? $"按扳機開始下一步：{_index + 1}/{Steps.Length} {n.zhTitle}"
                             : $"Trigger: next step {_index + 1}/{Steps.Length} {n.enTitle}";
            }
            if (_lastStep >= 0)
            {
                if (footer.Length > 0) footer += "\n";
                footer += _zh ? $"按 A 重錄上一步（{_lastStep + 1}/{Steps.Length}）"
                              : $"Press A to redo last step ({_lastStep + 1}/{Steps.Length})";
            }
        }
        _footer.text = footer;
    }

#if UNITY_EDITOR
    const string FontPath = "Assets/Fonts/NotoSansTC SDF.asset";

    // 掛上元件或開場景時，font 空的就自動填中文字型（之後要存場景，實機才會帶到）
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

    static void WriteWav(string path, float[] samples, int rate, int channels)
    {
        using (var fs = new FileStream(path, FileMode.Create))
        using (var bw = new BinaryWriter(fs))
        {
            int dataLen = samples.Length * 2;
            bw.Write(System.Text.Encoding.ASCII.GetBytes("RIFF"));
            bw.Write(36 + dataLen);
            bw.Write(System.Text.Encoding.ASCII.GetBytes("WAVE"));
            bw.Write(System.Text.Encoding.ASCII.GetBytes("fmt "));
            bw.Write(16);
            bw.Write((short)1);
            bw.Write((short)channels);
            bw.Write(rate);
            bw.Write(rate * channels * 2);
            bw.Write((short)(channels * 2));
            bw.Write((short)16);
            bw.Write(System.Text.Encoding.ASCII.GetBytes("data"));
            bw.Write(dataLen);
            for (int i = 0; i < samples.Length; i++)
                bw.Write((short)(Mathf.Clamp(samples[i], -1f, 1f) * 32767f));
        }
    }
}
