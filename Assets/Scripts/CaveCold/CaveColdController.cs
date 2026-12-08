using System.Collections;
using System.Reflection;
using UnityEngine;
using UnityEngine.Events;

// 第二關地洞的體溫倒數(失溫)。
//   未進洞 → 進到任何一個 Cave Zones → 倒數開始(背景音樂開始)
//   倒數中 → 走進 Exit Zone → 過關:停止倒數,之後不再觸發
//          → 離開地洞範圍(從入口退出、或被選單傳走)→ 暫停:體溫保留,音樂和滴答一起暫停,再進來接著降
//          → 體溫降到 Death Temperature → 死亡
//   死亡   → 不能移動、舌頭不能用、畫面變暗變藍、手變色,失溫引導顯示一句台詞和「重來」按鈕
//          → 按下重來(或右手搖桿按下「繼續」)→ 失溫引導結束 → 回到重生點、體溫重設、重新倒數
// 體溫是線性下降:經過 Total Seconds 從 Start Temperature 降到 Death Temperature。
// 用 Time.deltaTime,選單暫停(Time.timeScale = 0)時倒數也會停。
// 不改任何現有腳本:移動用 LizardLocomotion.enabled、舌頭用 TongueTrigger.SetOverride / DropCaught,
// 傳送照 StageManager.RestartLevel 的做法(先關 CharacterController 再設位置)。
public class CaveColdController : MonoBehaviour
{
    // Respawning = 重來中:已經傳送,畫面維持全暗、等視角重設,還沒開始倒數
    public enum State { NotStarted, Running, Paused, Dead, Respawning, Completed }

    [Header("範圍(GameZone 方塊)")]
    [Tooltip("地洞範圍。角蜥(Player 的位置 = 腳底)在任何一個方塊裡 = 在地洞裡")]
    public GameZone[] caveZones;
    [Tooltip("地洞出口。倒數中走進來 = 過關。要和地洞範圍有一點重疊,中間才不會先變成暫停")]
    public GameZone exitZone;
    [Tooltip("重來時回到這裡(位置 = 腳底,Y 軸角度 = 面向)")]
    public Transform respawnPoint;
    [Tooltip("重生時往上抬多少(公尺,世界單位),避免卡進地面")]
    public float respawnLift = 0.02f;

    [Header("玩家(留空 = 自動找)")]
    [Tooltip("有 CharacterController 的 Player")]
    public Transform player;
    public LizardLocomotion locomotion;
    [Tooltip("右搖桿轉向。死亡時一起關掉,避免視角被轉")]
    public DebugStickTurn stickTurn;
    public TongueTrigger tongue;

    [Header("體溫")]
    [Tooltip("從開始到死亡的總秒數")]
    [Min(1f)] public float totalSeconds = 300f;
    public float startTemperature = 38f;
    public float deathTemperature = 10f;
    [Tooltip("這個溫度以下:數字變藍、開始滴答")]
    public float coldThreshold = 25f;
    [Tooltip("這個溫度以下:數字變紅閃爍、滴答加快")]
    public float criticalThreshold = 15f;

    [Header("聲音(留空 = 不播)")]
    public AudioClip backgroundMusic;
    [Range(0f, 1f)] public float musicVolume = 0.6f;
    [Tooltip("留空時用程式產生的「滴」聲(Generate Tick If Empty)")]
    public AudioClip tickSound;
    public bool generateTickIfEmpty = true;
    [Min(50f)] public float generatedTickHz = 1000f;
    [Range(0.01f, 0.3f)] public float generatedTickLength = 0.06f;
    [Tooltip("平常的滴答音量")]
    [Range(0f, 1f)] public float tickVolume = 0.35f;
    [Tooltip("剩下這麼多秒以內,滴答改用 Loud Tick Volume")]
    [Min(0f)] public float loudLastSeconds = 30f;
    [Range(0f, 1f)] public float loudTickVolume = 0.65f;
    [Tooltip("剩下這麼多秒以內,音量從 Loud Tick Volume 逐漸升到 Final Tick Volume")]
    [Min(0f)] public float finalLastSeconds = 10f;
    [Range(0f, 1f)] public float finalTickVolume = 1f;
    [Tooltip("Cold Threshold 以下的滴答間隔(秒)")]
    [Min(0.05f)] public float tickInterval = 1f;
    [Tooltip("Critical Threshold 以下的滴答間隔(秒)")]
    [Min(0.05f)] public float fastTickInterval = 0.5f;
    [Tooltip("死亡時播一次(可留空)")]
    public AudioClip deathSound;
    [Range(0f, 1f)] public float deathVolume = 1f;

