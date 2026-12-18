using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;

// 場景1 的任務選單(新流程)。
//   1. 從火箭內出發 → 爬下斜坡(離開起點 Exit Rocket Meters)→ 直接開始第一關 First Level Id(叢林吃螞蟻,不用選)
//   2. 之後的選單是傳送門按鈕(水晶洞 = 地洞 / 實驗室 = 拿取 USB),選了 → 依序顯示那一關的說明面板(InfoPanel,按「開始」)→ 淡出 → 傳送到那一關的起點 → 淡入 → 說那一關的目標
//   3. 達成完成條件(吃幾隻螞蟻、喝幾顆水珠、收到某個事件、走進某個範圍,有設定的全部都要達成)
//      → 記成完成、說完成句、那一關末端的傳送門出現
//   4. 走進傳送門 → 還有沒完成的任務:跳出那些任務的按鈕(同 2)
//                 → 全部完成:傳送回火箭 →「回報太空艙」→ 淡出 → 回到實驗室(訓練基地)顯示任務成功
//
// 台詞用主引導(Runner,場景1 的 AIGuide_Scene1)播放:每句在執行時產生一份只有一步的台詞資料(和 MissionEndSequence 同樣做法),
//   所以沼澤、地洞死亡時「暫停主引導、之後恢復」照常運作。主引導原本的台詞(Scene1GuideScript)不再自動播放。
//
// 完成狀態是靜態的(換場景還在):天敵關血量歸零會重新載入場景1、暫停選單「回到這一關開頭」也是重新載入,
//   重新載入後直接回到進行中的那一關,不會再跳選單。實驗室開場(LabMissionSuccess)會清掉狀態。
public class MissionHub : MonoBehaviour
{
    // ---------- 跨場景狀態 ----------
    public static readonly HashSet<string> Completed = new HashSet<string>();
    public static string CurrentLevel;      // 進行中的關卡 id;空的 = 在選單
    public static bool MissionComplete;     // 回報太空艙了 → 實驗室顯示任務成功

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics() => ResetMission();

    public static void ResetMission()
    {
        Completed.Clear();
        CurrentLevel = null;
        MissionComplete = false;
    }

    [Serializable]
    public class Level
    {
        [Tooltip("關卡代號(forest / cave / usb),選單按鈕的事件 = mission_choose_ + 代號")]
        public string id = "forest";
        public string displayName = "森林";
        [Tooltip("選單上的按鈕(場景裡預先建好、先停用)")]
        public GuidePokeButton button;
        [Tooltip("開始前依序顯示的說明面板")]
        public InfoPanel[] panels;
        [Tooltip("傳送到這裡(位置 + 水平方向)")]
        public Transform start;
        [Tooltip("LevelCheckpoints 的起點名稱(暫停選單「回到這一關開頭」用)。空的 = 不改")]
        public string checkpointName;
        [TextArea(1, 4)] public string startLine;

        [Header("關卡前的練習(看完說明面板後,不能移動,只能照指示練習)")]
        [Tooltip("說明面板和練習期間打開的物件(例如眼前一排走過去的練習螞蟻 LabAntConveyor),練習完關掉")]
        public GameObject trainingProps;
        [Tooltip("練習要吃掉幾隻螞蟻。0 = 沒有練習,看完面板直接開始")]
        [Min(0)] public int trainingAntGoal;
        [TextArea(1, 4)] public string trainingLine;
        [TextArea(1, 4)] public string trainingDoneLine;

        [Header("完成條件(有設定的全部都要達成)")]
        [Min(0)] public int antGoal;
        [Min(0)] public int waterGoal;
        [Tooltip("收到這個引導事件(例如 drive_eaten)")]
        public string completeEvent;
        [Tooltip("腳底走進這個範圍(例如地洞出口)")]
        public GameZone completeZone;
        [TextArea(1, 4)] public string completeLine;

        [Header("傳送門(完成後出現)")]
        public GameObject portal;
        public GameZone portalZone;
    }

    [Header("關卡")]
    public List<Level> levels = new List<Level>();

