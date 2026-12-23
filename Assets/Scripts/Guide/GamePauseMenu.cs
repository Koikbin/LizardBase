using System.Collections;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.SceneManagement;

// 暫停選單(伸手碰的按鈕,和「繼續」「噴射」同一種操作)。
// 打開:左手 ≡(OVRInput.Button.Start)、頭盔失去焦點(按 Meta 鍵 / 拿下頭盔)。回來時維持暫停,玩家自己按「繼續遊戲」。
//       Editor 裡另外可以按鍵盤 P(Meta XR Simulator 沒有 ≡ 時測試用)。
// 暫停時:Time.timeScale = 0、AudioListener.pause、頭周圍的半透明暗色球、選單浮在正前方(用真實時間跟著頭)。
//         暫停中關掉會被按鍵觸發的元件(右手搖桿繼續、AntShootMode、ExpansionInput、HandCalibration…),
//         並先藏起遊戲裡原本的伸手按鈕(繼續、噴射、重來…),繼續遊戲時照原狀恢復。
// 選項(各場景在 Inspector 勾選要顯示哪些;要載入的場景不在 App 裡就不顯示):
//   繼續遊戲 / 回到這一關開頭(重新載入目前場景,從 GameProgress.CurrentCheckpoint 開始)
//   重新開始(回到實驗室第一步,要碰兩次才確認)/ 跳過實驗室訓練(換到場景1)
// 死掉(被天敵抓到、掉進深淵):關掉 StageManager(它自己的死掉選單在場景1 看不見,也會搶右手 A),
//   改開這個選單,只有「回到這一關開頭」「重新開始」。不改 StageManager 的程式。
[DefaultExecutionOrder(-100)]   // 比 HandCalibration 等元件早:同一幀按 ≡ 時先把它們關掉,避免同時觸發
public class GamePauseMenu : MonoBehaviour
{
    public static bool IsPaused { get; private set; }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics() { IsPaused = false; }

    [Header("選項")]
    public bool showResume = true;
    [Tooltip("回到這一關開頭(重新載入目前場景)。實驗室不顯示(和重新開始一樣)")]
    public bool showRestartLevel = true;
    public bool showRestartGame = true;
    [Tooltip("只在實驗室顯示")]
    public bool showSkipLab = false;
    public string labScenePath = "Assets/NOVA/實驗室/實驗室.unity";
    public string scene1Path = "Assets/NOVA/太空/Scenes/場景1.0.unity";

    [Header("文字")]
    public string pauseTitle = "暫停";
    public string heronDeathTitle = "被大笨鳥吃掉了……";
    public string abyssDeathTitle = "掉進深淵了……";
    public string resumeLabel = "繼續遊戲";
    public string restartLevelLabel = "重新開始此關";
    public string restartGameLabel = "重新開始";
    public string restartConfirmLabel = "確認離開";
    public string skipLabLabel = "跳過訓練";
    [Tooltip("「重新開始」碰第一次後,幾秒內要再碰一次才算確認")]
    public float confirmSeconds = 3f;

    [Header("開關")]
    public bool openWithMenuButton = true;
    [Tooltip("頭盔失去焦點(按 Meta 鍵、拿下頭盔)時自動打開")]
    public bool pauseOnFocusLoss = true;
    [Tooltip("Editor 裡也用 OnApplicationFocus 自動暫停(點到 Simulator 視窗也會暫停,預設關)")]
    public bool focusLossInEditor = false;
    [Tooltip("場景開始後幾秒內不理會失去焦點的事件(App 剛開時系統可能送出失焦,避免一開就是暫停)")]
    [Min(0f)] public float ignoreFocusLossSeconds = 2f;

    [Header("死掉")]
    public bool handleDeath = true;
    [Tooltip("被天敵抓到後幾秒打開(先讓玩家看到被咬)")]
    public float heronDeathDelay = 1.5f;