    [Header("震動(最後幾秒,每次滴答左手把震一下)")]
    [Min(0f)] public float hapticLastSeconds = 10f;
    [Range(0f, 1f)] public float hapticFrequency = 1f;
    [Range(0f, 1f)] public float hapticAmplitude = 0.8f;
    [Min(0.01f)] public float hapticSeconds = 0.08f;

    [Header("死亡")]
    [Tooltip("死亡畫面(畫面變暗變藍、手變色)")]
    public CaveColdDeathEffect deathEffect;
    [Tooltip("失溫引導(一句台詞,完成事件 = Retry Event)。它結束 = 重來")]
    public GuideRunner deathGuide;
    [Tooltip("重來按鈕發出的事件名稱(GuidePokeButton 的 Event Name)")]
    public string retryEvent = "cold_retry";
    [Tooltip("死亡時要隱藏的主引導字幕,重來後恢復")]
    public GuideSubtitle[] hideSubtitles;
    [Tooltip("死亡時要隱藏的物件(例如主引導的繼續按鈕),重來後恢復原本的開關")]
    public GameObject[] hideObjects;
    [Tooltip("重來時:傳送、重新啟用爬行後,畫面維持全暗幾秒(秒)。期間重設視角,完成後才開始變亮")]
    [Min(0f)] public float holdDarkSeconds = 0.7f;
    [Tooltip("維持全暗結束時,頭部追蹤還沒正常(戴歪、剛戴上),最多再等幾秒;超過就不等,直接重設視角並變亮")]
    [Min(0f)] public float maxWaitHeadTrackedSeconds = 3f;

    [Header("主引導(講劇情的 AI)")]
    [Tooltip("主引導。第一次進洞時發出 Cave Entered Event 給它;死亡期間停用它(不能前進、收不到繼續),重來後回到死亡前那一句")]
    public GuideRunner mainGuide;
    [Tooltip("第一次進洞時發出的引導事件(每次載入場景只發一次;重來、從入口退出再進來都不發)")]
    public string caveEnteredEvent = "cave_entered";
    [Tooltip("從出口離開地洞(過關)時發出的引導事件")]
    public string caveExitedEvent = "cave_exited";
    [Tooltip("過關時把 GameProgress.CurrentCheckpoint 設成這個起點(LevelCheckpoints 的名稱),暫停選單「重新開始此關」會回到那裡。" +
             "載入場景時目前起點已經是它 = 地洞已經過關,不會再觸發。空的 = 不設定")]
    public string completedCheckpointName = "第三關起點";

    [Header("事件")]
    public UnityEvent onStarted;
    public UnityEvent onPaused;
    public UnityEvent onResumed;
    public UnityEvent onDied;
    public UnityEvent onRespawned;
    public UnityEvent onCompleted;

    [Header("除錯")]
    public bool logEvents = true;

    public State CurrentState => state;
    public float Temperature => temperature;
    public float Elapsed => elapsed;
    public float SecondsLeft => Mathf.Max(0f, totalSeconds - elapsed);

    State state = State.NotStarted;
    float elapsed;
    float temperature;
    float tickTimer;
    AudioSource musicSource, sfxSource;
    CharacterController controller;
    bool stickTurnWasEnabled;
    bool[] hideObjectsWereActive;
    bool[] hiddenPanelsWereActive;
    RectTransform[] hiddenPanels;
    Coroutine hapticRoutine;
    Coroutine respawnRoutine;
    bool caveEnteredOnce;        // 這次載入場景後已經進過洞
    bool caveEnteredPending;     // 要發 cave_entered,等主引導開始跑
    bool mainGuideSaved, mainGuideWasEnabled, mainGuideWasRunning, mainGuideWasCompleting;
    int mainGuideStep = -1;

    static readonly FieldInfo SubtitlePanelField =
        typeof(GuideSubtitle).GetField("panelRoot", BindingFlags.Instance | BindingFlags.NonPublic);