    [Header("引導")]
    [Tooltip("播放台詞的引導(場景1 的 AIGuide_Scene1)。開始時會關掉它原本的自動播放")]
    public GuideRunner runner;
    public LevelCheckpoints checkpoints;

    [Header("開場")]
    [Tooltip("火箭內的起點(最後傳送門也傳回這裡)")]
    public Transform rocketSpawn;
    [Tooltip("離開起點這麼遠(實際公尺)才跳出選單")]
    public float exitRocketMeters = 1.2f;
    [Tooltip("太空艙的斜坡(碰撞體的物件)。有填的話,要等玩家離開斜坡、站到地面上才算爬出太空艙(只看距離會在斜坡中間就被傳走)")]
    public Transform rocketRamp;
    [Tooltip("站到地面後要穩定幾秒才開始簡報")]
    [Min(0f)] public float groundedSeconds = 0.5f;
    [Tooltip("爬到地面後的任務簡報(|| 分頁,玩家碰「繼續」翻頁;簡報時不能移動)。留空 = 不簡報,直接開始第一關")]
    [TextArea(2, 6)] public string briefingLine = "首先　我們要前往森林\n蒐集水珠和螞蟻樣本||蒐集完畢後　還要探索岩石洞穴\n並收回人類遺落的 USB\n這兩個任務的順序可以自由選擇||三個任務都完成後　就可以返回基地\n準備好了嗎？出發去森林！";
    [Tooltip("離開火箭後直接開始的關卡代號,不跳選單。空的 = 一開始就跳選單")]
    public string firstLevelId = "forest";
    [TextArea(1, 4)] public string arriveLine = "你已經抵達 Nova7 星球\n爬下斜坡　離開太空艙";
    [TextArea(1, 4)] public string firstMenuLine = "選擇你要先進行的任務\n三個任務都要完成";
    [TextArea(1, 4)] public string nextMenuLine = "選擇下一個任務";
    [TextArea(1, 4)] public string menuInstruction = "伸手碰一下你要的任務";
    [TextArea(1, 4)] public string panelInstruction = "看完說明後　碰「開始」";
    [Tooltip("森林關的進度,{0}/{1} 螞蟻、{2}/{3} 水珠。只顯示有設定的那一項")]
    public string antProgressFormat = "螞蟻 {0}/{1}";
    [Tooltip("關卡開始的任務字幕顯示幾秒後收起,玩的時候不擋視線(0 = 一直顯示)")]
    [Min(0f)] public float levelLineSeconds = 8f;
    [Tooltip("收起後吃到螞蟻、水珠時,字幕(任務名稱+進度)再出現幾秒")]
    [Min(0f)] public float progressPopupSeconds = 3f;
    public string waterProgressFormat = "水珠 {0}/{1}";

    [Header("完成")]
    [Tooltip("完成一關時說的話,{0} = 關卡名稱。空的 = 用各關自己的 Complete Line")]
    [TextArea(1, 4)] public string completeFormat = "你成功完成{0}任務了！\n請移動到傳送門";
    [Tooltip("完成後指向傳送門的箭頭(目標上方 + 視野邊緣)")]
    public GuideTargetArrows portalArrows;

    [Header("森林的螞蟻(開場時補到這麼多隻,散在森林起點附近)")]
    [Min(0)] public int forestAntTotal = 20;
    [Tooltip("螞蟻散布的中心。留空 = 森林關的起點")]
    public Transform antSpawnCenter;
    [Tooltip("散布半徑(世界公尺;玩家 0.25 倍大,1 ≈ 實際 4 公尺)")]
    public float antSpawnRadius = 2f;

    [Header("結束")]
    [TextArea(1, 4)] public string reportLine = "回報太空艙\n三個任務全部完成！";
    public float reportSeconds = 4f;
    public string labScenePath = "Assets/NOVA/實驗室/實驗室.unity";