    [Header("外觀(實際公尺,自動乘 rig 縮放)")]
    [Tooltip("暗色球材質(Assets/Scripts/Guide/Materials/PauseDim.mat)")]
    public Material dimMaterial;
    [Tooltip("暗色球半徑")]
    public float dimRadiusMeters = 1f;
    [Tooltip("選單在頭前方幾公尺(要伸手碰得到)")]
    public float menuForwardMeters = 0.4f;
    [Tooltip("選單中心比眼睛低幾公尺")]
    public float menuBelowEyeMeters = 0.12f;
    public Vector2 buttonSizeMeters = new Vector2(0.24f, 0.06f);
    [Tooltip("按鈕上下間隔")]
    public float buttonSpacingMeters = 0.08f;
    public TMP_FontAsset font;
    public Color buttonColor = new Color(0.1f, 0.45f, 0.65f, 0.95f);
    public Color confirmColor = new Color(0.9f, 0.3f, 0.2f, 0.95f);
    [Tooltip("頭轉超過幾度,選單才慢慢跟上")]
    public float followAngleDegrees = 25f;

    [Header("暫停中關掉的元件(會自動加上場景裡的 GuideContinueInput、AntShootMode、ExpansionInput、HandCalibration、GuideExpansionRelay)")]
    public List<Behaviour> disableWhilePaused = new List<Behaviour>();

    [Header("玩家(留空 = 從 OVRCameraRig 讀)")]
    public OVRCameraRig rig;

    const string EvResume = "pause_resume", EvLevel = "pause_restart_level", EvGame = "pause_restart_game", EvSkip = "pause_skip_lab", EvQuit = "pause_quit_game";
    const string FontPath = "Assets/Fonts/NotoSansTC SDF.asset";

    Transform root;          // 選單(按鈕、標題)
    Transform dim;           // 暗色球
    TextMeshProUGUI title;
    readonly Dictionary<string, GuidePokeButton> buttons = new Dictionary<string, GuidePokeButton>();
    readonly List<(Behaviour b, bool was)> disabled = new List<(Behaviour, bool)>();
    readonly List<(GameObject go, bool was)> hidden = new List<(GameObject, bool)>();
    bool isDeath;
    bool isEnding;   // 遊戲結束(任務成功)選單:只有「再玩一次」「離開遊戲」
    float confirmUntil = -1f;
    float yaw, yawVel; bool placed; bool following;
    float heronDeathAt = -1f;
    bool deathHandled;

    void Reset()
    {
#if UNITY_EDITOR
        if (font == null) font = UnityEditor.AssetDatabase.LoadAssetAtPath<TMP_FontAsset>(FontPath);
        if (dimMaterial == null) dimMaterial = UnityEditor.AssetDatabase.LoadAssetAtPath<Material>("Assets/Scripts/Guide/Materials/PauseDim.mat");
#endif
    }

    float sceneStartRealtime;

    void Awake()
    {
        sceneStartRealtime = Time.realtimeSinceStartup;
        IsPaused = false;
        Time.timeScale = 1f;
        AudioListener.pause = false;
#if UNITY_EDITOR
        if (font == null) font = UnityEditor.AssetDatabase.LoadAssetAtPath<TMP_FontAsset>(FontPath);
#endif
    }

    void OnEnable()
    {
        GuideEvents.Raised += OnEvent;
        HeronThreat.OnPlayerCaught += OnHeronCaught;
        OVRManager.InputFocusLost += OnFocusLost;
        OVRManager.HMDUnmounted += OnFocusLost;
    }

    void OnDisable()
    {
        GuideEvents.Raised -= OnEvent;
        HeronThreat.OnPlayerCaught -= OnHeronCaught;
        OVRManager.InputFocusLost -= OnFocusLost;
        OVRManager.HMDUnmounted -= OnFocusLost;
    }

    void OnDestroy()
    {
        // 離開場景時不要把遊戲留在暫停狀態
        if (IsPaused) { Time.timeScale = 1f; AudioListener.pause = false; IsPaused = false; }
    }

    // ---------- 打開 / 關閉 ----------

    void Update()
    {
        if (GuideSceneTransition.IsTransitioning) return;

        bool menuButton = openWithMenuButton && OVRInput.GetDown(OVRInput.Button.Start);
#if UNITY_EDITOR
        var kb = UnityEngine.InputSystem.Keyboard.current;
        if (kb != null && kb.pKey.wasPressedThisFrame) menuButton = true;
#endif
        if (menuButton)
        {
            if (!IsPaused) Open(false, pauseTitle);
            else if (!isDeath) Close();
        }

        if (handleDeath && !deathHandled)
        {
            if (heronDeathAt > 0f && Time.time >= heronDeathAt) { heronDeathAt = -1f; OpenDeath(heronDeathTitle); }
            var sm = StageManager.Instance;
            if (sm != null && sm.CurrentStage == StageManager.Stage.GameOver) OpenDeath(abyssDeathTitle);
        }

        if (confirmUntil > 0f && Time.unscaledTime >= confirmUntil) ResetConfirm();
    }