    void Awake()
    {
        if (locomotion == null) locomotion = FindFirstObjectByType<LizardLocomotion>();
        if (player == null && locomotion != null) player = locomotion.transform;
        if (player != null)
        {
            controller = player.GetComponent<CharacterController>();
            if (stickTurn == null) stickTurn = player.GetComponent<DebugStickTurn>();
        }
        if (tongue == null) tongue = FindFirstObjectByType<TongueTrigger>();
        temperature = startTemperature;

        musicSource = gameObject.AddComponent<AudioSource>();
        musicSource.playOnAwake = false;
        musicSource.loop = true;
        musicSource.spatialBlend = 0f;
        sfxSource = gameObject.AddComponent<AudioSource>();
        sfxSource.playOnAwake = false;
        sfxSource.spatialBlend = 0f;

        if (tickSound == null && generateTickIfEmpty) tickSound = MakeTickClip(generatedTickHz, generatedTickLength);
    }

    // 程式產生的「滴」:正弦波,開頭 3ms 淡入避免爆音,之後指數衰減
    static AudioClip MakeTickClip(float hz, float length)
    {
        const int rate = 44100;
        int n = Mathf.Max(1, Mathf.RoundToInt(rate * length));
        var data = new float[n];
        float attack = rate * 0.003f;
        for (int i = 0; i < n; i++)
        {
            float t = (float)i / rate;
            float env = Mathf.Min(1f, i / attack) * Mathf.Exp(-5f * i / n);
            data[i] = Mathf.Sin(2f * Mathf.PI * hz * t) * env * 0.9f;
        }
        var clip = AudioClip.Create("CaveColdTick(產生)", n, 1, rate, false);
        clip.SetData(data, 0);
        return clip;
    }

    // 平常 tickVolume;最後 loudLastSeconds 秒 loudTickVolume;最後 finalLastSeconds 秒逐漸升到 finalTickVolume
    float CurrentTickVolume()
    {
        float left = SecondsLeft;
        if (finalLastSeconds > 0f && left <= finalLastSeconds)
            return Mathf.Lerp(loudTickVolume, finalTickVolume, 1f - left / finalLastSeconds);
        if (left <= loudLastSeconds) return loudTickVolume;
        return tickVolume;
    }

    void OnEnable()
    {
        GuideEvents.Raised += OnGuideEvent;
        if (deathGuide != null) deathGuide.onFinished.AddListener(OnDeathGuideFinished);
    }

    void OnDisable()
    {
        GuideEvents.Raised -= OnGuideEvent;
        if (deathGuide != null) deathGuide.onFinished.RemoveListener(OnDeathGuideFinished);
        StopHaptic();
    }

    void Start()
    {
        if (player == null) Debug.LogError("[CaveCold] 找不到 Player(LizardLocomotion),體溫倒數不會運作。", this);
        if (caveZones == null || caveZones.Length == 0) Debug.LogError("[CaveCold] 沒有指定地洞範圍(Cave Zones)。", this);
        if (exitZone == null) Debug.LogWarning("[CaveCold] 沒有指定出口(Exit Zone),永遠不會過關。", this);
        if (respawnPoint == null) Debug.LogWarning("[CaveCold] 沒有指定重生點,重來時會留在原地。", this);
        if (deathGuide == null) Debug.LogWarning("[CaveCold] 沒有指定失溫引導(Death Guide),死亡後只能靠 Retry Event 重來。", this);
        if (SubtitlePanelField == null && hideSubtitles != null && hideSubtitles.Length > 0)
            Debug.LogWarning("[CaveCold] GuideSubtitle 裡找不到 panelRoot 欄位,死亡時無法隱藏主引導字幕。", this);
        if (mainGuide == null) Debug.LogWarning("[CaveCold] 沒有指定主引導(Main Guide),進洞台詞不會接上、死亡時主引導不會暫停。", this);

        // 從「第三關起點」載入(暫停選單的「重新開始此關」)= 地洞已經過關,不再觸發
        if (!string.IsNullOrEmpty(completedCheckpointName) && GameProgress.CurrentCheckpoint == completedCheckpointName)
        {
            state = State.Completed;
            Log($"目前起點是「{completedCheckpointName}」,地洞已經過關,不觸發倒數");
        }
    }