    [Header("選單按鈕排列(實際公尺)")]
    [Tooltip("任務按鈕比眼睛低幾公尺(實際公尺)。玩家趴在地上,太低會埋進地裡")]
    public float menuButtonBelowEyeMeters = 0.15f;
    public float buttonSpacingMeters = 0.2f;

    [Header("傳送")]
    public float fadeSeconds = 0.6f;
    public float holdDarkSeconds = 0.3f;

    public bool logEvents = true;

    Transform player;
    CharacterController controller;
    LizardLocomotion locomotion;
    TongueTrigger tongue;
    Transform head;

    Level active;                 // 進行中的關卡
    bool activeDone;
    int antStart;
    int waterCount;
    bool eventSeen;
    bool menuOpen;
    Level menuPortal;             // 在哪個傳送門開的選單(離開範圍就收起來);null = 開場選單
    bool busy;                    // 面板 / 傳送 / 結束中
    readonly List<GuideScript> created = new List<GuideScript>();

    const string ChoosePrefix = "mission_choose_";

    Level Find(string id) => levels.Find(l => l != null && l.id == id);
    bool AllDone => levels.TrueForAll(l => l == null || Completed.Contains(l.id));

    void Awake()
    {
        if (runner != null) runner.playOnStart = false;   // 不播 Scene1GuideScript(舊的直線流程)
        locomotion = FindFirstObjectByType<LizardLocomotion>();
        if (locomotion != null) { player = locomotion.transform; controller = player.GetComponent<CharacterController>(); }
        tongue = FindFirstObjectByType<TongueTrigger>();
        if (checkpoints == null) checkpoints = FindFirstObjectByType<LevelCheckpoints>();
        foreach (var l in levels)
        {
            if (l == null) continue;
            if (l.button != null) { l.button.eventName = ChoosePrefix + l.id; l.button.gameObject.SetActive(false); }
            if (l.portal != null) l.portal.SetActive(false);
        }
    }

    void OnEnable()
    {
        GuideEvents.Raised += OnGuideEvent;
        TongueFood.AnyEaten += OnFoodEaten;
    }

    void OnDisable()
    {
        GuideEvents.Raised -= OnGuideEvent;
        TongueFood.AnyEaten -= OnFoodEaten;
    }

    void OnDestroy()
    {
        foreach (var s in created) if (s != null) Destroy(s);
    }

    IEnumerator Start()
    {
        head = GuideRigUtil.ResolveHead(null, GuideRigUtil.FindRig());
        SpawnForestAnts();

        // 重新載入(天敵關死掉、回到這一關開頭):直接回到進行中的關卡
        var current = string.IsNullOrEmpty(CurrentLevel) ? null : Find(CurrentLevel);
        if (current != null)
        {
            yield return new WaitForSeconds(1f);
            Log($"重新載入,繼續「{current.displayName}」");
            BeginLevel(current);
            yield break;
        }

        // 第一次進場景1:先爬出太空艙。
        // 剛進場景視角還沒轉正(面向和實驗室最後爬的方向有關),馬上爬會從窄斜坡側邊掉下去:
        // 先鎖住移動,轉正視角後才放開
        if (locomotion == null) locomotion = FindFirstObjectByType<LizardLocomotion>();
        if (locomotion != null && locomotion.MoveBlockedBy == null) locomotion.MoveBlockedBy = ArriveLock;
        yield return new WaitForSeconds(1.5f);
        if (locomotion != null)
        {
            if (HeadTracked()) locomotion.ResetView();
            if (locomotion.MoveBlockedBy == ArriveLock) locomotion.MoveBlockedBy = null;
        }
        if (player != null)
        {
            PlayLine(arriveLine);
            Vector3 from = player.position;
            float onGround = 0f;
            while (true)
            {
                bool far = Horizontal(player.position - from) >= exitRocketMeters * PlayerScale();
                bool grounded = rocketRamp == null || OnGroundOffRamp();
                onGround = far && grounded ? onGround + Time.deltaTime : 0f;
                if (onGround >= (rocketRamp == null ? 0f : groundedSeconds)) break;
                yield return null;
            }
            if (!string.IsNullOrWhiteSpace(briefingLine)) yield return Briefing();
        }
        var first = string.IsNullOrEmpty(firstLevelId) ? null : Find(firstLevelId);
        if (first != null && !Completed.Contains(first.id)) StartCoroutine(ChooseRoutine(first));
        else OpenMenu(null);
    }