    void LateUpdate()
    {
        if (IsPaused) Follow(false);
    }

    void OnHeronCaught()
    {
        if (!handleDeath || deathHandled) return;
        // StageManager 自己會在幾秒後開看不見的死掉選單並搶右手 A,先把它關掉
        var sm = StageManager.Instance != null ? StageManager.Instance : FindFirstObjectByType<StageManager>();
        if (sm != null) sm.enabled = false;
        heronDeathAt = Time.time + heronDeathDelay;
    }

    void OnFocusLost()
    {
        if (!pauseOnFocusLoss || IsPaused || GuideSceneTransition.IsTransitioning) return;
        if (Time.realtimeSinceStartup - sceneStartRealtime < ignoreFocusLossSeconds)
        {
            Debug.Log("[Pause] 場景剛開始,忽略失去焦點的事件");
            return;
        }
        Open(false, pauseTitle);
    }

    void OnApplicationFocus(bool focus)
    {
        if (!focus && (focusLossInEditor || !Application.isEditor)) OnFocusLost();
    }

    void OnApplicationPause(bool paused)
    {
        if (paused && (focusLossInEditor || !Application.isEditor)) OnFocusLost();
    }

    void OpenDeath(string heading)
    {
        deathHandled = true;
        var sm = FindFirstObjectByType<StageManager>();
        if (sm != null) sm.enabled = false;
        if (IsPaused) CloseSilently();
        Open(true, heading);
    }

    public void Open(bool death, string heading)
    {
        if (IsPaused || GuideSceneTransition.IsTransitioning) return;
        EnsureBuilt();
        IsPaused = true;
        isDeath = death;
        Time.timeScale = 0f;
        AudioListener.pause = true;
        DisableInputs();
        HideGameButtons();

        title.text = heading;
        SetVisible(EvResume, !death && showResume);
        SetVisible(EvLevel, showRestartLevel);
        SetVisible(EvGame, showRestartGame && GuideSceneTransition.CanLoad(labScenePath));
        SetVisible(EvSkip, !death && showSkipLab && GuideSceneTransition.CanLoad(scene1Path));
        SetVisible(EvQuit, false);
        isEnding = false;
        ResetConfirm();
        Layout();

        placed = false;
        root.gameObject.SetActive(true);
        dim.gameObject.SetActive(true);
        Follow(true);
        Debug.Log("[Pause] 打開選單:" + heading);
    }

    public void Close()
    {
        if (!IsPaused || isDeath) return;
        CloseSilently();
        Debug.Log("[Pause] 繼續遊戲");
    }

    void CloseSilently()
    {
        IsPaused = false;
        Time.timeScale = 1f;
        AudioListener.pause = false;
        if (root != null) root.gameObject.SetActive(false);
        if (dim != null) dim.gameObject.SetActive(false);
        RestoreGameButtons();
        StartCoroutine(RestoreInputsNextFrame());   // 下一幀才恢復:避免同一幀的 ≡ 又被 HandCalibration 讀到
    }

    // ---------- 選項 ----------

    [Header("遊戲結束選單(任務成功後)")]
    public string endingRestartLabel = "再玩一次";
    public string quitLabel = "離開遊戲";

    /// 2026-12-23 使用者:任務成功、恭喜完就遊戲結束,跳出「再玩一次 / 離開遊戲」
    public void OpenEnding(string heading)
    {
        if (IsPaused) CloseSilently();
        Open(true, heading);
        if (!IsPaused) return;
        isEnding = true;
        SetVisible(EvLevel, false);
        SetVisible(EvGame, GuideSceneTransition.CanLoad(labScenePath));
        SetVisible(EvQuit, true);
        if (buttons.TryGetValue(EvGame, out var b)) b.SetLabel(endingRestartLabel);
        Layout();
    }

