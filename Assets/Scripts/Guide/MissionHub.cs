using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

// 場景1 的任務選單(新流程)。
//   0. Menu On Landing 勾選時:一落地就跳選單(森林 / 地洞 / USB 都可以先選),下面的 1 不走
//   1. 從火箭內出發 → 爬下斜坡(離開起點 Exit Rocket Meters)→ 直接開始第一關 First Level Id(叢林吃螞蟻,不用選、不再黑畫面傳送)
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

    static MissionHub instance;
    /// 這一關正在玩(已經選了別關、正在傳送或看說明面板時 = 不算)
    public static bool IsPlaying(string id) => CurrentLevel == id && !(instance != null && instance.busy);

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

        [Header("可選收集(不影響完成,只顯示進度)")]
        [Tooltip("顯示「礦石 0/N(可選)」,吃到地洞水晶礦石(TongueFood Kind = OreEnergy)每咬一口算 1。0 = 不顯示")]
        [Min(0)] public int optionalOreGoal;

        [Header("關卡進行中的指引箭頭")]
        [Tooltip("這一關進行中(還沒完成)時箭頭指向這裡。留空 = 有 Complete Zone 就指向它的中心(例如地洞出口);都沒有 = 不顯示")]
        public Transform arrowTarget;

        [Header("傳送門(完成後出現)")]
        public GameObject portal;
        public GameZone portalZone;
        [Tooltip("勾選 = 完成時把傳送門搬到玩家旁邊(眼前優先,前面被擋住就換左右、後面);不勾 = 在場景裡擺的位置出現")]
        public bool portalNearPlayer;
        [Tooltip("搬到玩家旁邊時離玩家多遠(實際公尺,自動乘 rig 縮放)")]
        public float portalNearMeters = 1.5f;
        [Tooltip("2026-12-22:完成時先說這句(例如「你成功擊退天敵！」),等 Portal Delay Seconds 秒後傳送門才出現、再說完成台詞。留空 = 跟以前一樣馬上出現")]
        [TextArea(1, 2)] public string beforeCompleteLine = "";
        [Tooltip("先說 Before Complete Line 之後,隔幾秒傳送門才出現")]
        [Min(0f)] public float portalDelaySeconds = 0f;
        [Tooltip("2026-12-22:搬到玩家旁邊時往這個點的方向放(例如森林傳送門 → 地洞起點),而且不超過玩家到這個點的一半距離 → 傳送門在玩家和下一關中間。留空 = 照眼睛方向")]
        public Transform portalToward;

        [Header("沒照指示換關:走到這一關的起點就直接開始")]
        [Tooltip("腳底走進這個範圍就直接開始這一關(例如 地洞範圍:爬進地洞就接續地洞關)。留空 = 只看起點半徑")]
        public GameZone autoStartZone;
        [Tooltip("離這一關起點(Start)水平幾公尺內(實際公尺)就直接開始。0 = 不看起點")]
        [Min(0f)] public float autoStartRadiusMeters = 1.5f;
    }

    [Header("關卡")]
    public List<Level> levels = new List<Level>();

    [Header("測試:直接從某一關開始")]
    [Tooltip("關卡代號(forest / cave / usb)。空的 = 照正常流程。跟在選單選那一關一樣(傳送到起點、看說明面板)")]
    public string debugStartLevelId = "";
    [Tooltip("Editor 按 Play(含 Quest Link)時有作用")]
    public bool debugStartInEditor = true;
    [Tooltip("頭盔上的 Development Build 有作用;正式版一律沒有作用")]
    public bool debugStartInDevelopmentBuild = true;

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
    [Tooltip("勾選 = 一落地(進場景)就跳出任務選單,三個任務都可以選;不勾 = 先爬出火箭,再照 First Level Id")]
    public bool menuOnLanding = false;   // 2026-12-23 使用者:爬下太空艙 → 簡報 → 傳送森林(不一落地就跳選單)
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
    public string oreProgressFormat = "礦石 {0}/{1}(可選)";
    [Tooltip("螞蟻吃夠了、但水珠還沒喝夠時說的話。空的 = 不說")]
    [TextArea(1, 4)] public string antEnoughLine = "螞蟻收集夠了！\n再用舌頭喝葉子上的水珠";
    [Tooltip("水珠喝夠了、但螞蟻還沒吃夠時說的話。空的 = 不說")]
    [TextArea(1, 4)] public string waterEnoughLine = "水分補充夠了！\n再用舌頭吃螞蟻";
    [Tooltip("吃到一顆礦石(礦石能量)時說的話。同一句隔 Ore Line Gap Seconds 秒內不重複")]
    [TextArea(1, 4)] public string oreGainedLine = "成功收集礦石能量！";
    [Min(0f)] public float oreLineGapSeconds = 4f;
    float nextOreLineAt;

    [Header("完成")]
    [Tooltip("完成一關時說的話,{0} = 關卡名稱。空的 = 用各關自己的 Complete Line")]
    [TextArea(1, 4)] public string completeFormat = "你成功完成{0}任務了！\n請移動到傳送門";
    [Tooltip("完成後指向傳送門的箭頭(目標上方 + 視野邊緣)")]
    public GuideTargetArrows portalArrows;
    [Tooltip("走進傳送門的判定範圍:Portal Zone 的方框往外放寬幾公尺(實際公尺)。腳底或眼睛正下方在裡面就算走到")]
    public float portalEnterExtraMeters = 0.3f;
    [Tooltip("選單開著時,離開 Portal Zone 方框外多遠(實際公尺)才收起選單。比上面大,伸手碰按鈕、身體晃一下不會一開一關")]
    public float portalExitExtraMeters = 1.2f;

    [Header("傳送門出現後玩家沒過去(2026-12-22)")]
    [Tooltip("傳送門出現後,玩家離傳送門超過 Portal Remind Far Meters 持續這麼多秒,就把傳送門搬到玩家附近並提示。0 = 不提示")]
    [Min(0f)] public float portalRemindSeconds = 30f;
    [Tooltip("離傳送門多遠(實際公尺,水平)算「沒過去」")]
    [Min(0f)] public float portalRemindFarMeters = 3f;
    [Tooltip("重新搬過來時離玩家多遠(實際公尺)")]
    [Min(0.3f)] public float portalRemindNearMeters = 1.5f;
    [TextArea(1, 3)] public string portalRemindLine = "可以前往下一關了\n傳送門已經出現在你附近";
    float portalFarSince = -1f;

    [Header("拿取 USB:實驗室裡的字幕(一直顯示到下一句)")]
    [Tooltip("這一關的 id")]
    public string usbLevelId = "usb";
    [Tooltip("爬進實驗室時天敵關發的事件(HeronLevel 過關)。天敵關會在同一幀停掉字幕,所以下一幀才播")]
    public string labEnteredEvent = "heron_level_passed";
    [TextArea(1, 4)] public string labEnteredLine = "我們進到實驗室了！\n找到桌上的 USB 硬碟　用舌頭把它吃掉";
    [Tooltip("進實驗室後看到硬碟(DataDriveEat 的 seen 事件)")]
    public string driveSeenEvent = "drive_seen";
    [TextArea(1, 4)] public string driveSeenLine = "那塊硬碟就是 USB！\n對著它吹氣伸出舌頭　黏住不放就能吃掉";
    public string driveEatenEvent = "drive_eaten";
    [TextArea(1, 4)] public string driveEatenLine = "成功取得 USB！\n從另一側的窗戶爬出去";

    [Header("森林的螞蟻(開場時補到這麼多隻,散在森林起點附近)")]
    [Min(0)] public int forestAntTotal = 20;
    [Tooltip("螞蟻散布的中心。留空 = 森林關的起點")]
    public Transform antSpawnCenter;
    [Tooltip("散布半徑(世界公尺;玩家 0.25 倍大,1 ≈ 實際 4 公尺)")]
    public float antSpawnRadius = 2f;
    [Tooltip("2026-12-22:森林螞蟻路線(森林起點 → … → 森林尾端)。有設定時,螞蟻沿著這條路線從頭到尾平均分布,不再只散在起點附近;" +
             "在 Scene 視窗拖這些點就能改範圍。留空 = 舊行為(起點周圍的圓)")]
    public Transform[] antPathPoints = new Transform[0];
    [Tooltip("路線左右各放多寬(世界公尺)")]
    [Min(0f)] public float antPathHalfWidth = 1.8f;
    [Tooltip("路線上每公尺(世界)要有幾隻螞蟻;總數 = 路線長度 × 這個值,至少 Forest Ant Total")]
    [Min(0f)] public float antsPerMeter = 2.5f;

    [Header("結束")]
    [TextArea(1, 4)] public string reportLine = "回報太空艙\n三個任務全部完成！";
    public float reportSeconds = 4f;
    public string labScenePath = "Assets/NOVA/實驗室/實驗室.unity";
    [Tooltip("2026-12-23 使用者:三個任務都完成後不傳送,讓玩家自己爬回太空艙(箭頭指路),爬到火箭內才回報")]
    public bool crawlBackToRocket = true;
    [TextArea(1, 3)] public string crawlBackLine = "三個任務全部完成！\n跟著箭頭　爬回太空艙回報";
    [Tooltip("離火箭內出生點多近(實際公尺)算回到太空艙")]
    [Min(0.1f)] public float rocketArriveMeters = 1.2f;

    [Header("選單按鈕排列(實際公尺)")]
    [Tooltip("任務按鈕比眼睛低幾公尺(實際公尺)。玩家趴在地上,太低會埋進地裡")]
    public float menuButtonBelowEyeMeters = 0.15f;
    public float buttonSpacingMeters = 0.2f;
    [Tooltip("勾選 = 任務按鈕擺在跳出當下「臉朝的方向」正前方(不看身體方向)")]
    public bool menuFacesHead = true;

    [Header("轉場音效(選了任務、黑畫面傳送時播)")]
    [Tooltip("留空 = 用程式產生的「咻」一聲")]
    public AudioClip transitionClip;
    [Range(0f, 1f)] public float transitionVolume = 0.6f;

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
    int oreCount;
    readonly Dictionary<GameZone, Transform> zoneMarkers = new Dictionary<GameZone, Transform>();
    bool eventSeen;
    bool menuOpen;
    Level menuPortal;             // 在哪個傳送門開的選單(離開範圍就收起來);null = 開場選單
    bool busy;                    // 面板 / 傳送 / 結束中
    readonly List<GuideScript> created = new List<GuideScript>();

    // 選任務、看說明面板時先不顯示「校準地面」按鈕(會和任務按鈕疊在一起),開始關卡才出現
    public static bool HideCalibration { get; private set; }
    GuideGroundReminder groundReminder;

    const string ChoosePrefix = "mission_choose_";

    Level Find(string id) => levels.Find(l => l != null && l.id == id);
    bool AllDone => levels.TrueForAll(l => l == null || Completed.Contains(l.id));

    void Awake()
    {
        instance = this;
        if (runner != null) runner.playOnStart = false;   // 不播 Scene1GuideScript(舊的直線流程)
        locomotion = FindFirstObjectByType<LizardLocomotion>();
        if (locomotion != null) { player = locomotion.transform; controller = player.GetComponent<CharacterController>(); }
        tongue = FindFirstObjectByType<TongueTrigger>();
        groundReminder = FindFirstObjectByType<GuideGroundReminder>();
        HideCalibration = menuOnLanding && string.IsNullOrEmpty(CurrentLevel);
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
        HideCalibration = false;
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
        // 測試:直接從某一關開始(跟在選單選它一樣:傳送到起點、看說明面板、開始)
        bool debugActive = Application.isEditor ? debugStartInEditor : (Debug.isDebugBuild && debugStartInDevelopmentBuild);
        var debugLevel = debugActive && !string.IsNullOrEmpty(debugStartLevelId) ? Find(debugStartLevelId) : null;
        if (debugLevel != null && !Completed.Contains(debugLevel.id))
        {
            Debug.LogWarning($"[測試] 直接從「{debugLevel.displayName}」開始(MissionHub.debugStartLevelId,測完記得清空)", this);
            StartCoroutine(ChooseRoutine(debugLevel));
            yield break;
        }
        if (menuOnLanding)
        {
            OpenMenu(null);
            yield break;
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
        if (first != null && !Completed.Contains(first.id)) StartCoroutine(ChooseRoutine(first));   // 簡報完黑畫面傳送到森林起點(2026-12-23 使用者:照我們的流程)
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

    // ---------- 拿取 USB:實驗室裡的字幕 ----------

    bool usbInLab, usbDriveEaten;
    string pendingLine;

    void UsbLabLine(string ev)
    {
        if (active == null || activeDone || string.IsNullOrEmpty(usbLevelId) || active.id != usbLevelId) return;
        if (ev == labEnteredEvent && !usbInLab)
        {
            usbInLab = true;
            if (!usbDriveEaten) pendingLine = labEnteredLine;
        }
        else if (ev == driveSeenEvent && usbInLab && !usbDriveEaten) pendingLine = driveSeenLine;
        else if (ev == driveEatenEvent && !usbDriveEaten)
        {
            usbDriveEaten = true;
            pendingLine = driveEatenLine;
        }
    }

    void Update()
    {
        // 實驗室字幕:等到下一幀才播(發事件的系統常在同一幀停掉字幕)
        if (pendingLine != null) { string line = pendingLine; pendingLine = null; PlayLine(line); }
        if (busy || player == null) return;

        // 進行中的關卡:檢查完成條件
        if (active != null && !activeDone)
        {
            UpdateProgress();
            if (IsComplete(active)) CompleteLevel(active);
            else
            {
                AnnounceEnough(active);
                if (hideLineAt > 0f && Time.time >= hideLineAt)
                {
                    hideLineAt = -1f;
                    if (runner != null && runner.IsRunning) runner.Stop();   // 進度(額外說明)留著,下次出現時還在
                }
            }
        }

        // 三個任務都完成:爬回火箭內就回報
        if (awaitingReturn)
        {
            if (Vector3.Distance(player.position, rocketSpawn.position) <= rocketArriveMeters * PlayerScale())
            {
                awaitingReturn = false;
                if (portalArrows != null) portalArrows.target = null;
                Log("爬回太空艙了 → 回報");
                StartCoroutine(FinalRoutine(false));
            }
            return;
        }

        // 沒照指示換關:走到別關的起點(或範圍)就直接開始那一關
        if (CheckAutoStart()) return;
        TickPortalRemind();

        // 傳送門
        foreach (var l in levels)
        {
            if (l == null || l.portal == null || !l.portal.activeSelf || l.portalZone == null) continue;
            bool open = menuOpen && menuPortal == l;
            bool inside = InPortal(l, open ? portalExitExtraMeters : portalEnterExtraMeters);
            if (inside && !menuOpen) EnterPortal(l);
            else if (!inside && open) CloseMenu(CompleteLineOf(l));
        }
    }

    // ---------- 沒照指示換關 / 傳送門提醒 ----------

    [Header("目前關卡還沒完成就走到別關")]
    [Tooltip("勾選 = 目前這關還沒完成時,走到別關的起點不會換關,只跳出提醒;完成後走過去才直接開始那一關")]
    public bool remindUnfinishedBeforeSwitch = true;
    [Tooltip("{0} = 目前這關、{1} = 走到的那一關")]
    [TextArea(1, 3)] public string unfinishedRemindLine = "{0}任務還沒完成\n先完成目前的任務　再前往{1}";
    [Tooltip("同一關的提醒至少隔幾秒")]
    [Min(0f)] public float remindUnfinishedGapSeconds = 8f;

    bool CheckAutoStart()
    {
        if (active == null) return false;   // 第一關還沒開始(還在太空艙旁)
        Level remindFor = null;
        foreach (var l in levels)
        {
            if (l == null || l == active || Completed.Contains(l.id) || !InStartArea(l)) continue;
            // 2026-12-23 使用者:目前這關還沒完成就走進別關 → 跳出提醒,不換關
            if (!activeDone && remindUnfinishedBeforeSwitch) { remindFor = l; continue; }
            Log($"沒有走傳送門,直接走到「{l.displayName}」的起點 → 開始這一關" + (activeDone ? "" : $"(「{active.displayName}」還沒完成,之後可以從傳送門選)"));
            if (menuOpen) CloseMenu(null);
            if (portalArrows != null) portalArrows.target = null;
            if (!activeDone && runner != null) runner.SetExtraInstruction(string.Empty);
            portalFarSince = -1f;
            StartCoroutine(ChooseRoutine(l, false));
            return true;
        }
        // 走進別關範圍時提醒一次;離開再走進來(或隔 Remind Unfinished Gap Seconds)才再提醒
        if (remindFor != null && remindFor != remindedLevel && Time.time >= nextUnfinishedRemind)
        {
            Log($"「{active.displayName}」還沒完成就走到「{remindFor.displayName}」→ 提醒");
            PlayLine(string.Format(unfinishedRemindLine.Replace("\\n", "\n"), active.displayName, remindFor.displayName));
            hideLineAt = Time.time + levelLineSeconds;
            nextUnfinishedRemind = Time.time + remindUnfinishedGapSeconds;
        }
        remindedLevel = remindFor;
        return false;
    }

    Level remindedLevel;
    float nextUnfinishedRemind;

    bool InStartArea(Level l)
    {
        if (l.autoStartZone != null && l.autoStartZone.Contains(player.position)) return true;
        if (l.start == null || l.autoStartRadiusMeters <= 0f) return false;
        float s = PlayerScale();
        Vector3 d = player.position - l.start.position;
        return Horizontal(d) < l.autoStartRadiusMeters * s && Mathf.Abs(d.y) < 1f * s;
    }

    // 傳送門出現後,玩家一直在別的地方逛:過一段時間把傳送門搬到玩家附近,說「可以前往下一關了」
    void TickPortalRemind()
    {
        var l = active;
        if (portalRemindSeconds <= 0f || l == null || !activeDone || menuOpen || l.portal == null || !l.portal.activeSelf)
        { portalFarSince = -1f; return; }
        if (Horizontal(player.position - l.portal.transform.position) < portalRemindFarMeters * PlayerScale()) { portalFarSince = -1f; return; }
        if (portalFarSince < 0f) { portalFarSince = Time.time; return; }
        if (Time.time - portalFarSince < portalRemindSeconds) return;
        portalFarSince = -1f;
        Log($"傳送門出現後玩家 {portalRemindSeconds:F0} 秒沒過去,搬到玩家附近並提示");
        PlacePortalNearPlayer(l, portalRemindNearMeters);
        PlayLine(portalRemindLine);
        if (portalArrows != null) portalArrows.target = l.portal.transform;
    }

    // ---------- 選單 ----------

    void OpenMenu(Level fromPortal)
    {
        var open = levels.FindAll(l => l != null && !Completed.Contains(l.id));
        if (open.Count == 0) return;
        menuOpen = true;
        HideCalibration = true;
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
            if (menuFacesHead) b.bodyReference = null;   // 用按鈕出現當下頭的水平方向
            b.gameObject.SetActive(true);
        }
        Log("跳出任務選單:" + string.Join("、", open.ConvertAll(l => l.displayName)));
    }

    void CloseMenu(string line)
    {
        menuOpen = false;
        HideCalibration = false;
        menuPortal = null;
        foreach (var l in levels) if (l != null && l.button != null) l.button.gameObject.SetActive(false);
        if (line != null) PlayLine(line);
    }

    void OnGuideEvent(string ev)
    {
        if (active != null && !activeDone && !string.IsNullOrEmpty(active.completeEvent) && ev == active.completeEvent.Trim())
            eventSeen = true;
        UsbLabLine(ev);

        if (!menuOpen || busy || !ev.StartsWith(ChoosePrefix)) return;
        var l = Find(ev.Substring(ChoosePrefix.Length));
        if (l == null || Completed.Contains(l.id)) return;
        CloseMenu(null);
        StartCoroutine(ChooseRoutine(l));
    }

    IEnumerator ChooseRoutine(Level l, bool teleport = true)
    {
        busy = true;
        HideCalibration = true;
        Log($"前往「{l.displayName}」");
        // 先離開上一關(那一關的傳送門收起來)、傳送到這一關的起點,再在起點看訓練面板
        if (active != null && active.portal != null) active.portal.SetActive(false);
        // 已經站在那一關起點附近(落地選森林):不用黑畫面傳送
        if (teleport && l.start != null && player != null && Vector3.Distance(player.position, l.start.position) < 2f * PlayerScale()) teleport = false;
        if (teleport && l.start != null) { PlayTransitionSound(); yield return Teleport(l.start); }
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
        if (antPathPoints != null && antPathPoints.Count(p => p != null) >= 2) { SpawnForestAntsAlongPath(); return; }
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

    // 沿著路線從森林起點平均分布到森林尾端:路線切成 N 段,每段隨機放一隻(左右偏 antPathHalfWidth 內),貼在平坦的地面上
    void SpawnForestAntsAlongPath()
    {
        var pts = antPathPoints.Where(p => p != null).Select(p => p.position).ToList();
        var wild = new List<AntWander>();
        foreach (var a in FindObjectsByType<AntWander>(FindObjectsSortMode.None))
            if (a.GetComponentInParent<LabAntConveyor>(true) == null) wild.Add(a);
        if (wild.Count == 0) return;
        var cum = new List<float> { 0f };
        for (int i = 1; i < pts.Count; i++) cum.Add(cum[i - 1] + Vector3.Distance(Flat(pts[i - 1]), Flat(pts[i])));
        float length = cum[cum.Count - 1];
        if (length < 0.01f) return;
        int total = Mathf.Max(forestAntTotal, Mathf.RoundToInt(length * antsPerMeter));

        // 場景原本的螞蟻(都在起點附近)也搬到路線上,整條路線一樣密
        var template = wild[0];
        int need = total - wild.Count;
        var ants = new List<GameObject>();
        foreach (var a in wild) ants.Add(a.gameObject);
        for (int i = 0; i < need; i++)
        {
            var go = Instantiate(template.gameObject, template.transform.position, template.transform.rotation, template.transform.parent);
            go.name = template.gameObject.name + "_補" + (i + 1);
            ants.Add(go);
        }

        int placed = 0, failed = 0;
        var hits = new RaycastHit[16];
        for (int i = 0; i < ants.Count; i++)
        {
            bool ok = false;
            for (int tries = 0; tries < 30 && !ok; tries++)
            {
                // 第 i 段裡隨機一點(分層取樣:頭到尾都有)
                float s = (i + UnityEngine.Random.value) / ants.Count * length;
                int k = 1;
                while (k < cum.Count - 1 && cum[k] < s) k++;
                float u = Mathf.InverseLerp(cum[k - 1], cum[k], s);
                Vector3 c = Vector3.Lerp(pts[k - 1], pts[k], u);
                Vector3 dir = Flat(pts[k] - pts[k - 1]).normalized;
                Vector3 side = Vector3.Cross(Vector3.up, dir);
                Vector3 p = c + side * UnityEngine.Random.Range(-antPathHalfWidth, antPathHalfWidth) + dir * UnityEngine.Random.Range(-0.3f, 0.3f);
                // 從上面往下找地面:要差不多平、高度和路線差不多(不要生在樹上、懸崖上、石頭上)
                int n = Physics.RaycastNonAlloc(p + Vector3.up * 3f, Vector3.down, hits, 6f, ~(1 << 2), QueryTriggerInteraction.Ignore);
                float best = float.MaxValue; Vector3 at = Vector3.zero;
                for (int h = 0; h < n; h++)
                {
                    if (hits[h].normal.y < 0.75f || Mathf.Abs(hits[h].point.y - c.y) > 0.6f) continue;
                    if (hits[h].collider.GetComponentInParent<AntWander>() != null) continue;
                    if (hits[h].distance < best) { best = hits[h].distance; at = hits[h].point; }
                }
                if (best == float.MaxValue) continue;
                ants[i].GetComponent<AntWander>().SetHome(at, Quaternion.Euler(0f, UnityEngine.Random.Range(0f, 360f), 0f));
                ok = true;
            }
            if (ok) placed++;
            else failed++;   // 找不到地面:留在原地(起點附近)
        }
        Log($"森林螞蟻沿路線分布:路線 {length:F1} m(世界)、{pts.Count} 個點,共 {ants.Count} 隻(補了 {Mathf.Max(0, need)} 隻),放好 {placed} 隻" + (failed > 0 ? $",{failed} 隻找不到地面留在原地" : ""));
    }

    static Vector3 Flat(Vector3 v) { v.y = 0f; return v; }

    void EnterPortal(Level from)
    {
        if (portalArrows != null) portalArrows.target = null;
        if (AllDone) { StartCoroutine(FinalRoutine(true)); return; }
        Log($"走進「{from.displayName}」的傳送門");
        OpenMenu(from);
    }

    // ---------- 關卡 ----------

    void BeginLevel(Level l)
    {
        active = l;
        HideCalibration = false;
        CurrentLevel = l.id;
        activeDone = Completed.Contains(l.id);
        antStart = AntWander.EatenCount;
        waterCount = 0;
        oreCount = 0;
        antEnoughSaid = waterEnoughSaid = false;
        eventSeen = false;
        usbInLab = usbDriveEaten = false;
        pendingLine = null;
        if (checkpoints != null && !string.IsNullOrEmpty(l.checkpointName) && !checkpoints.SetCurrent(l.checkpointName))
            Debug.LogWarning($"[MissionHub] LevelCheckpoints 沒有起點「{l.checkpointName}」", this);

        if (activeDone)
        {
            if (l.portal != null && l.portalNearPlayer) PlacePortalNearPlayer(l);
            if (l.portal != null) l.portal.SetActive(true);
            PlayLine(CompleteLineOf(l));
            if (portalArrows != null && l.portal != null) portalArrows.target = l.portal.transform;
            return;
        }
        PlayLine(l.startLine);
        lastProgress = null;
        if (portalArrows != null) portalArrows.target = LevelArrowTarget(l);
        UpdateProgress();
        hideLineAt = levelLineSeconds > 0f ? Time.time + levelLineSeconds : -1f;
        Log($"開始「{l.displayName}」");
    }

    void OnFoodEaten(TongueFood f)
    {
        if (active == null || activeDone || f == null) return;
        if (f.kind == ResourceKind.Water) waterCount++;
        else if (f.kind == ResourceKind.OreEnergy)
        {
            oreCount++;
            if (Time.time >= nextOreLineAt && !string.IsNullOrWhiteSpace(oreGainedLine))
            {
                nextOreLineAt = Time.time + oreLineGapSeconds;
                PlayLine(oreGainedLine);
                Log($"吃到礦石(第 {oreCount} 顆),說:{oreGainedLine.Replace("\n", " ")}");
            }
        }
    }

    /// 給其他元件用(例如舌頭黏住太久的提示):在任務選單的字幕位置說一句(有語音就念)
    public void Say(string line) => PlayLine(line);

    // 關卡進行中的箭頭目標:Arrow Target,沒有就用完成範圍(地洞出口)的中心
    Transform LevelArrowTarget(Level l)
    {
        if (l.arrowTarget != null) return l.arrowTarget;
        if (l.completeZone == null) return null;
        if (!zoneMarkers.TryGetValue(l.completeZone, out var m) || m == null)
        {
            // GameZone 沒有網格,箭頭看不出大小:在範圍中心放一個空物件當目標
            m = new GameObject(l.completeZone.name + "_箭頭目標").transform;
            m.SetParent(transform, true);   // 不能放在範圍底下:範圍的上層可能是停用的,箭頭只指啟用中的目標
            zoneMarkers[l.completeZone] = m;
        }
        // 用 TransformPoint 算中心:範圍物件(例如 地洞失溫/地洞出口)停用時 bounds 是 0,不能用 Center
        var box = l.completeZone.GetComponent<BoxCollider>();
        m.position = box != null ? l.completeZone.transform.TransformPoint(box.center) : l.completeZone.transform.position;
        return m;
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

    bool antEnoughSaid, waterEnoughSaid;

    // 螞蟻、水珠其中一項先收集夠了:說一次,提醒還差哪一項(兩項都夠 = 直接說完成,不說這句)
    void AnnounceEnough(Level l)
    {
        if (l.antGoal <= 0 || l.waterGoal <= 0) return;
        if (!antEnoughSaid && Ants >= l.antGoal)
        {
            antEnoughSaid = true;
            if (waterCount < l.waterGoal) { PlayLine(antEnoughLine); Log("螞蟻收集夠了"); }
        }
        if (!waterEnoughSaid && waterCount >= l.waterGoal)
        {
            waterEnoughSaid = true;
            if (Ants < l.antGoal) { PlayLine(waterEnoughLine); Log("水珠收集夠了"); }
        }
    }

    string lastProgress;
    float hideLineAt = -1f;

    void UpdateProgress()
    {
        if (runner == null || active == null) return;
        var parts = new List<string>();
        if (active.antGoal > 0) parts.Add(string.Format(antProgressFormat, Mathf.Min(Ants, active.antGoal), active.antGoal));
        if (active.waterGoal > 0) parts.Add(string.Format(waterProgressFormat, Mathf.Min(waterCount, active.waterGoal), active.waterGoal));
        if (active.optionalOreGoal > 0) parts.Add(string.Format(oreProgressFormat, Mathf.Min(oreCount, active.optionalOreGoal), active.optionalOreGoal));
        string text = string.Join("　", parts.ToArray());
        if (groundReminder != null && !GameProgress.GroundCalibrated)
        {
            text = text.Length > 0 ? text + "\n" + groundReminder.reminder : groundReminder.reminder;
            groundReminder.SpeakOnce();
        }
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
        Log($"完成「{l.displayName}」(已完成 {Completed.Count}/{levels.Count})");
        GuideEvents.Raise("mission_done_" + l.id);
        if (!string.IsNullOrWhiteSpace(l.beforeCompleteLine))
        {
            PlayLine(l.beforeCompleteLine);
            StartCoroutine(ShowPortalLater(l, l.portalDelaySeconds));
        }
        else ShowCompletePortal(l);
    }

    IEnumerator ShowPortalLater(Level l, float seconds)
    {
        if (seconds > 0f) yield return new WaitForSeconds(seconds);
        if (active != l || !activeDone) yield break;   // 這段時間已經換關或重來
        ShowCompletePortal(l);
    }

    bool awaitingReturn;

    void ShowCompletePortal(Level l)
    {
        if (AllDone && crawlBackToRocket && rocketSpawn != null)
        {
            awaitingReturn = true;
            if (l.portal != null) l.portal.SetActive(false);
            PlayLine(crawlBackLine.Replace("\\n", "\n"));
            if (portalArrows != null) portalArrows.target = rocketSpawn;
            Log("三個任務都完成 → 等玩家自己爬回太空艙");
            return;
        }
        if (l.portal != null && l.portalNearPlayer) PlacePortalNearPlayer(l);
        if (l.portal != null) l.portal.SetActive(true);
        PlayLine(CompleteLineOf(l));
        if (portalArrows != null) portalArrows.target = l.portal != null ? l.portal.transform : null;
    }

    // 傳送門搬到玩家旁邊:從眼睛方向開始,依序試 0、±45、±90、±135、180 度;
    // 玩家到那裡中間不能有牆、那裡要有差不多平的地面。都不行就放在玩家腳下正前方(不檢查)
    void PlacePortalNearPlayer(Level l, float nearMeters = -1f)
    {
        if (player == null) return;
        float s = PlayerScale();
        float dist = (nearMeters > 0f ? nearMeters : l.portalNearMeters) * s;
        Vector3 from = player.position + Vector3.up * (0.15f * s);
        float yaw = head != null ? Mathf.Atan2(head.forward.x, head.forward.z) * Mathf.Rad2Deg : player.eulerAngles.y;
        // 往下一關的方向放,而且在玩家和下一關中間(不超過一半距離,至少 0.5 公尺)
        if (l.portalToward != null)
        {
            Vector3 to = l.portalToward.position - player.position; to.y = 0f;
            if (to.sqrMagnitude > 1e-6f)
            {
                yaw = Mathf.Atan2(to.x, to.z) * Mathf.Rad2Deg;
                dist = Mathf.Max(0.5f * s, Mathf.Min(dist, to.magnitude * 0.5f));
            }
        }
        int mask = ~(1 << 2);   // 玩家在 Ignore Raycast
        float[] tries = { 0f, 45f, -45f, 90f, -90f, 135f, -135f, 180f };
        Vector3 spot = player.position + Quaternion.Euler(0f, yaw, 0f) * Vector3.forward * dist;
        bool found = false;
        float fullDist = dist;
        // 遠的地方(例如 4.5 公尺)常被擋住或不平:先試原本距離,不行再試 2/3、1/3
        foreach (float mul in new[] { 1f, 0.66f, 0.33f })
        {
        if (found) break;
        dist = fullDist * mul;
        foreach (float a in tries)
        {
            Vector3 dir = Quaternion.Euler(0f, yaw + a, 0f) * Vector3.forward;
            if (Physics.SphereCast(from, 0.05f * s, dir, out _, dist, mask, QueryTriggerInteraction.Ignore)) continue;
            Vector3 p = player.position + dir * dist;
            if (!Physics.Raycast(p + Vector3.up * (1f * s), Vector3.down, out RaycastHit hit, 3f * s, mask, QueryTriggerInteraction.Ignore)) continue;
            if (hit.normal.y < 0.8f || Mathf.Abs(hit.point.y - player.position.y) > 0.5f * s) continue;
            spot = hit.point;
            found = true;
            break;
        }
        }
        Vector3 toPlayer = player.position - spot; toPlayer.y = 0f;
        l.portal.transform.SetPositionAndRotation(spot,
            toPlayer.sqrMagnitude > 1e-6f ? Quaternion.LookRotation(toPlayer.normalized, Vector3.up) : l.portal.transform.rotation);
        Physics.SyncTransforms();
        Log($"「{l.displayName}」的傳送門搬到玩家旁邊 {spot}" + (found ? "" : "(找不到空地,直接放正前方)"));
    }

    IEnumerator FinalRoutine(bool teleport)
    {
        busy = true;
        Log("三個任務都完成,傳回太空艙");
        if (active != null && active.portal != null) active.portal.SetActive(false);
        if (teleport && rocketSpawn != null) yield return Teleport(rocketSpawn);
        if (locomotion != null) locomotion.MoveBlockedBy = "回報太空艙";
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

    // ---------- 轉場音效 ----------

    AudioSource sfxSource;
    static AudioClip generatedWhoosh;

    void PlayTransitionSound()
    {
        if (sfxSource == null)
        {
            sfxSource = gameObject.AddComponent<AudioSource>();
            sfxSource.playOnAwake = false;
            sfxSource.spatialBlend = 0f;
        }
        var clip = transitionClip != null ? transitionClip : (generatedWhoosh != null ? generatedWhoosh : (generatedWhoosh = MakeWhoosh()));
        sfxSource.PlayOneShot(clip, transitionVolume);
    }

    // 「咻」:1.2 秒,過濾過的雜音由低往高掃再淡掉,底下墊一個往上滑的柔和音
    static AudioClip MakeWhoosh()
    {
        const int rate = 44100;
        const float len = 1.2f;
        int n = (int)(rate * len);
        var data = new float[n];
        var rnd = new System.Random(7);
        float lp = 0f, phase = 0f;
        for (int i = 0; i < n; i++)
        {
            float t = i / (float)rate;
            float p = t / len;
            float env = Mathf.Sin(Mathf.PI * Mathf.Pow(p, 0.7f));            // 慢慢起、慢慢收
            float cutoff = Mathf.Lerp(0.02f, 0.35f, p);                      // 一階低通係數:越來越亮
            lp += cutoff * ((float)rnd.NextDouble() * 2f - 1f - lp);
            phase += 2f * Mathf.PI * Mathf.Lerp(220f, 660f, p * p) / rate;
            data[i] = (lp * 1.6f + Mathf.Sin(phase) * 0.15f) * env * 0.7f;
        }
        var clip = AudioClip.Create("轉場(程式產生)", n, 1, rate, false);
        clip.SetData(data, 0);
        return clip;
    }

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

    // 傳送門範圍(水平方向)往外放寬 extraMeters(實際公尺)。腳底(身體中心)或眼睛正下方任一個在裡面就算:
    // 玩家看到自己已經站在光圈上時,身體中心可能還在後面
    bool InPortal(Level l, float extraMeters)
    {
        var box = l.portalZone.GetComponent<BoxCollider>();
        if (box == null) return l.portalZone.Contains(player.position);
        float extra = extraMeters * PlayerScale();
        Vector3 half = box.size * 0.5f;
        if (InPortalBox(l.portalZone.transform, box.center, half, extra, player.position)) return true;
        if (head == null) return false;
        Vector3 eye = head.position; eye.y = player.position.y;
        return InPortalBox(l.portalZone.transform, box.center, half, extra, eye);
    }

    static bool InPortalBox(Transform zone, Vector3 center, Vector3 half, float extra, Vector3 world)
    {
        Vector3 p = zone.InverseTransformPoint(world) - center;
        Vector3 s = zone.lossyScale;
        float ex = s.x > 1e-5f ? extra / s.x : extra, ez = s.z > 1e-5f ? extra / s.z : extra, ey = s.y > 1e-5f ? extra / s.y : extra;
        return Mathf.Abs(p.x) <= half.x + ex && Mathf.Abs(p.z) <= half.z + ez && Mathf.Abs(p.y) <= half.y + ey;
    }

    void Log(string msg)
    {
        if (logEvents) Debug.Log("[MissionHub] " + msg, this);
    }
}