    const string BriefingLock = "任務簡報中";
    const string ArriveLock = "剛抵達太空艙";

    // 爬到地面後的任務簡報:不能移動,碰「繼續」翻完所有頁
    IEnumerator Briefing()
    {
        if (locomotion == null) locomotion = FindFirstObjectByType<LizardLocomotion>();
        if (locomotion != null && locomotion.MoveBlockedBy == null) locomotion.MoveBlockedBy = BriefingLock;
        PlayLine(briefingLine.Replace("\\n", "\n"), "", true);
        while (runner != null && runner.IsRunning && !runner.IsFinished) yield return null;
        if (locomotion != null && locomotion.MoveBlockedBy == BriefingLock) locomotion.MoveBlockedBy = null;
    }

    // 玩家腳下(往下打射線)是地面、不是太空艙斜坡
    bool OnGroundOffRamp()
    {
        float s = PlayerScale();
        var hits = Physics.RaycastAll(player.position + Vector3.up * (0.1f * s), Vector3.down, 0.6f * s, ~(1 << 2), QueryTriggerInteraction.Ignore);
        float best = float.MaxValue; Collider c = null;
        foreach (var h in hits)
        {
            if (h.collider.transform.IsChildOf(player)) continue;
            if (h.distance < best) { best = h.distance; c = h.collider; }
        }
        return c != null && !c.transform.IsChildOf(rocketRamp);
    }

    void Update()
    {
        if (busy || player == null) return;

        // 進行中的關卡:檢查完成條件
        if (active != null && !activeDone)
        {
            UpdateProgress();
            if (IsComplete(active)) CompleteLevel(active);
            else if (hideLineAt > 0f && Time.time >= hideLineAt)
            {
                hideLineAt = -1f;
                if (runner != null && runner.IsRunning) runner.Stop();   // 進度(額外說明)留著,下次出現時還在
            }
        }

        // 傳送門
        foreach (var l in levels)
        {
            if (l == null || l.portal == null || !l.portal.activeSelf || l.portalZone == null) continue;
            bool inside = l.portalZone.Contains(player.position);
            if (inside && !menuOpen) EnterPortal(l);
            else if (!inside && menuOpen && menuPortal == l) CloseMenu(CompleteLineOf(l));
        }
    }

    // ---------- 選單 ----------

    void OpenMenu(Level fromPortal)
    {
        var open = levels.FindAll(l => l != null && !Completed.Contains(l.id));
        if (open.Count == 0) return;
        menuOpen = true;
        menuPortal = fromPortal;
        PlayLine(fromPortal == null ? firstMenuLine : nextMenuLine, menuInstruction);
        float x0 = -(open.Count - 1) * 0.5f * buttonSpacingMeters;
        for (int i = 0; i < open.Count; i++)
        {
            var b = open[i].button;
            if (b == null) continue;
            b.label = open[i].displayName;
            b.SetLabel(open[i].displayName);
            b.sideMeters = x0 + i * buttonSpacingMeters;
            b.belowEyeMeters = menuButtonBelowEyeMeters;
            b.gameObject.SetActive(true);
        }
        Log("跳出任務選單:" + string.Join("、", open.ConvertAll(l => l.displayName)));
    }

    void CloseMenu(string line)
    {
        menuOpen = false;
        menuPortal = null;
        foreach (var l in levels) if (l != null && l.button != null) l.button.gameObject.SetActive(false);
        if (line != null) PlayLine(line);
    }

    void OnGuideEvent(string ev)
    {
        if (active != null && !activeDone && !string.IsNullOrEmpty(active.completeEvent) && ev == active.completeEvent.Trim())
            eventSeen = true;

        if (!menuOpen || busy || !ev.StartsWith(ChoosePrefix)) return;
        var l = Find(ev.Substring(ChoosePrefix.Length));
        if (l == null || Completed.Contains(l.id)) return;
        CloseMenu(null);
        StartCoroutine(ChooseRoutine(l));
    }