    void OnEvent(string e)
    {
        if (!IsPaused) return;
        if (isEnding)
        {
            if (e == EvGame) Load(labScenePath, null, "再玩一次");
            else if (e == EvQuit)
            {
                Debug.Log("[Pause] 離開遊戲");
#if UNITY_EDITOR
                UnityEditor.EditorApplication.isPlaying = false;
#else
                Application.Quit();
#endif
            }
            return;
        }
        switch (e)
        {
            case EvResume: Close(); break;
            case EvLevel: Load(SceneManager.GetActiveScene().path, GameProgress.CurrentCheckpoint, "回到這一關開頭"); break;
            case EvGame:
                if (confirmUntil < 0f)
                {
                    confirmUntil = Time.unscaledTime + confirmSeconds;
                    if (buttons.TryGetValue(EvGame, out var b)) { b.SetLabel(restartConfirmLabel); b.normalColor = confirmColor; }
                }
                else Load(labScenePath, null, "重新開始");
                break;
            case EvSkip: GameProgress.SkippedLab = true; Load(scene1Path, null, "跳過實驗室訓練"); break;
        }
    }

    void ResetConfirm()
    {
        confirmUntil = -1f;
        if (buttons.TryGetValue(EvGame, out var b)) { b.SetLabel(restartGameLabel); b.normalColor = buttonColor; }
    }

    void Load(string scenePath, string checkpoint, string why)
    {
        if (!GuideSceneTransition.CanLoad(scenePath)) { Debug.LogWarning($"[Pause] {scenePath} 不在 App 裡,無法{why}"); return; }
        Debug.Log($"[Pause] {why} → {scenePath}" + (string.IsNullOrEmpty(checkpoint) ? "" : $"(起點 {checkpoint})"));
        GameProgress.PendingCheckpoint = checkpoint;
        IsPaused = false;
        if (root != null) root.gameObject.SetActive(false);
        // 暗色球留著,接著淡出到黑
        StartCoroutine(GuideSceneTransition.FadeOutAndLoad(scenePath));
    }

    // ---------- 暫停中擋住按鍵 / 藏起遊戲按鈕 ----------

    void DisableInputs()
    {
        disabled.Clear();
        var list = new List<Behaviour>(disableWhilePaused);
        list.AddRange(FindObjectsByType<GuideContinueInput>(FindObjectsSortMode.None));
        list.AddRange(FindObjectsByType<AntShootMode>(FindObjectsSortMode.None));
        list.AddRange(FindObjectsByType<ExpansionInput>(FindObjectsSortMode.None));
        list.AddRange(FindObjectsByType<HandCalibration>(FindObjectsSortMode.None));
        list.AddRange(FindObjectsByType<GuideExpansionRelay>(FindObjectsSortMode.None));
        foreach (var b in list)
        {
            if (b == null || disabled.Exists(x => x.b == b)) continue;
            disabled.Add((b, b.enabled));
            b.enabled = false;
        }
    }

    IEnumerator RestoreInputsNextFrame()
    {
        yield return null;
        if (IsPaused) yield break;
        foreach (var (b, was) in disabled) if (b != null) b.enabled = was;
        disabled.Clear();
    }

    void HideGameButtons()
    {
        hidden.Clear();
        foreach (var btn in FindObjectsByType<GuidePokeButton>(FindObjectsInactive.Exclude, FindObjectsSortMode.None))
        {
            if (root != null && btn.transform.IsChildOf(root)) continue;
            hidden.Add((btn.gameObject, btn.gameObject.activeSelf));
            btn.gameObject.SetActive(false);
        }
    }

    void RestoreGameButtons()
    {
        foreach (var (go, was) in hidden) if (go != null) go.SetActive(was);
        hidden.Clear();
    }

    // ---------- 建立外觀 ----------

    Transform Space()
    {
        if (rig == null) rig = GuideRigUtil.FindRig();
        return GuideRigUtil.ResolveTrackingSpace(null, rig);
    }