    void Update()
    {
        // 第一次進洞的事件:等主引導開始跑才發(GuideRunner.Play 會清掉開始前收到的事件)
        if (caveEnteredPending && (mainGuide == null || mainGuide.IsRunning))
        {
            caveEnteredPending = false;
            Log($"發出引導事件 {caveEnteredEvent}");
            GuideEvents.Raise(caveEnteredEvent);
        }

        if (player == null) return;
        Vector3 pos = player.position;

        switch (state)
        {
            case State.NotStarted:
                if (InCave(pos)) StartCountdown();
                break;

            case State.Running:
                if (exitZone != null && exitZone.Contains(pos)) { Complete(); return; }
                if (!InCave(pos)) { Pause(); return; }
                Tick(Time.deltaTime);
                break;

            case State.Paused:
                // 從入口退出後,要先回到洞裡才會繼續;繞到出口不算過關
                if (InCave(pos) && !(exitZone != null && exitZone.Contains(pos))) Resume();
                break;

            case State.Dead:
                // A 選單的「從這一關的開頭重新開始」會把移動打開並傳走:當作外部重來,體溫重設、等再次進洞
                if (locomotion != null && locomotion.enabled) ExternalRestart();
                else if (tongue != null) tongue.SetOverride(this, 0f, false);
                break;
        }
    }

    bool InCave(Vector3 pos)
    {
        if (caveZones == null) return false;
        foreach (var z in caveZones) if (z != null && z.Contains(pos)) return true;
        return false;
    }

    // ---------- 倒數 ----------

    void StartCountdown()
    {
        elapsed = 0f;
        tickTimer = 0f;
        temperature = startTemperature;
        state = State.Running;
        PlayMusic(true);
        Log("進入地洞,體溫開始下降");
        if (!caveEnteredOnce)
        {
            caveEnteredOnce = true;
            if (!string.IsNullOrEmpty(caveEnteredEvent)) caveEnteredPending = true;
        }
        onStarted?.Invoke();
    }

    void Pause()
    {
        state = State.Paused;
        if (musicSource.isPlaying) musicSource.Pause();
        Log($"離開地洞範圍(沒走出口),暫停倒數,體溫 {temperature:F1}°C");
        onPaused?.Invoke();
    }

    void Resume()
    {
        state = State.Running;
        PlayMusic(false);
        Log($"回到地洞,繼續倒數,體溫 {temperature:F1}°C");
        onResumed?.Invoke();
    }

    void Complete()
    {
        state = State.Completed;
        musicSource.Stop();
        StopHaptic();
        Log($"從出口離開地洞,第二關完成,體溫 {temperature:F1}°C");
        // 之後「重新開始此關」回到第三關起點(LevelCheckpoints 那個起點的 Reach Zone 留空,不會被它蓋掉)
        if (!string.IsNullOrEmpty(completedCheckpointName))
        {
            GameProgress.CurrentCheckpoint = completedCheckpointName;
            Log($"目前起點設為「{completedCheckpointName}」");
        }
        if (!string.IsNullOrEmpty(caveExitedEvent))
        {
            Log($"發出引導事件 {caveExitedEvent}");
            GuideEvents.Raise(caveExitedEvent);
        }
        onCompleted?.Invoke();
    }

    void Tick(float dt)
    {
        elapsed = Mathf.Min(totalSeconds, elapsed + dt);
        temperature = Mathf.Lerp(startTemperature, deathTemperature, elapsed / totalSeconds);

        if (elapsed >= totalSeconds) { Die(); return; }

        if (temperature <= coldThreshold)
        {
            float interval = temperature <= criticalThreshold ? fastTickInterval : tickInterval;
            tickTimer += dt;
            if (tickTimer >= interval)
            {
                tickTimer = 0f;
                if (tickSound != null) sfxSource.PlayOneShot(tickSound, CurrentTickVolume());
                if (SecondsLeft <= hapticLastSeconds) Buzz();
            }
        }
    }

    void PlayMusic(bool fromStart)
    {
        if (backgroundMusic == null) return;
        musicSource.clip = backgroundMusic;
        musicSource.volume = musicVolume;
        if (fromStart || musicSource.time <= 0f) { musicSource.Stop(); musicSource.Play(); }
        else musicSource.UnPause();
    }

    // ---------- 死亡 ----------

    void Die()
    {
        state = State.Dead;
        temperature = deathTemperature;
        musicSource.Stop();
        if (deathSound != null) sfxSource.PlayOneShot(deathSound, deathVolume);
        Log("體溫降到底,失溫死亡");

        // 不能移動(爬牆、抓地的狀態由 LizardLocomotion.OnDisable 清掉)
        if (locomotion != null) locomotion.enabled = false;
        if (stickTurn != null) { stickTurnWasEnabled = stickTurn.enabled; stickTurn.enabled = false; }
        // 舌頭:放掉黏著的東西,長度鎖在 0、不能黏
        if (tongue != null) { tongue.DropCaught(); tongue.SetOverride(this, 0f, false); }

        HideMainGuide();   // 字幕、繼續按鈕藏起來,主引導停用(不能前進、收不到繼續)
        if (deathEffect != null) deathEffect.Show();
        if (deathGuide != null) deathGuide.Play();
        onDied?.Invoke();
    }