    IEnumerator ChooseRoutine(Level l)
    {
        busy = true;
        Log($"前往「{l.displayName}」");
        // 先離開上一關(那一關的傳送門收起來)、傳送到這一關的起點,再在起點看訓練面板
        if (active != null && active.portal != null) active.portal.SetActive(false);
        if (l.start != null) yield return Teleport(l.start);
        if (l.trainingProps != null) l.trainingProps.SetActive(true);
        if (l.panels != null)
        {
            foreach (var p in l.panels)
            {
                if (p == null) continue;
                PlayLine(l.displayName, panelInstruction);
                p.Show();
                yield return null;
                while (p.IsShown) yield return null;
            }
        }
        if (l.trainingAntGoal > 0) yield return Training(l);
        if (l.trainingProps != null) l.trainingProps.SetActive(false);
        busy = false;
        BeginLevel(l);
    }

    const string TrainingLock = "關卡練習中";

    // 看完說明面板後的練習:不能移動,只能照指示(例如吃掉眼前走過的螞蟻)
    IEnumerator Training(Level l)
    {
        if (locomotion != null && locomotion.MoveBlockedBy == null) locomotion.MoveBlockedBy = TrainingLock;
        int start = AntWander.EatenCount;
        PlayLine(l.trainingLine);
        string last = null;
        while (AntWander.EatenCount - start < l.trainingAntGoal)
        {
            string text = string.Format(antProgressFormat, AntWander.EatenCount - start, l.trainingAntGoal);
            if (text != last && runner != null) { runner.SetExtraInstruction(text); last = text; }
            yield return null;
        }
        if (runner != null) runner.SetExtraInstruction(string.Empty);
        Log("練習完成");
        if (!string.IsNullOrWhiteSpace(l.trainingDoneLine)) { PlayLine(l.trainingDoneLine); yield return new WaitForSeconds(2.5f); }
        if (locomotion != null && locomotion.MoveBlockedBy == TrainingLock) locomotion.MoveBlockedBy = null;
    }

    // 森林:場景裡原本只有幾隻螞蟻,開場時複製到 Forest Ant Total 隻,散在森林起點附近的地面上
    void SpawnForestAnts()
    {
        if (forestAntTotal <= 0) return;
        var wild = new List<AntWander>();
        foreach (var a in FindObjectsByType<AntWander>(FindObjectsSortMode.None))
            if (a.GetComponentInParent<LabAntConveyor>(true) == null) wild.Add(a);
        if (wild.Count == 0 || wild.Count >= forestAntTotal) return;
        var forest = Find("forest");
        Transform c = antSpawnCenter != null ? antSpawnCenter : forest != null ? forest.start : null;
        if (c == null) return;
        var template = wild[0];
        int made = 0;
        for (int tries = 0; tries < 200 && wild.Count + made < forestAntTotal; tries++)
        {
            Vector2 r = UnityEngine.Random.insideUnitCircle * antSpawnRadius;
            Vector3 p = c.position + new Vector3(r.x, 0f, r.y);
            // 從上面往下找地面:要差不多平、高度和中心差不多(不要生在火箭頂上、石頭上)
            if (!Physics.Raycast(p + Vector3.up * 1f, Vector3.down, out RaycastHit hit, 3f, ~(1 << 2), QueryTriggerInteraction.Ignore)) continue;
            if (hit.normal.y < 0.75f || Mathf.Abs(hit.point.y - c.position.y) > 0.6f) continue;
            var go = Instantiate(template.gameObject, hit.point, Quaternion.Euler(0f, UnityEngine.Random.Range(0f, 360f), 0f), template.transform.parent);
            go.name = template.gameObject.name + "_補" + (made + 1);
            made++;
        }
        Log($"森林螞蟻補了 {made} 隻,共 {wild.Count + made} 隻");
    }