    void EnsureBuilt()
    {
        if (root != null) return;
        var space = Space();

        dim = GameObject.CreatePrimitive(PrimitiveType.Sphere).transform;
        dim.name = "暫停暗色球";
        Destroy(dim.GetComponent<Collider>());
        dim.SetParent(space, false);
        dim.localScale = Vector3.one * (dimRadiusMeters * 2f);
        var mr = dim.GetComponent<MeshRenderer>();
        mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        mr.receiveShadows = false;
        if (dimMaterial != null) mr.sharedMaterial = dimMaterial;
        else Debug.LogWarning("[Pause] 沒有指定暗色球材質(PauseDim.mat)", this);
        dim.gameObject.SetActive(false);

        root = new GameObject("暫停選單").transform;
        root.SetParent(space, false);

        // 標題
        var canvasGo = new GameObject("標題", typeof(RectTransform));
        canvasGo.layer = 5;
        var crt = (RectTransform)canvasGo.transform;
        crt.SetParent(root, false);
        canvasGo.AddComponent<Canvas>().renderMode = RenderMode.WorldSpace;
        crt.sizeDelta = new Vector2(400f, 80f);                  // 1 單位 = 1 公釐
        crt.localScale = Vector3.one * 0.001f;
        var textGo = new GameObject("文字", typeof(RectTransform));
        textGo.layer = 5;
        var trt = (RectTransform)textGo.transform;
        trt.SetParent(crt, false);
        trt.anchorMin = Vector2.zero; trt.anchorMax = Vector2.one; trt.offsetMin = trt.offsetMax = Vector2.zero;
        title = textGo.AddComponent<TextMeshProUGUI>();
        if (font != null) title.font = font;
        title.alignment = TextAlignmentOptions.Center;
        title.enableAutoSizing = true; title.fontSizeMin = 10f; title.fontSizeMax = 40f;
        title.fontStyle = FontStyles.Bold;
        title.raycastTarget = false;

        AddButton(EvResume, resumeLabel);
        AddButton(EvLevel, restartLevelLabel);
        AddButton(EvGame, restartGameLabel);
        AddButton(EvSkip, skipLabLabel);
        AddButton(EvQuit, quitLabel);
        root.gameObject.SetActive(false);
    }

    void AddButton(string ev, string text)
    {
        var go = new GameObject(text);
        go.SetActive(false);                       // 先設好欄位,啟用時 GuidePokeButton.Awake 才建外觀
        go.transform.SetParent(root, false);
        var b = go.AddComponent<GuidePokeButton>();
        b.eventName = ev;
        b.label = text;
        b.font = font;
        b.runner = null;
        b.placement = GuidePokeButton.Placement.Manual;
        b.sizeMeters = buttonSizeMeters;
        b.touchRadiusMeters = Mathf.Min(buttonSizeMeters.x, buttonSizeMeters.y) * 0.75f;
        b.normalColor = buttonColor;
        b.useUnscaledTime = true;
        b.showTouchHint = false;                   // 暫停選單不顯示「伸手碰這裡 ▼」
        buttons[ev] = b;
    }

    void SetVisible(string ev, bool on)
    {
        if (buttons.TryGetValue(ev, out var b)) b.gameObject.SetActive(on);
    }

    // 顯示中的按鈕由上往下排,標題在最上面(單位:實際公尺,在 TrackingSpace 底下)
    void Layout()
    {
        var shown = new List<GuidePokeButton>();
        foreach (var ev in new[] { EvResume, EvLevel, EvGame, EvSkip })
            if (buttons.TryGetValue(ev, out var b) && b.gameObject.activeSelf) shown.Add(b);
        float top = (shown.Count - 1) * buttonSpacingMeters * 0.5f;
        for (int i = 0; i < shown.Count; i++)
        {
            shown[i].transform.localPosition = new Vector3(0f, top - i * buttonSpacingMeters, 0f);
            shown[i].transform.localRotation = Quaternion.identity;
        }
        title.transform.parent.localPosition = new Vector3(0f, top + buttonSpacingMeters, 0f);
    }

    // 選單跟著頭(真實時間):頭轉超過 followAngleDegrees 才慢慢跟上;暗色球一直以頭為中心
    void Follow(bool snap)
    {
        var space = Space();
        var head = GuideRigUtil.ResolveHead(null, rig);
        if (head == null || root == null) return;
        Vector3 headLocal = GuideRigUtil.ToLocal(space, head.position);
        float headYaw = GuideRigUtil.LocalYaw(head, space);
        dim.localPosition = headLocal;

        if (snap || !placed) { yaw = headYaw; yawVel = 0f; placed = true; following = false; }
        else
        {
            float diff = Mathf.Abs(Mathf.DeltaAngle(yaw, headYaw));
            if (diff > followAngleDegrees) following = true;
            if (following && diff < 2f) following = false;
            if (following) yaw = Mathf.SmoothDampAngle(yaw, headYaw, ref yawVel, 0.3f, Mathf.Infinity, Time.unscaledDeltaTime);
        }
        Quaternion rot = Quaternion.Euler(0f, yaw, 0f);
        root.localPosition = headLocal + rot * new Vector3(0f, -menuBelowEyeMeters, menuForwardMeters);
        root.localRotation = rot;   // 按鈕正面朝玩家(Canvas +Z 朝外)
    }
}