    void OnGuideEvent(string eventName)
    {
        // 失溫引導在的時候,由它結束(onFinished)來重來;沒有失溫引導時直接聽按鈕事件
        if (state == State.Dead && deathGuide == null && eventName == retryEvent) Respawn();
    }

    void OnDeathGuideFinished()
    {
        if (state == State.Dead) Respawn();
    }

    // 重來:
    //   1. 畫面還是全暗:傳送到重生點、重新啟用爬行(LizardLocomotion.OnEnable 會排定 0.5 秒後自動重設視角)
    //   2. 維持全暗 Hold Dark Seconds;再等頭部追蹤正常(最多 Max Wait Head Tracked Seconds)
    //   3. 自己呼叫 ResetView:確定視角重設在變亮前完成(自動重設已經做過的話,再做一次結果一樣,也還在暗中)
    //   4. 開始變亮、恢復主引導,重新倒數
    public void Respawn()
    {
        if (state != State.Dead) return;
        if (deathGuide != null && deathGuide.IsRunning) deathGuide.Stop();
        state = State.Respawning;
        ClearDeathControls();

        if (respawnPoint != null && player != null)
        {
            Vector3 p = respawnPoint.position + Vector3.up * respawnLift;
            Quaternion r = Quaternion.Euler(0f, respawnPoint.eulerAngles.y, 0f);
            if (controller != null) controller.enabled = false;
            player.SetPositionAndRotation(p, r);
            if (controller != null) controller.enabled = true;
            Physics.SyncTransforms();
        }
        if (locomotion != null) { locomotion.enabled = true; locomotion.ResetMotion(); }

        Log("重來:回到地洞入口,體溫重設,畫面維持全暗等視角重設");
        onRespawned?.Invoke();
        if (respawnRoutine != null) StopCoroutine(respawnRoutine);
        respawnRoutine = StartCoroutine(FinishRespawn());
    }

    IEnumerator FinishRespawn()
    {
        if (holdDarkSeconds > 0f) yield return new WaitForSeconds(holdDarkSeconds);

        float giveUpAt = Time.time + maxWaitHeadTrackedSeconds;
        while (!HeadTracked() && Time.time < giveUpAt) yield return null;
        if (locomotion != null && locomotion.enabled)
        {
            if (HeadTracked()) locomotion.ResetView();
            // 頭部追蹤一直沒恢復:不強制重設(頭的高度不對會把地面算錯),交給 LizardLocomotion 追蹤恢復後自動重設
            else Log("頭部追蹤沒恢復,這次不在暗中重設視角");
        }

        if (deathEffect != null) deathEffect.Hide();
        RestoreMainGuide();
        respawnRoutine = null;

        // 重生點在地洞裡 → 直接重新倒數(音樂從頭);不在 → 等走進地洞
        state = State.NotStarted;
        if (player != null && InCave(player.position)) StartCountdown();
    }

    // 和 LizardLocomotion.HeadTracked 同樣的判斷:有頭盔,而且頭的真實高度(TrackingSpace 本地)超過 0.5 公尺
    static bool HeadTracked()
    {
        if (OVRManager.instance != null && !OVRManager.isHmdPresent) return false;
        var rig = GuideRigUtil.FindRig();
        var head = rig != null ? rig.centerEyeAnchor : null;
        return head != null && head.localPosition.y > 0.5f;
    }

    // 死亡時被別的系統(選單)傳走:不傳送,體溫重設,等再次進洞
    void ExternalRestart()
    {
        if (deathGuide != null && deathGuide.IsRunning) deathGuide.Stop();
        ClearDeathControls();
        if (deathEffect != null) deathEffect.Hide();
        RestoreMainGuide();
        if (locomotion != null) locomotion.ResetMotion();
        state = State.NotStarted;
        Log("死亡時被選單重來,體溫重設,等再次進入地洞");
        onRespawned?.Invoke();
    }

    // 移動、舌頭、轉向、震動、體溫回到死亡前;畫面和主引導另外處理
    void ClearDeathControls()
    {
        if (tongue != null) { tongue.DropCaught(); tongue.ReleaseOverride(this); }
        if (stickTurn != null) stickTurn.enabled = stickTurnWasEnabled;
        StopHaptic();
        temperature = startTemperature;
        elapsed = 0f;
        tickTimer = 0f;
    }