    void EnterPortal(Level from)
    {
        if (portalArrows != null) portalArrows.target = null;
        if (AllDone) { StartCoroutine(FinalRoutine()); return; }
        Log($"走進「{from.displayName}」的傳送門");
        OpenMenu(from);
    }

    // ---------- 關卡 ----------

    void BeginLevel(Level l)
    {
        active = l;
        CurrentLevel = l.id;
        activeDone = Completed.Contains(l.id);
        antStart = AntWander.EatenCount;
        waterCount = 0;
        eventSeen = false;
        if (checkpoints != null && !string.IsNullOrEmpty(l.checkpointName) && !checkpoints.SetCurrent(l.checkpointName))
            Debug.LogWarning($"[MissionHub] LevelCheckpoints 沒有起點「{l.checkpointName}」", this);

        if (activeDone)
        {
            if (l.portal != null) l.portal.SetActive(true);
            PlayLine(CompleteLineOf(l));
            if (portalArrows != null && l.portal != null) portalArrows.target = l.portal.transform;
            return;
        }
        PlayLine(l.startLine);
        lastProgress = null;
        UpdateProgress();
        hideLineAt = levelLineSeconds > 0f ? Time.time + levelLineSeconds : -1f;
        Log($"開始「{l.displayName}」");
    }

    void OnFoodEaten(TongueFood f)
    {
        if (active != null && !activeDone && f != null && f.kind == ResourceKind.Water) waterCount++;
    }

    int Ants => AntWander.EatenCount - antStart;

    bool IsComplete(Level l)
    {
        if (Ants < l.antGoal) return false;
        if (waterCount < l.waterGoal) return false;
        if (!string.IsNullOrWhiteSpace(l.completeEvent) && !eventSeen) return false;
        if (l.completeZone != null && !l.completeZone.Contains(player.position)) return false;
        return true;
    }

    string lastProgress;
    float hideLineAt = -1f;

    void UpdateProgress()
    {
        if (runner == null || active == null) return;
        var parts = new List<string>();
        if (active.antGoal > 0) parts.Add(string.Format(antProgressFormat, Mathf.Min(Ants, active.antGoal), active.antGoal));
        if (active.waterGoal > 0) parts.Add(string.Format(waterProgressFormat, Mathf.Min(waterCount, active.waterGoal), active.waterGoal));
        string text = string.Join("　", parts.ToArray());
        if (text == lastProgress) return;
        bool changed = lastProgress != null;
        lastProgress = text;
        runner.SetExtraInstruction(text);
        // 字幕已經收起:吃到東西時短暫再顯示任務名稱和進度
        if (changed && levelLineSeconds > 0f && progressPopupSeconds > 0f)
        {
            if (!runner.IsRunning) PlayLine(active.displayName + "任務");
            hideLineAt = Mathf.Max(hideLineAt, Time.time + progressPopupSeconds);
        }
    }

    string CompleteLineOf(Level l) =>
        string.IsNullOrWhiteSpace(completeFormat) ? l.completeLine : string.Format(completeFormat, l.displayName);

    void CompleteLevel(Level l)
    {
        activeDone = true;
        hideLineAt = -1f;
        Completed.Add(l.id);
        lastProgress = null;
        if (runner != null) runner.SetExtraInstruction(string.Empty);
        if (l.portal != null) l.portal.SetActive(true);
        PlayLine(CompleteLineOf(l));
        if (portalArrows != null && l.portal != null) portalArrows.target = l.portal.transform;
        Log($"完成「{l.displayName}」(已完成 {Completed.Count}/{levels.Count})");
        GuideEvents.Raise("mission_done_" + l.id);
    }

    IEnumerator FinalRoutine()
    {
        busy = true;
        Log("三個任務都完成,傳回太空艙");
        if (active != null && active.portal != null) active.portal.SetActive(false);
        if (rocketSpawn != null) yield return Teleport(rocketSpawn);
        PlayLine(reportLine);
        yield return new WaitForSeconds(reportSeconds);
        MissionComplete = true;
        CurrentLevel = null;
        if (GuideSceneTransition.CanLoad(labScenePath)) yield return GuideSceneTransition.FadeOutAndLoad(labScenePath, 0.3f);
#if UNITY_EDITOR
        else
        {
            // Editor 的 Play 只認 Build Settings(裡面只有場景1);打包用「Tools/完整流程」會帶實驗室,頭盔上不會走到這裡
            Debug.Log($"[MissionHub] {labScenePath} 不在 Build Settings,Editor 測試直接載入");
            var fade = OVRScreenFade.instance != null ? OVRScreenFade.instance : FindFirstObjectByType<OVRScreenFade>();
            if (fade != null) { fade.FadeOut(); yield return new WaitForSeconds(fade.fadeTime + 0.3f); }
            UnityEditor.SceneManagement.EditorSceneManager.LoadSceneAsyncInPlayMode(labScenePath,
                new UnityEngine.SceneManagement.LoadSceneParameters(UnityEngine.SceneManagement.LoadSceneMode.Single));
        }
#else
        else Debug.LogWarning($"[MissionHub] {labScenePath} 不在打包清單裡,停在這裡", this);
#endif
    }

    // ---------- 傳送(照 AntGoalTransition 的做法)----------

    IEnumerator Teleport(Transform spawn)
    {
        if (locomotion != null) locomotion.enabled = false;
        if (tongue != null) { tongue.DropCaught(); tongue.SetOverride(this, 0f, false); }

        var fade = OVRScreenFade.instance != null ? OVRScreenFade.instance : FindFirstObjectByType<OVRScreenFade>();
        float oldFadeTime = fade != null ? fade.fadeTime : 0f;
        if (fade != null)
        {
            fade.fadeTime = fadeSeconds;
            fade.FadeOut();
            yield return new WaitForSeconds(fadeSeconds + 0.05f);
        }

        if (controller != null) controller.enabled = false;
        player.SetPositionAndRotation(spawn.position + Vector3.up * 0.02f, Quaternion.Euler(0f, spawn.eulerAngles.y, 0f));
        if (controller != null) controller.enabled = true;
        Physics.SyncTransforms();
        Log($"傳送到 {spawn.name} {spawn.position}");

        if (locomotion != null) { locomotion.enabled = true; locomotion.ResetMotion(); }
        if (holdDarkSeconds > 0f) yield return new WaitForSeconds(holdDarkSeconds);
        float giveUpAt = Time.time + 2f;
        while (!HeadTracked() && Time.time < giveUpAt) yield return null;
        if (locomotion != null && HeadTracked()) locomotion.ResetView();
        if (tongue != null) tongue.ReleaseOverride(this);

        if (fade != null)
        {
            fade.FadeIn();
            yield return new WaitForSeconds(fadeSeconds + 0.05f);
            fade.fadeTime = oldFadeTime;
        }
    }

    bool HeadTracked() => head != null && head.localPosition.sqrMagnitude > 1e-4f;

    // ---------- 台詞 ----------

    void PlayLine(string line, string instruction = "", bool allowContinue = false)
    {
        if (runner == null || string.IsNullOrWhiteSpace(line)) return;
        if (runner.IsRunning) runner.Stop();
        var script = ScriptableObject.CreateInstance<GuideScript>();
        script.name = "任務選單台詞(執行時產生)";
        script.defaultSpeaker = runner.script != null ? runner.script.defaultSpeaker : "";
        script.steps.Add(new GuideStep { note = "任務選單", line = line, instruction = instruction, allowContinue = allowContinue });
        created.Add(script);
        runner.script = script;
        runner.startStepNumber = 1;
        runner.Play();
    }

    // ---------- 工具 ----------

    float PlayerScale()
    {
        var rig = GuideRigUtil.FindRig();
        return rig != null ? rig.transform.lossyScale.x : 1f;
    }

    static float Horizontal(Vector3 v) { v.y = 0f; return v.magnitude; }

    void Log(string msg)
    {
        if (logEvents) Debug.Log("[MissionHub] " + msg, this);
    }
}