    // ---------- 主引導字幕 ----------

    void HideMainGuide()
    {
        // 主引導停用:OnDisable 退訂 GuideEvents(收不到右搖桿的「繼續」),Update 不跑(不會自動前進、不跑提示計時)
        mainGuideSaved = false;
        if (mainGuide != null)
        {
            mainGuideSaved = true;
            mainGuideWasEnabled = mainGuide.enabled;
            mainGuideWasRunning = mainGuide.IsRunning;
            mainGuideStep = mainGuide.StepIndex;
            mainGuideWasCompleting = mainGuide.IsShowingCompleteLine;
            mainGuide.enabled = false;
            Log($"主引導暫停(第 {mainGuideStep + 1} 步,{(mainGuideWasRunning ? "進行中" : "沒在跑")})");
        }

        if (hideObjects != null)
        {
            hideObjectsWereActive = new bool[hideObjects.Length];
            for (int i = 0; i < hideObjects.Length; i++)
            {
                if (hideObjects[i] == null) continue;
                hideObjectsWereActive[i] = hideObjects[i].activeSelf;
                hideObjects[i].SetActive(false);
            }
        }
        if (hideSubtitles != null && SubtitlePanelField != null)
        {
            hiddenPanels = new RectTransform[hideSubtitles.Length];
            hiddenPanelsWereActive = new bool[hideSubtitles.Length];
            for (int i = 0; i < hideSubtitles.Length; i++)
            {
                var sub = hideSubtitles[i];
                if (sub == null) continue;
                var panel = SubtitlePanelField.GetValue(sub) as RectTransform;
                // 先關元件(不再收到顯示更新),再關面板
                sub.enabled = false;
                if (panel == null) continue;
                hiddenPanels[i] = panel;
                hiddenPanelsWereActive[i] = panel.gameObject.activeSelf;
                panel.gameObject.SetActive(false);
            }
        }
    }

    void RestoreMainGuide()
    {
        if (hideObjects != null && hideObjectsWereActive != null)
            for (int i = 0; i < hideObjects.Length && i < hideObjectsWereActive.Length; i++)
                if (hideObjects[i] != null) hideObjects[i].SetActive(hideObjectsWereActive[i]);
        hideObjectsWereActive = null;

        if (hideSubtitles != null)
            for (int i = 0; i < hideSubtitles.Length; i++)
            {
                if (hideSubtitles[i] == null) continue;
                if (hiddenPanels != null && i < hiddenPanels.Length && hiddenPanels[i] != null)
                    hiddenPanels[i].gameObject.SetActive(hiddenPanelsWereActive[i]);
                hideSubtitles[i].enabled = true;
            }
        hiddenPanels = null;
        hiddenPanelsWereActive = null;

        // 主引導最後恢復(字幕已經重新訂閱,JumpTo 的顯示更新才收得到)
        if (mainGuideSaved && mainGuide != null)
        {
            mainGuideSaved = false;
            mainGuide.enabled = mainGuideWasEnabled;
            if (mainGuideWasEnabled && mainGuideWasRunning && !mainGuideWasCompleting && mainGuideStep >= 0)
            {
                // 回到死亡前那一句(從第 1 頁重新顯示,計時重算),之後照原本流程
                mainGuide.JumpTo(mainGuideStep);
                Log($"主引導恢復,回到第 {mainGuideStep + 1} 步");
            }
            // 死亡時正在顯示完成句 / 完成後停頓:那一步已經完成,重新啟用後由 GuideRunner 自己接著進下一步
            else Log("主引導恢復");
        }
    }

    // ---------- 震動 ----------

    void Buzz()
    {
        StopHaptic();
        hapticRoutine = StartCoroutine(HapticPulse());
    }

    IEnumerator HapticPulse()
    {
        OVRInput.SetControllerVibration(hapticFrequency, hapticAmplitude, OVRInput.Controller.LTouch);
        yield return new WaitForSecondsRealtime(hapticSeconds);   // 選單暫停(timeScale 0)時也要停得下來
        OVRInput.SetControllerVibration(0f, 0f, OVRInput.Controller.LTouch);
        hapticRoutine = null;
    }

    void StopHaptic()
    {
        if (hapticRoutine != null) { StopCoroutine(hapticRoutine); hapticRoutine = null; }
        OVRInput.SetControllerVibration(0f, 0f, OVRInput.Controller.LTouch);
    }

    void Log(string msg)
    {
        if (logEvents) Debug.Log("[CaveCold] " + msg, this);
    }
}
