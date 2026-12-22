using TMPro;
using UnityEngine;

// 天敵(大笨鳥)回合,最小版。掛在 HeronRoot。
// Hidden(待命) → Approach(走向玩家) → Attack(一口一口咬) → 擋下夠多口就 Retreat(走回起點) → Hidden。
// 咬的時候膨脹不夠大 → 玩家被抓,天敵原地待命,等外部呼叫 ResetRound() 或 BeginApproach()。
// 不碰鏡頭、不移動玩家。天敵本身不應帶碰撞體。
public class HeronThreat : MonoBehaviour
{
    // Recoil = 天敵關:吃痛退開(甩頭擺身體,走到退開目標後停下看著玩家)
    public enum State { Hidden, Approach, Attack, Retreat, Recoil }
    // Stagger = 被擋下撞開;Strike = 沒擋下,撲出去咬(嘴碰到才算被抓,沒碰到就是咬空)
    public enum BitePhase { Waiting, Windup, Stagger, Strike }

    // ---- 事件與計數(每次按 Play 都會清空) ----
    public static event System.Action OnBiteWindup;
    public static event System.Action OnBiteBlocked;
    public static event System.Action OnPlayerCaught;
    public static event System.Action OnHeronGaveUp;
    // 天敵關用:嘴碰到玩家(Caught Ends Round 不勾時,取代被抓)、撲咬咬空、這一口的動作做完(擋下的撞開或撲咬結束)
    public static event System.Action OnBeakHit;
    public static event System.Action OnBiteMissed;
    public static event System.Action OnBiteFinished;
    // 走到玩家旁邊停下來、準備咬(進入 Attack)
    public static event System.Action OnStopToBite;
    // 預告中玩家跑出攻擊距離,這一口取消(Cancel Windup When Player Leaves 勾選時)
    public static event System.Action OnBiteCancelled;
    public static int CaughtCount;
    public static int GaveUpCount;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics()
    {
        OnBiteWindup = null;
        OnBiteBlocked = null;
        OnPlayerCaught = null;
        OnHeronGaveUp = null;
        OnBeakHit = null;
        OnBiteMissed = null;
        OnBiteFinished = null;
        OnStopToBite = null;
        OnBiteCancelled = null;
        CaughtCount = 0;
        GaveUpCount = 0;
    }

    [Header("參考")]
    [Tooltip("玩家的頭。請拖 OVRCameraRig/TrackingSpace/CenterEyeAnchor。沒拖就用 Main Camera。")]
    public Transform player;
    [Tooltip("膨脹輸入。請拖 Systems/Expansion。這個物件要是啟用的,真實膨脹才會有值。")]
    public ExpansionInput expansion;
    [Tooltip("模型的臉不是朝 HeronRoot 的前方(+Z)時,用這個角度修正(度)。走起來側著或倒著就調這個。")]
    public float modelYawOffsetDeg = 0f;

    [Header("開關")]
    [Tooltip("關掉 = 天敵不顯示、不計時、不發事件。重新打開會自動回到起點待命。")]
    public bool heronEnabled = true;
    [Tooltip("待命時要不要把天敵藏起來(看不到)。")]
    public bool hideWhenIdle = false;

    [Header("待命")]
    [Tooltip("勾選 = 待命一段隨機時間後自己出發;不勾 = 一直等,直到別的腳本呼叫 BeginApproach()。")]
    public bool useTimer = false;
    [Tooltip("勾選 Use Timer 時,待命幾秒後出發(在最小值與最大值之間隨機)。")]
    public Vector2 hiddenSeconds = new Vector2(8f, 15f);

    [Header("咬中判定")]
    [Tooltip("勾選 = 沒擋下時鳥會撲出去咬,嘴尖真的碰到玩家的頭才算被抓;沒碰到就是咬空,過一下再咬下一口。不勾 = 舊行為(沒擋下就直接算被抓)。需要 HeronNeckAim。")]
    public bool requireBeakContact = true;
    [Tooltip("嘴尖離玩家頭(眼睛)多近算咬到。以玩家的真實大小計(公尺),會自動乘上玩家目前的縮放。")]
    public float biteHitRadius = 0.15f;
    [Tooltip("沒擋下時,撲出去咬再縮回來的總時間(秒)。前 30% 是撲出去。")]
    public float strikeSeconds = 0.5f;
    [Tooltip("撲咬時間的前多少比例內碰到才算咬到(0~1)。脖子轉動有一點延遲,所以比撲出去的 30% 長一些。")]
    [Range(0f, 1f)] public float strikeContactPart = 0.6f;
    [Tooltip("勾選 = 咬空後往玩家走近「差的距離」再咬下一口,避免一直在原地咬空。")]
    public bool stepCloserAfterMiss = true;
    [Tooltip("咬空後一次最多往前走多遠。以玩家的真實大小計(公尺),會乘上玩家縮放。")]
    public float missStepMax = 0.4f;
    [Tooltip("等下一口時,玩家離開攻擊距離超過這麼多(公尺,世界座標)就重新走過去。")]
    public float reengageMargin = 0.1f;
    [Tooltip("勾選 = 預告(縮脖子)中玩家跑出攻擊距離 + Reengage Margin,這一口取消、重新追過去(玩家可以逃)")]
    public bool cancelWindupWhenPlayerLeaves = true;

    [Header("牆壁")]
    [Tooltip("勾選 = 鳥走路會被牆(陡的面)擋住,而且隔著牆不會咬。")]
    public bool blockByWalls = true;
    [Tooltip("哪些 Layer 算牆。")]
    public LayerMask wallMask = 1;   // Default
    [Tooltip("鳥身體的半徑(公尺,世界座標)。")]
    public float bodyRadius = 0.05f;
    [Tooltip("鳥身體的高度(公尺,世界座標,不含脖子往上伸的部分)。")]
    public float bodyHeight = 0.45f;
    [Tooltip("腳底多高以下的東西不擋(公尺,世界座標),小台階和地面起伏可以直接走上去。")]
    public float stepHeight = 0.05f;
    [Tooltip("撞到的面法線 y 大於這個值 = 地面或緩坡,不擋;小於等於 = 牆。0.6 約等於 53° 的坡。")]
    [Range(0f, 1f)] public float walkableNormalY = 0.6f;

    [Header("待命時左右走動(還沒出發前)")]
    [Tooltip("勾選 = 待命(還沒出發)時在原地左右來回走,停一下、轉回原本方向再走。天敵關由 HeronLevel 的 Idle Wander 決定")]
    public bool idleWander = false;
    [Tooltip("往左右各走多遠(公尺,世界;以一開始站的位置、面向的左右為準)")]
    [Min(0f)] public float idleWanderRange = 0.4f;
    [Tooltip("走路速度(公尺/秒,世界)")]
    [Min(0.01f)] public float idleWanderSpeed = 0.12f;
    [Tooltip("每走一段停多久(秒,隨機 最短~最長)")]
    public Vector2 idlePauseSeconds = new Vector2(1.5f, 4f);
    [Tooltip("轉身速度(度/秒)")]
    [Min(1f)] public float idleTurnSpeedDeg = 120f;
    bool idleInit, idleMoving;
    Vector3 idleAnchor, idleSide, idleTarget;
    float idleHomeYaw, idlePauseUntil;

    [Header("跨越高坎(被擋住就短跳過去)")]
    [Tooltip("勾選 = 走過來、退開時被牆擋住超過 Hop Stuck Seconds,就找前方可以站的地面短跳過去。不勾 = 舊行為(在牆邊等)")]
    public bool hopWhenStuck = false;
    [Tooltip("被擋住幾秒才跳(天敵自己的時鐘,慢動作時也會變慢)")]
    [Min(0f)] public float hopStuckSeconds = 1f;
    [Tooltip("跳之前先頓一下(秒,天敵的時鐘),身體往下蹲,讓玩家看得出它要跳")]
    [Min(0f)] public float hopPauseSeconds = 0.3f;
    [Tooltip("在空中幾秒(天敵的時鐘)")]
    [Min(0.05f)] public float hopAirSeconds = 0.5f;
    [Tooltip("最多能跳上多高的坎(公尺,世界,落點比起跳點高多少)")]
    [Min(0f)] public float hopMaxRise = 1.5f;
    [Tooltip("最多能往下跳多深(公尺,世界)")]
    [Min(0f)] public float hopMaxDrop = 2f;
    [Tooltip("往前找落點的範圍(公尺,世界,水平):最近、最遠")]
    public Vector2 hopForwardRange = new Vector2(0.15f, 1.2f);
    [Tooltip("跳躍弧線比起跳點和落點中比較高的那個再高多少(公尺)")]
    [Min(0f)] public float hopArcHeight = 0.25f;
    [Tooltip("落點離玩家至少多遠(公尺,世界,水平),不會跳到玩家嘴邊")]
    [Min(0f)] public float hopKeepAwayFromPlayer = 1f;
    [Tooltip("不能跳過去、不能落在裡面的範圍(例如實驗室,範圍要往上蓋過屋頂)。撞到的牆、落點、飛行路線碰到任何一個就不跳")]
    public GameZone[] hopForbiddenZones;
    [Tooltip("勾選 = Hop Forbidden Zones 也擋走路:天敵不會從外面走進這些範圍(例如實驗室,門洞、窗戶、縫都進不去),碰到範圍就沿著邊滑")]
    public bool forbiddenZonesBlockWalking = false;
    [Tooltip("跳之前蹲下的角度(度,往前傾)")]
    public float hopCrouchTiltDeg = 12f;

    [Header("貼地")]
    [Tooltip("勾選 = 走路時腳底跟著地面高低。")]
    public bool snapToGround = true;
    [Tooltip("哪些 Layer 算地面。")]
    public LayerMask groundMask = 1;   // Default
    [Tooltip("從腳底往上多高開始往下量地面(公尺)。能爬上的最大台階;太大會站到頭上方的東西上。")]
    public float groundCastHeight = 0.15f;
    [Tooltip("往腳底下量多深(公尺)。")]
    public float groundCastDepth = 3f;
    [Tooltip("模型浮起來或陷進地面時調這個(公尺)。")]
    public float groundOffset = 0f;
    [Tooltip("高度跟上地面的速度,越大越貼、越小越平滑。")]
    public float groundFollowSpeed = 12f;

    [Header("觸發區域")]
    [Tooltip("勾選 = 玩家進到區域裡天敵才會出發。區域優先用 StageManager 的「天敵區域邊界」,沒標就用「廢棄實驗室邊界」;兩個都沒有 = 不限制。")]
    public bool requireZone = true;
    [Tooltip("留空會自動找場景裡的 StageManager。")]
    public StageManager stages;
    [Tooltip("玩家剛進區域後,等幾秒出發(在最小值與最大值之間隨機)。之後每一輪仍用 Hidden Seconds。")]
    public Vector2 enterDelaySeconds = new Vector2(1.5f, 3f);
    [Tooltip("勾選 = 玩家在天敵走過來或咬的途中離開區域,天敵就走回起點(不算放棄)。")]
    public bool retreatWhenPlayerLeaves = true;

    [Header("移動")]
    [Tooltip("走路速度(公尺/秒)。走向玩家和走回起點都用這個。")]
    public float walkSpeed = 1.2f;
    [Tooltip("轉身速度(度/秒)。")]
    public float turnSpeedDeg = 360f;
    [Tooltip("離玩家頭部的水平距離剩多少公尺時停下來開始咬。")]
    public float attackDistance = 0.9f;

    [Header("防禦判定")]
    [Tooltip("膨脹程度(0~1)要到多少才擋得住一口。")]
    public float expandThreshold = 0.6f;
    [Tooltip("擋下一口後,雙手要先收回到膨脹程度低於這個值,下一口才算數。逼玩家每一口都重新撐開。")]
    public float rearmBelow = 0.3f;
    [Tooltip("膨脹會隨時間衰退,逼玩家抓時機撐開。開啟時擋下後由衰退機制要求收手,rearmBelow 只在鍵盤測試模式使用。")]
    public bool enableExpansionDecay = true;
    [Tooltip("勾選 = 一開始(Awake)就把 Expansion 的衰退設成 Enable Expansion Decay(舊行為,整個場景一直有衰退)。" +
             "不勾 = 不動 Expansion 的衰退,交給天敵關控制器只在天敵關裡打開")]
    public bool setExpansionDecayOnAwake = true;
    [Tooltip("擋下一口後,膨脹在幾秒內洩掉。")]
    public float blockDeflateSeconds = 0.4f;
    [Tooltip("擋得下時在玩家周圍顯示防禦網。")]
    public bool showDefenseNet = true;
    [Tooltip("判定時看「預告結束前這麼多秒」內膨脹的最大值,避免手抖一下就失敗。")]
    public float biteGraceSeconds = 0.15f;
    [Tooltip("勾選 = 預告(慢動作)中,玩家膨脹到擋得住、撐住 Hold Seconds To Strike 秒,天敵馬上咬下去(結果 = 擋下),不用等預告結束;不勾 = 舊行為(預告結束才判定)")]
    public bool strikeAsSoonAsHeld = false;
    [Tooltip("膨脹要連續撐住幾秒(真實)天敵才咬下去")]
    [Min(0f)] public float holdSecondsToStrike = 0.4f;
    [Tooltip("撐住的時候膨脹掉到門檻以下這麼短的時間(真實秒)不算放掉,撐住的計時不重來(手肘追蹤抖一下)。0 = 一掉就重來")]
    [Min(0f)] public float holdDropToleranceSeconds = 0.2f;
    [Tooltip("判定看「預告結束前這麼多秒(真實)」內膨脹的最大值;和 Bite Grace Seconds 取大的。2026-12-22 紀錄:最後半秒手肘從 0.46 掉到 0.28 就失敗")]
    [Min(0f)] public float judgeWindowSeconds = 0.6f;

    /// 天敵關:true = 預告的倒數暫停(天敵停在現在的姿勢,不會撲出去),讓玩家熟悉膨脹手勢。撐住就咬(擋下)照常判定
    public bool WindupPaused { get; set; }

    [Header("咬的節奏")]
    [Tooltip("停下來之後,等幾秒才咬第一口。")]
    public float firstBiteDelay = 1.0f;
    [Tooltip("每一口咬下前的預告動作(後仰、後退)持續幾秒。這段時間就是玩家反應的時間。")]
    public float windupSeconds = 0.6f;
    [Tooltip("預告時往後退幾公尺。")]
    public float windupBackDistance = 0.25f;
    [Tooltip("預告時身體往後仰幾度。")]
    public float windupTiltDeg = 25f;
    [Tooltip("往前撲幾公尺。擋下時撲出去會被彈回原位;被抓時撲出去就停在那裡。")]
    public float lungeDistance = 0.3f;
    [Tooltip("咬下去時身體依玩家頭的高度自動往前傾,讓嘴碰得到。關掉 = 固定前傾 windupTiltDeg 的一半。")]
    public bool autoBiteLean = true;
    [Tooltip("自動前傾的上限(度),可以超過 90,身體會繞髖部往下彎。")]
    public float maxBiteLeanDeg = 140f;
    [Tooltip("被抓時往前撲出去要花幾秒。")]
    public float caughtLungeSeconds = 0.12f;
    [Tooltip("往前撲時,和玩家頭部的水平距離至少要留幾公尺,不會撲到臉上。")]
    public float lungeMinHeadDistance = 0.5f;
    [Tooltip("被擋下後被撞開、站不穩的時間(秒)。")]
    public float staggerSeconds = 0.4f;
    [Tooltip("被撞開結束後,隔幾秒再咬下一口。")]
    public float biteInterval = 3f;
    [Tooltip("被擋下幾口後放棄、走回起點。")]
    public int bitesToGiveUp = 3;

    [Header("被螞蟻攻擊(由別的腳本寫入,例如 HeronSuppressor)")]
    [Tooltip("身上螞蟻的比例 0~1。0 = 不受影響(預設)。走過來和咬空後補步的速度 ×(1 - 這個值)。撲咬、撞開、走回起點都不受影響,也不會因此放棄。")]
    [Range(0f, 1f)] public float suppression01 = 0f;
    [Tooltip("被迫停住(身上螞蟻到上限):原地不走、不轉身、不咬(正在預告的這一口取消;已經撲出去的照常做完),直到解除。甩頭由 HeronNeckAim 表現。")]
    public bool forcedStop = false;
    [Tooltip("預告被取消後,解除停住再隔幾秒才重新預告。")]
    public float interruptedRetrySeconds = 1f;
    [Tooltip("勾選 = 被迫停住時先往遠離玩家的方向跑開躲避(會被牆擋),跑到 Flee Distance 就停下;解除後再走回來。不勾 = 原地停住甩頭(舊行為)。")]
    public bool fleeOnStun = false;
    [Tooltip("跑開的速度(公尺/秒)")]
    public float fleeSpeed = 0.6f;
    [Tooltip("跑開多遠就停下(公尺)")]
    public float fleeDistance = 2f;
    [HideInInspector] public int antsOnBody;   // 只給頭上的除錯文字用
    [HideInInspector] public int antsMax;

    [Header("天敵自己的速度(慢動作)")]
    [Tooltip("只讓天敵變慢:1 = 正常,0.2 = 慢 5 倍。走路、轉身、咬的節奏、脖子都照這個倍率;玩家、螞蟻、整個遊戲的時間(Time.timeScale)都不受影響。")]
    [Range(0.01f, 1f)] public float heronTimeScale = 1f;

    // 天敵自己的時鐘:每幀加上 Time.deltaTime × heronTimeScale。各階段的計時都用它,慢動作時預告、撞開等時間會跟著拉長
    public float HeronTime { get; private set; }
    public float HeronDeltaTime => Time.deltaTime * heronTimeScale;

    [Header("天敵關(由 HeronLevel 控制;不勾 = 舊行為)")]
    [Tooltip("追人速度(公尺/秒,世界座標)。Use Chase Speed 打勾時,走向玩家和咬空後補步都用這個速度")]
    public float chaseSpeed = 0.6f;
    public bool useChaseSpeed = false;
    [Tooltip("打勾 = 只走近、不咬:走到離玩家 Hold Distance(公尺,世界,水平)就停下來看著玩家")]
    public bool approachOnly = false;
    public float holdDistance = 4f;
    [Tooltip("預告長度改用真實秒數(不受 Heron Time Scale 影響,慢動作時也是這麼久)。0 = 用 Windup Seconds(天敵時間)")]
    [Min(0f)] public float windupRealSeconds = 0f;
    [Tooltip("預告用真實秒數時:往後縮的姿勢改用天敵時間計算,天敵時間走這麼多秒就縮到底(慢動作越慢,縮得越慢;何時撲出去仍看真實秒數)。0 = 舊行為(姿勢跟著真實秒數)")]
    [Min(0f)] public float windupPoseHeronSeconds = 0f;
    [Tooltip("不勾 = 嘴碰到玩家不算被抓:不停住、不顯示失敗畫面,只發 OnBeakHit 事件,撲咬動作照常做完")]
    public bool caughtEndsRound = true;
    [Tooltip("每一口做完(擋下的撞開、撲咬)後原地吃痛甩頭幾秒(天敵時間),期間不走不咬,之後玩家還在攻擊距離內就再咬一口。0 = 舊行為(照 Bite Interval 等下一口)")]
    [Min(0f)] public float painSecondsAfterBite = 0f;
    [Tooltip("退開時走路的速度(公尺/秒,世界)")]
    public float recoilSpeed = 0.6f;
    [Tooltip("吃痛時身體左右擺動的角度(度)")]
    public float painBodySwayDeg = 10f;
    [Tooltip("吃痛時身體擺動的速度(次/秒)")]
    public float painBodySwayHz = 2.5f;
    [Tooltip("被舌頭打中紅黃標靶時,身體往「打中位置的反方向」彎折的角度(度)。以嘴尖(標靶的中心)為準:打在右邊 → 往左彎")]
    public float hitFlinchDeg = 35f;
    [Tooltip("2026-12-22:彎折時頭和身體轉開的比例(1 = 跟彎折一樣多度)。從玩家正面看,轉開比滾動明顯")]
    public float hitFlinchYawMul = 1f;
    [Tooltip("彎過去、停住、再回正一共幾秒(秒,真實時間;天敵慢動作時也照常彎)。不會左右搖擺")]
    [Min(0.05f)] public float hitFlinchSeconds = 1.1f;
    [Tooltip("(2026-12-22 起不用了:彎折不再左右搖擺)")]
    [Min(0.1f)] public float hitFlinchSwayHz = 2.2f;
    [Tooltip("彎到底後停住多久(佔 Hit Flinch Seconds 的比例),之後平順回正")]
    [Range(0f, 0.9f)] public float hitFlinchHoldPart = 0.3f;
    [Tooltip("勾選 = 退開到位停下後也一直吃痛擺身體、甩頭(天敵關在兩次遭遇之間自動設定)")]
    public bool painAfterRecoilArrived = false;

    [Header("聲音與震動")]
    [Tooltip("擋下一口時讓兩隻手把震動。")]
    public bool hapticOnBlocked = true;
    [Tooltip("震動強度(0~1)。")]
    public float hapticAmplitude = 0.7f;
    [Tooltip("震動持續幾秒。")]
    public float hapticSeconds = 0.2f;
    [Tooltip("被咬中時讓兩隻手把震動。")]
    public bool hapticOnCaught = true;
    [Tooltip("被咬中的震動強度(0~1)。")]
    public float caughtHapticAmplitude = 1f;
    [Tooltip("被咬中的震動持續幾秒。")]
    public float caughtHapticSeconds = 0.5f;
    [Tooltip("預告(準備咬)開始時播放的音效(可不填)。")]
    public AudioClip windupClip;
    [Tooltip("擋下時播放的音效(可不填)。")]
    public AudioClip blockedClip;
    [Tooltip("用哪個 AudioSource 播音效(可不填,沒填就不播)。")]
    public AudioSource audioSource;

    [Header("除錯文字(測試用)")]
    [Tooltip("在天敵頭上顯示目前階段的文字。正式版關掉。")]
    public bool showDebugLabel = true;
    [Tooltip("文字離天敵腳底多高(公尺)。")]
    public float labelHeight = 0.8f;
    [Tooltip("文字大小。1 大約是 10 公分高。")]
    public float labelFontSize = 1f;

    // ---- 給 IntegrationCheck 看 ----
    public State CurrentState { get; private set; } = State.Hidden;
    public BitePhase CurrentBitePhase { get; private set; } = BitePhase.Waiting;
    public int BlockedCount => blockedCount;

    // ---- 給 DefenseNet 看 ----
    // 現在被咬的話擋不擋得下
    public bool WouldBlock => heronEnabled && ReadExpand() >= expandThreshold;
    // 目前的防禦還能維持幾秒
    public float DefenseSecondsLeft => (expansion != null && !DebugInput.Active)
        ? expansion.SecondsAboveThreshold(expandThreshold) : float.PositiveInfinity;

    // 還沒校準完就不出發;鍵盤測試模式不需要校準
    // 按鈕膨脹(useGripButtons)不用校準,IsCalibrating 一律 false
    bool CalibrationPending => expansion != null && expansion.IsCalibrating && !DebugInput.Active;
    public float DefenseProgress01 => bitesToGiveUp > 0 ? Mathf.Clamp01(blockedCount / (float)bitesToGiveUp) : 0f;

    // ---- 給 HeronNeckAim 看(唯讀,不影響原本行為) ----
    // 撞開(Stagger)時間裡,前面這一段比例是往前撲,後面是被彈回
    public const float StaggerLungePart = 0.3f;
    // 被抓後原地咬住待命中(直到 ResetRound / BeginApproach)
    public bool IsCaught => waitingAfterCatch;
    // 這一口撲到底時身體往前傾的角度(度)
    public float BiteLeanDeg => biteLeanDeg;
    // 沒有傾斜時的旋轉 = 面向 × 模型修正(給 HeronHipLean 用)
    public Quaternion UprightRotation => Quaternion.Euler(0f, yaw, 0f) * Quaternion.Euler(0f, modelYawOffsetDeg, 0f);
    // 預告進度 0~1(不在預告時是 0)
    public float WindupProgress01 => (CurrentState == State.Attack && CurrentBitePhase == BitePhase.Windup)
        ? (windupReal
            ? (windupPoseHeronSeconds > 0f ? Mathf.Clamp01((HeronTime - windupStart) / windupPoseHeronSeconds)
               : windupRealLen > 0f ? Mathf.Clamp01((Time.time - windupRealStart) / windupRealLen) : 1f)
            : (windupSeconds > 0f ? Mathf.Clamp01((HeronTime - windupStart) / windupSeconds) : 1f))
        : 0f;
    // 這一口的預告還剩幾秒(用真實時間計時時是真實秒,否則是天敵時間秒)
    float WindupSecondsLeft => windupReal ? windupRealStart + windupRealLen - Time.time : phaseEnd - HeronTime;
    /// 預告中、用真實秒數計時時,還剩幾秒(真實)就撲出去;不是這種情況 = -1(給天敵關的時機判定用)
    public float WindupRealSecondsLeft => (CurrentState == State.Attack && CurrentBitePhase == BitePhase.Windup && windupReal)
        ? Mathf.Max(0f, WindupSecondsLeft) : -1f;

    /// 天敵關:這一口預告開始後(OnBiteWindup 裡)改這一口的預告長度(真實秒)和縮脖子姿勢的長度(天敵時間秒)
    public void SetWindupLength(float realSeconds, float poseHeronSeconds)
    {
        windupPoseHeronSeconds = Mathf.Max(0f, poseHeronSeconds);
        if (CurrentState == State.Attack && CurrentBitePhase == BitePhase.Windup && windupReal)
            windupRealLen = Mathf.Max(0.05f, realSeconds);
    }
    // 撞開進度 0~1(不在撞開時是 0)
    public float StaggerProgress01 =>
        (CurrentState == State.Attack && CurrentBitePhase == BitePhase.Stagger)
            ? (staggerSeconds > 0f ? Mathf.Clamp01((HeronTime - staggerStart) / staggerSeconds) : 1f)
        : (CurrentState == State.Attack && CurrentBitePhase == BitePhase.Strike)
            ? (strikeSeconds > 0f ? Mathf.Clamp01((HeronTime - staggerStart) / strikeSeconds) : 1f)
        : 0f;
    // 停下來咬的位置
    public Vector3 AttackPosition => attackPos;
    // 給定「停下位置到玩家頭的水平距離」,這一口會往前撲幾公尺(ResolveBite 用同一個公式)
    public float PredictLunge(float flatDistToHead)
    {
        return Mathf.Clamp(Mathf.Min(lungeDistance, flatDistToHead - lungeMinHeadDistance), 0f, lungeDistance);
    }

    Vector3 home;
    Quaternion homeRotation;
    float yaw;                  // 天敵面向(不含模型修正與後仰)
    Vector3 attackPos;          // 停下來咬的位置
    float phaseEnd;             // 目前這段(待命/等待/預告/撞開)結束的時間
    float hiddenUntil = float.PositiveInfinity;
    int blockedCount;
    float judgeMax;             // 預告最後一小段時間內的膨脹最大值
    float lungeActual;          // 這一口實際往前撲的距離
    float biteLeanDeg;          // 這一口撲到底時身體往前傾的角度
    HeronNeckAim neckAim;       // 用來算嘴要碰到頭需要多少前傾(可以沒有)
    float windupStart;
    float staggerStart;
    bool calibrationHeld;       // 曾因校準而暫停出發,校準完要重新計時
    bool expandLocked;          // 擋下後,等玩家先收手才恢復讀膨脹
    public bool ExpandLocked => expandLocked;   // 給天敵關的預告紀錄看
    bool waitingAfterCatch;     // 被抓後原地待命,不自己計時出發
    float caughtStart;          // 被抓的時間(撲出去的動作從這裡開始)
    float hapticStopAt = -1f;
    bool lastEnabled;
    bool warnedNoExpansion;

    Renderer[] renderers;
    bool[] rendererWasEnabled;
    TextMeshPro label;

    void Awake()
    {
        home = transform.position;
        homeRotation = transform.rotation;
        neckAim = GetComponent<HeronNeckAim>();
        if (expansion != null && setExpansionDecayOnAwake) expansion.useDecay = enableExpansionDecay;
        if (showDefenseNet && GetComponent<DefenseNet>() == null) gameObject.AddComponent<DefenseNet>();
        yaw = transform.eulerAngles.y - modelYawOffsetDeg;

        renderers = GetComponentsInChildren<Renderer>(true);
        rendererWasEnabled = new bool[renderers.Length];
        for (int i = 0; i < renderers.Length; i++) rendererWasEnabled[i] = renderers[i].enabled;

        var cols = GetComponentsInChildren<Collider>(true);
        if (cols.Length > 0)
            Debug.LogWarning($"[HeronThreat] HeronRoot 底下有 {cols.Length} 個碰撞體(例如 {cols[0].name}),可能擋到舌頭或爬行。請移除,或放到 Ignore Raycast 層。", this);
    }

    void Start()
    {
        if (player == null && Camera.main != null)
        {
            player = Camera.main.transform;
            Debug.LogWarning("[HeronThreat] 沒有指定 Player,改用 Main Camera:" + player.name, this);
        }
        if (stages == null) stages = FindAnyObjectByType<StageManager>();
        if (requireZone && !ZoneActive)
            Debug.LogWarning("[HeronThreat] 勾了 Require Zone,但 StageManager 沒有天敵區域或廢棄實驗室邊界(要跑 Lizard > Setup Game),所以不限制區域。", this);
        lastEnabled = heronEnabled;
        EnterHidden(true);
    }

    void OnDisable()
    {
        StopHaptics();
        if (label != null) label.gameObject.SetActive(false);
    }

    void OnDestroy()
    {
        if (label != null) Destroy(label.gameObject);
    }

    void Update()
    {
        HeronTime += HeronDeltaTime;
        if (hapticStopAt > 0f && Time.time >= hapticStopAt) StopHaptics();

        if (heronEnabled != lastEnabled)
        {
            lastEnabled = heronEnabled;
            if (heronEnabled) ResetRound();
            else { SetVisible(false); StopHaptics(); }
        }

        if (heronEnabled)
        {
            // 擋下一口後,玩家的真實膨脹要先掉到 rearmBelow 以下一次才解鎖
            if (expandLocked && RawExpand() < rearmBelow) expandLocked = false;

            // 跳的途中:各狀態暫停,位置由跳躍弧線決定(落地時自己貼地)
            if (!TickHop())
            {
                switch (CurrentState)
                {
                    case State.Hidden:   TickHidden(); break;
                    case State.Approach: TickApproach(); break;
                    case State.Attack:   TickAttack(); break;
                    case State.Retreat:  TickRetreat(); break;
                    case State.Recoil:   TickRecoil(); break;
                }
                if (!Hopping) SnapToGround();
            }
        }

        UpdateLabel();
    }

    // ================= 貼地 =================
    // 各狀態只管水平位置;這裡每幀往下量地面高度,把腳底(HeronRoot 原點)貼上去。
    // 在 Update 最後做,HeronHipLean / HeronNeckAim 的 LateUpdate 才會用到貼地後的位置。

    static readonly RaycastHit[] groundHits = new RaycastHit[16];
    float groundY;
    bool hasGroundY;

    void SnapToGround()
    {
        if (!snapToGround || groundMask.value == 0) return;

        Vector3 p = transform.position;
        float reference = hasGroundY ? groundY : p.y;
        // 至少要比「直接走上去的坎」高一點,不然走上坎之後射線從石頭裡面打,量不到上面的地面
        float castHeight = Mathf.Max(groundCastHeight, stepHeight + 0.05f);
        Vector3 origin = new Vector3(p.x, reference + castHeight, p.z);
        int count = Physics.RaycastNonAlloc(origin, Vector3.down, groundHits, castHeight + groundCastDepth,
                                            groundMask, QueryTriggerInteraction.Ignore);
        float best = float.MaxValue;
        float targetY = 0f;
        for (int i = 0; i < count; i++)
        {
            var c = groundHits[i].collider;
            if (c.transform.IsChildOf(transform)) continue;
            if (player != null && c.transform.IsChildOf(player.root)) continue;
            if (groundHits[i].distance < best) { best = groundHits[i].distance; targetY = groundHits[i].point.y; }
        }
        if (best == float.MaxValue) return;   // 下面沒有地面:維持原本高度

        targetY += groundOffset;
        if (!hasGroundY) { groundY = targetY; hasGroundY = true; }
        else groundY = Mathf.Lerp(groundY, targetY, 1f - Mathf.Exp(-groundFollowSpeed * Time.deltaTime));

        p.y = groundY;
        transform.position = p;
    }

    // ================= 公開操作 =================

    [ContextMenu("BeginApproach(開始接近)")]
    public void BeginApproach()
    {
        if (!Application.isPlaying) { Debug.LogWarning("[HeronThreat] 請在 Play 時使用。", this); return; }
        if (!heronEnabled) return;
        if (player == null) { Debug.LogWarning("[HeronThreat] 沒有 Player,無法接近。", this); return; }

        ClearRoundValues();
        SetVisible(true);
        CurrentState = State.Approach;
        LogPhase("出發,走向玩家");
    }

    [ContextMenu("ResetRound(回起點待命)")]
    public void ResetRound()
    {
        if (!Application.isPlaying) { Debug.LogWarning("[HeronThreat] 請在 Play 時使用。", this); return; }
        StopHaptics();
        AbortHop();
        transform.SetPositionAndRotation(home, homeRotation);
        yaw = homeRotation.eulerAngles.y - modelYawOffsetDeg;
        EnterHidden(true);
    }

    public void SetHome(Vector3 pos)
    {
        home = pos;
        transform.position = pos;
    }

    // 換起點,連方向一起(只用 Y 軸):之後待命、ResetRound 都用這個位置和方向
    // rot 的前方 = 天敵臉朝的方向(模型轉角 modelYawOffsetDeg 這裡自己加)
    public void SetHome(Vector3 pos, Quaternion rot)
    {
        float y = rot.eulerAngles.y;
        home = pos;
        homeRotation = Quaternion.Euler(0f, y + modelYawOffsetDeg, 0f);
        yaw = y;
        hasGroundY = false;
        transform.SetPositionAndRotation(pos, homeRotation);
    }

    // ================= 天敵關用 =================

    // 正在吃痛(退開途中,或一口做完後原地甩頭):HeronNeckAim 照被迫停住的幅度甩頭
    public bool PainShaking =>
        (CurrentState == State.Recoil && recoilPain && (!recoilArrived || painAfterRecoilArrived)) ||
        (CurrentState == State.Attack && CurrentBitePhase == BitePhase.Waiting && HeronTime < painUntil);
    public bool RecoilArrived => CurrentState == State.Recoil && recoilArrived;

    Vector3 recoilTarget;
    bool recoilArrived;
    bool recoilPain = true;   // false = 只是走開(天敵關第二次遭遇前退到噴射打不到的距離),不甩頭擺身體
    float recoilStuckTime;
    float painUntil = float.NegativeInfinity;
    bool strikeHit;            // 這一口撲咬已經碰到玩家(Caught Ends Round 不勾時)
    bool windupReal;           // 這一口的預告用真實時間計時
    float windupRealStart, windupRealLen;

    // 吃痛退開:從目前位置走到 target(會被牆擋;卡住 3 秒就停在原地),途中甩頭擺身體,到了停下看著玩家
    public void BeginRecoil(Vector3 target, bool pain = true)
    {
        recoilPain = pain;
        if (!heronEnabled) return;
        if (CurrentState == State.Attack) transform.position = attackPos;   // 預告的後退位移歸零
        CurrentBitePhase = BitePhase.Waiting;
        judgeMax = 0f;
        stepPending = false;
        recoilTarget = target;
        recoilArrived = false;
        recoilStuckTime = 0f;
        CurrentState = State.Recoil;
        LogPhase($"吃痛退開,走向 {target:F2}");
    }

    // 取消攻擊(天敵關 B → A):回到接近狀態(Approach Only 打勾時就停在原地附近看著玩家),不算放棄
    public void CancelAttackToApproach()
    {
        if (CurrentState == State.Attack) transform.position = attackPos;
        CurrentBitePhase = BitePhase.Waiting;
        judgeMax = 0f;
        stepPending = false;
        painUntil = float.NegativeInfinity;
        if (CurrentState != State.Hidden) CurrentState = State.Approach;
        ApplyRotation(0f);
        LogPhase("取消攻擊,回到接近");
    }

    void TickRecoil()
    {
        Vector3 pos = transform.position;
        if (!recoilArrived)
        {
            Vector3 to = Flat(recoilTarget - pos);
            float dist = to.magnitude;
            float step = recoilSpeed * HeronDeltaTime;
            if (dist <= Mathf.Max(step, 0.005f))
            {
                recoilArrived = true;
                LogPhase("退開到位,停下");
            }
            else
            {
                TurnToward(to);
                Vector3 moved = MoveWithWalls(pos, to / dist * Mathf.Min(step, dist));
                bool stuck = Flat(moved - pos).magnitude < step * 0.2f;
                if (stuck)
                {
                    recoilStuckTime += HeronDeltaTime;
                    if (recoilStuckTime > 3f) { recoilArrived = true; LogPhase("退開的路被牆擋住,停在這裡"); }
                }
                else recoilStuckTime = 0f;
                transform.position = moved;
                ApplyRotation(0f);
                if (!recoilArrived && NoteStuckForHop(stuck, to)) recoilStuckTime = 0f;
                return;
            }
        }
        // 到了:轉過來看著玩家
        if (player != null)
        {
            Vector3 toPlayer = Flat(player.position - transform.position);
            if (toPlayer.sqrMagnitude > 0.000001f) TurnToward(toPlayer);
        }
        ApplyRotation(0f);
    }

    float MoveSpeed => useChaseSpeed ? chaseSpeed : walkSpeed;

    // ================= 跨越高坎 =================
    // 走過來(Approach)、退開(Recoil)時被牆擋住超過 hopStuckSeconds:往前找可以站的地面,
    // 頓一下(蹲)→ 沿弧線飛過去 → 落地。不能跳:撞到的牆、落點、飛行路線碰到 hopForbiddenZones(實驗室),
    // 落點太陡、上方空間不夠、離玩家太近、坎比 hopMaxRise 高。跳的途中狀態不變(只是暫停各狀態的動作),落地後接著做。

    enum HopPhase { None, Pause, Air }
    HopPhase hopPhase;
    float hopStuckTime, hopPhaseStart, hopApexY;
    Vector3 hopFrom, hopTo, hopDir;
    string lastHopFail;
    public bool Hopping => hopPhase != HopPhase.None;

    // blocked = 這一幀被擋住;回傳 true = 開始跳了
    bool NoteStuckForHop(bool blocked, Vector3 dir)
    {
        if (!hopWhenStuck || !blocked || Hopping) { hopStuckTime = 0f; if (!blocked) lastHopFail = null; return false; }
        hopStuckTime += HeronDeltaTime;
        if (hopStuckTime < hopStuckSeconds) return false;
        hopStuckTime = 0f;
        return TryStartHop(dir);
    }

    void AbortHop()
    {
        hopPhase = HopPhase.None;
        hopStuckTime = 0f;
        lastHopFail = null;
    }

    bool TryStartHop(Vector3 dir)
    {
        dir = Flat(dir);
        if (dir.sqrMagnitude < 1e-8f) return false;
        dir.Normalize();
        Vector3 pos = transform.position;
        Vector3 feet = pos - Vector3.up * groundOffset;

        float minD = hopForwardRange.x;
        if (CastWall(pos, dir, Mathf.Max(hopForwardRange.y, 0.05f), out RaycastHit wall))
        {
            if (InHopForbidden(wall.point)) return HopFailed("前面是禁止跳的範圍(實驗室)");
            minD = Mathf.Max(minD, wall.distance + bodyRadius * 2f);
        }

        string why = "前方找不到可以站的地面";
        for (float d = minD; d <= hopForwardRange.y + 1e-4f; d += 0.05f)
        {
            if (!FindHopLanding(feet + dir * d, feet.y, out Vector3 land, ref why)) continue;
            Vector3 to = land + Vector3.up * groundOffset;
            // 中間的石脊可能比起跳點、落點都高:跳的高度看整條路線上最高的地面
            float pathTop = HopPathTop(feet, land);
            if (pathTop - feet.y > hopMaxRise) { why = $"中間的坎太高(> {hopMaxRise:F2} m)"; continue; }
            float apex = Mathf.Max(Mathf.Max(pos.y, to.y), pathTop + groundOffset) + hopArcHeight;
            if (!HopArcClear(pos, to, apex, ref why)) continue;
            hopFrom = pos; hopTo = to; hopApexY = apex; hopDir = dir;
            hopPhase = HopPhase.Pause;
            hopPhaseStart = HeronTime;
            lastHopFail = null;
            LogPhase($"被擋住 {hopStuckSeconds:F1} 秒,頓一下後跳過去:前進 {d:F2} m、高低差 {land.y - feet.y:+0.00;-0.00} m,落點 {to:F2}");
            return true;
        }
        return HopFailed(why);
    }

    bool HopFailed(string why)
    {
        if (why != lastHopFail) LogPhase("被擋住,想跳但" + why + ",在牆邊等");
        lastHopFail = why;
        return false;
    }

    bool FindHopLanding(Vector3 c, float fromY, out Vector3 land, ref string why)
    {
        land = default;
        float top = fromY + hopMaxRise + bodyHeight;
        float len = hopMaxRise + bodyHeight + hopMaxDrop;
        int n = Physics.RaycastNonAlloc(new Vector3(c.x, top, c.z), Vector3.down, groundHits, len, groundMask, QueryTriggerInteraction.Ignore);
        float best = float.MaxValue;
        RaycastHit bh = default;
        for (int i = 0; i < n; i++)
        {
            if (IgnoredCollider(groundHits[i].collider) || groundHits[i].distance <= 0f) continue;
            if (groundHits[i].distance < best) { best = groundHits[i].distance; bh = groundHits[i]; }
        }
        if (best == float.MaxValue) { why = "前方沒有地面"; return false; }
        if (bh.normal.y <= walkableNormalY) { why = "落點太陡"; return false; }
        if (bh.point.y - fromY > hopMaxRise) { why = $"坎太高(> {hopMaxRise:F2} m)"; return false; }
        if (InHopForbidden(bh.point) || InHopForbidden(bh.point + Vector3.up * bodyHeight)) { why = "落點在禁止範圍(實驗室)"; return false; }
        if (player != null && Flat(player.position - bh.point).magnitude < hopKeepAwayFromPlayer) { why = "落點離玩家太近"; return false; }
        if (HopBodyOverlaps(bh.point)) { why = "落點上方空間不夠"; return false; }
        land = bh.point;
        return true;
    }

    // 跳躍路線:先往上(前 45% 升到最高,一開始快)、升到大半才開始往前(25%～85%)、最後落下(55% 以後)。
    // 天敵貼著直壁起跳,要先升過坎頂才往前,不然會撞到坎的邊緣
    Vector3 HopPos(float t)
    {
        float s = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.25f, 0.85f, t));
        Vector3 p = Vector3.Lerp(hopFrom, hopTo, s);
        if (t < 0.45f)
        {
            float u = t / 0.45f;
            p.y = Mathf.Lerp(hopFrom.y, hopApexY, 1f - (1f - u) * (1f - u));
        }
        else if (t < 0.55f) p.y = hopApexY;
        else
        {
            float u = (t - 0.55f) / 0.45f;
            p.y = Mathf.Lerp(hopApexY, hopTo.y, u * u);
        }
        return p;
    }

    bool HopArcClear(Vector3 from, Vector3 to, float apex, ref string why)
    {
        Vector3 sf = hopFrom, st = hopTo; float sa = hopApexY;
        hopFrom = from; hopTo = to; hopApexY = apex;
        bool ok = true;
        for (int i = 1; i <= 19 && ok; i++)
        {
            float t = i / 20f;
            Vector3 p = HopPos(t);
            // 剛起跳、快落地時腳底貼近地面,斜坡上會碰到地面,不算擋住
            if (Mathf.Abs(p.y - from.y) < 0.06f && t < 0.5f) continue;
            if (Mathf.Abs(p.y - to.y) < 0.06f && t > 0.5f) continue;
            // 還在起跳點正上方、還沒高過 stepHeight:這是天敵本來就站著的空間
            // (坎低於 stepHeight 的部分不擋,天敵的腳可能已經陷在岩壁底部裡)
            if (Flat(p - from).magnitude < bodyRadius && p.y - from.y <= stepHeight + 0.05f) continue;
            Vector3 feet = p - Vector3.up * groundOffset;
            if (InHopForbidden(feet) || InHopForbidden(feet + Vector3.up * bodyHeight)) { why = "飛行路線經過禁止範圍(實驗室)"; ok = false; }
            else if (HopBodyOverlaps(feet, 0.6f)) { why = "飛行路線上有東西擋住(天花板或更高的牆)"; ok = false; }
        }
        hopFrom = sf; hopTo = st; hopApexY = sa;
        return ok;
    }

    // 起跳點到落點之間最高的地面(每 5 cm 往下量一次)
    float HopPathTop(Vector3 fromFeet, Vector3 toFeet)
    {
        float top = Mathf.Max(fromFeet.y, toFeet.y);
        float startY = fromFeet.y + hopMaxRise + bodyHeight + 0.2f;
        float len = startY - Mathf.Min(fromFeet.y, toFeet.y) + 0.1f;
        int samples = Mathf.Max(2, Mathf.CeilToInt(Flat(toFeet - fromFeet).magnitude / 0.05f));
        for (int i = 1; i < samples; i++)
        {
            Vector3 c = Vector3.Lerp(fromFeet, toFeet, i / (float)samples);
            int n = Physics.RaycastNonAlloc(new Vector3(c.x, startY, c.z), Vector3.down, groundHits, len, groundMask, QueryTriggerInteraction.Ignore);
            for (int k = 0; k < n; k++)
            {
                if (IgnoredCollider(groundHits[k].collider) || groundHits[k].distance <= 0f) continue;
                top = Mathf.Max(top, groundHits[k].point.y);
            }
        }
        return top;
    }

    static readonly Collider[] hopOverlap = new Collider[16];
    // radiusScale < 1:飛行途中容許擦邊(天敵身體很細,貼著斜的岩壁往上跳時會擦到)
    bool HopBodyOverlaps(Vector3 feet, float radiusScale = 1f)
    {
        float r = bodyRadius * radiusScale;
        Vector3 a = feet + Vector3.up * (r + 0.03f);
        Vector3 b = feet + Vector3.up * Mathf.Max(r + 0.03f, bodyHeight - r);
        int n = Physics.OverlapCapsuleNonAlloc(a, b, r, hopOverlap, wallMask | groundMask, QueryTriggerInteraction.Ignore);
        for (int i = 0; i < n; i++) if (!IgnoredCollider(hopOverlap[i])) return true;
        return false;
    }

    bool InHopForbidden(Vector3 p)
    {
        if (hopForbiddenZones == null) return false;
        foreach (var z in hopForbiddenZones) if (z != null && z.Contains(p)) return true;
        return false;
    }

    // 回傳 true = 正在跳(各狀態這一幀不動)
    bool TickHop()
    {
        if (hopPhase == HopPhase.None) return false;
        if (hopPhase == HopPhase.Pause)
        {
            float t = hopPauseSeconds > 0f ? Mathf.Clamp01((HeronTime - hopPhaseStart) / hopPauseSeconds) : 1f;
            TurnToward(hopDir);
            ApplyRotation(-hopCrouchTiltDeg * Mathf.Sin(t * Mathf.PI * 0.5f));   // 慢慢蹲下(往前傾)
            if (t >= 1f) { hopPhase = HopPhase.Air; hopPhaseStart = HeronTime; }
            return true;
        }
        float a = Mathf.Clamp01((HeronTime - hopPhaseStart) / hopAirSeconds);
        transform.position = HopPos(a);
        TurnToward(hopDir);
        ApplyRotation(-hopCrouchTiltDeg * (1f - a));
        if (a >= 1f)
        {
            hopPhase = HopPhase.None;
            transform.position = hopTo;
            groundY = hopTo.y;
            hasGroundY = true;
            if (CurrentState == State.Attack) attackPos = hopTo;
            LogPhase($"落地 {hopTo:F2}");
        }
        return true;
    }

    // ================= 各狀態 =================

    void EnterHidden(bool startTimer)
    {
        AbortHop();   // 回起點待命:跳到一半也取消(其他換狀態不取消,落地後接著做)
        CurrentState = State.Hidden;
        ClearRoundValues();
        hiddenUntil = (startTimer && useTimer)
            ? HeronTime + Random.Range(hiddenSeconds.x, hiddenSeconds.y)
            : float.PositiveInfinity;
        SetVisible(heronEnabled && !hideWhenIdle);
    }

    void TickHidden()
    {
        // 中途才勾 useTimer 也能開始計時(被抓後的待命除外)
        if (useTimer && float.IsPositiveInfinity(hiddenUntil) && !waitingAfterCatch)
            hiddenUntil = HeronTime + Random.Range(hiddenSeconds.x, hiddenSeconds.y);

        SetVisible(!hideWhenIdle);

        // 被抓:從預告的後仰姿勢往前撲出去,撲到底就停住(不彈回)
        if (waitingAfterCatch)
        {
            float t = caughtLungeSeconds > 0f ? Mathf.Clamp01((HeronTime - caughtStart) / caughtLungeSeconds) : 1f;
            float offset = Mathf.Lerp(-windupBackDistance, lungeActual, t * t);
            float tilt = Mathf.Lerp(windupTiltDeg, -biteLeanDeg, t);   // 撲到底時往前傾
            transform.position = attackPos + Forward() * offset;
            ApplyRotation(tilt);
            return;
        }

        TickIdleWander();

        // 校準完成前不出發,校準完才開始計時
        if (CalibrationPending) { calibrationHeld = true; return; }
        if (calibrationHeld)
        {
            calibrationHeld = false;
            if (useTimer) hiddenUntil = HeronTime + Random.Range(hiddenSeconds.x, hiddenSeconds.y);
        }

        // 玩家不在區域裡就不出發;一進區域就重新計時(短的 Enter Delay)
        if (ZoneActive)
        {
            bool inside = PlayerInZone;
            if (!inside) { playerWasInZone = false; return; }
            if (!playerWasInZone)
            {
                playerWasInZone = true;
                LogPhase($"玩家進入{ZoneName}");
                if (useTimer) hiddenUntil = HeronTime + Random.Range(enterDelaySeconds.x, enterDelaySeconds.y);
            }
        }

        if (useTimer && HeronTime >= hiddenUntil) BeginApproach();
    }

    // 待命:沿一開始面向的左右方向來回走 → 停一下(轉回原本的方向)→ 再走
    void TickIdleWander()
    {
        if (!idleWander || hideWhenIdle || idleWanderRange <= 0f) return;
        float dt = HeronDeltaTime;
        if (!idleInit)
        {
            idleInit = true;
            idleAnchor = transform.position;
            idleHomeYaw = yaw;
            idleSide = Quaternion.Euler(0f, yaw, 0f) * Vector3.right;
            idleMoving = false;
            idlePauseUntil = HeronTime + Random.Range(idlePauseSeconds.x, Mathf.Max(idlePauseSeconds.x, idlePauseSeconds.y));
        }
        if (!idleMoving)
        {
            // 停著:慢慢轉回原本的方向
            yaw = Mathf.MoveTowardsAngle(yaw, idleHomeYaw, idleTurnSpeedDeg * 0.5f * dt);
            ApplyRotation(0f);
            if (HeronTime < idlePauseUntil) return;
            float cur = Vector3.Dot(Flat(transform.position - idleAnchor), idleSide);
            float off = Random.Range(-idleWanderRange, idleWanderRange);
            if (Mathf.Abs(off - cur) < idleWanderRange * 0.4f) off = cur > 0f ? -Random.Range(0.4f, 1f) * idleWanderRange : Random.Range(0.4f, 1f) * idleWanderRange;
            idleTarget = idleAnchor + idleSide * off;
            idleMoving = true;
        }
        Vector3 to = Flat(idleTarget - transform.position);
        float dist = to.magnitude;
        if (dist < 0.005f) { IdlePause(); return; }
        float targetYaw = Mathf.Atan2(to.x, to.z) * Mathf.Rad2Deg;
        yaw = Mathf.MoveTowardsAngle(yaw, targetYaw, idleTurnSpeedDeg * dt);
        ApplyRotation(0f);
        if (Mathf.Abs(Mathf.DeltaAngle(yaw, targetYaw)) > 30f) return;   // 先轉身再走
        float step = Mathf.Min(idleWanderSpeed * dt, dist);
        Vector3 pos = transform.position;
        Vector3 moved = MoveWithWalls(pos, to / dist * step);
        if (Flat(moved - pos).magnitude < step * 0.2f) { IdlePause(); return; }   // 被擋住:停在這裡
        transform.position = moved;
    }

    void IdlePause()
    {
        idleMoving = false;
        idlePauseUntil = HeronTime + Random.Range(idlePauseSeconds.x, Mathf.Max(idlePauseSeconds.x, idlePauseSeconds.y));
    }

    // ---- 觸發區域 ----
    ForestBoundary Zone
    {
        get
        {
            if (stages == null) return null;
            if (stages.predatorBoundary != null && stages.predatorBoundary.polygon != null && stages.predatorBoundary.polygon.Length >= 3)
                return stages.predatorBoundary;
            return stages.labBoundary;
        }
    }
    string ZoneName => Zone != null && stages != null && Zone == stages.predatorBoundary ? "天敵區域" : "廢棄實驗室";
    bool ZoneActive => requireZone && Zone != null && Zone.polygon != null && Zone.polygon.Length >= 3;
    bool PlayerInZone => player != null && Zone.Contains(player.position);
    bool playerWasInZone;

    // 走過來或咬的途中玩家離開區域:走回起點,不算放棄
    bool CheckPlayerLeft()
    {
        if (!retreatWhenPlayerLeaves || !ZoneActive || PlayerInZone) return false;
        playerWasInZone = false;
        LogRoundEnd($"玩家離開{ZoneName},天敵回去");
        if (CurrentState == State.Attack) transform.position = attackPos;
        CurrentState = State.Retreat;
        return true;
    }

    void TickApproach()
    {
        if (player == null) return;
        if (CheckPlayerLeft()) return;

        // 被螞蟻逼得停住:原地不動、不轉身(Flee On Stun 勾選時改成跑開躲避)
        if (forcedStop)
        {
            if (fleeOnStun) FleeStep();
            else ApplyRotation(0f);
            return;
        }
        fleeing = false;

        Vector3 pos = transform.position;
        Vector3 toPlayer = Flat(player.position - pos);
        float dist = toPlayer.magnitude;

        if (dist > 0.001f) TurnToward(toPlayer);

        // 天敵關 A 段:只走近不咬,走到 holdDistance 就停下看著玩家
        float stopAt = approachOnly ? Mathf.Max(holdDistance, attackDistance) : attackDistance;
        if (approachOnly && dist <= stopAt)
        {
            ApplyRotation(0f);
            return;
        }

        // 夠近而且中間沒有牆才咬;隔著牆就在牆邊等(繼續往玩家方向貼著牆滑)
        bool clear = ClearLineToPlayer();
        // 容許 1 mm 誤差:每一步剛好走到攻擊距離,座標大(場景 1 的 x ≈ -27)時浮點誤差會讓距離永遠多一點點,天敵卡在原地不咬
        if (!approachOnly && dist <= attackDistance + AttackReachEpsilon && clear)
        {
            EnterAttack();
            return;
        }

        float step = Mathf.Min(MoveSpeed * SuppressedSpeedFactor * HeronDeltaTime, Mathf.Max(0f, dist - stopAt));
        Vector3 next = step > 0f ? MoveWithWalls(pos, toPlayer / dist * step) : pos;
        bool blocked = step > 0.00001f && Flat(next - pos).magnitude < step * 0.2f;
        if (blocked != wallBlocked)
        {
            wallBlocked = blocked;
            if (blocked) LogPhase("被牆擋住,在牆邊等");
        }
        transform.position = next;
        ApplyRotation(0f);
        if (NoteStuckForHop(blocked, toPlayer)) return;

        if (!approachOnly && Flat(player.position - next).magnitude <= attackDistance + AttackReachEpsilon && ClearLineToPlayer()) EnterAttack();
    }

    void EnterAttack()
    {
        CurrentState = State.Attack;
        attackPos = transform.position;
        stepPending = false;
        CurrentBitePhase = BitePhase.Waiting;
        phaseEnd = HeronTime + firstBiteDelay;
        LogPhase("停下,準備咬");
        OnStopToBite?.Invoke();
    }

    void TickAttack()
    {
        if (player == null) return;
        if (CheckPlayerLeft()) return;

        Vector3 toPlayer = Flat(player.position - attackPos);
        // 被螞蟻逼得停住時不轉身(撲咬、撞開途中除外,那兩段照常做完)
        bool frozen = forcedStop && (CurrentBitePhase == BitePhase.Waiting || CurrentBitePhase == BitePhase.Windup);
        if (!frozen && toPlayer.sqrMagnitude > 0.000001f) TurnToward(toPlayer);

        float offset = 0f;   // 沿面向方向的位移;負 = 往後
        float tilt = 0f;     // 後仰角度

        switch (CurrentBitePhase)
        {
            case BitePhase.Waiting:
            {
                // 被螞蟻逼得停住:原地等,下一口的倒數暫停,也不重新走過去(Flee On Stun 勾選時改成跑開躲避)
                if (forcedStop)
                {
                    if (fleeOnStun) { StopAttackToFlee(); return; }
                    phaseEnd += HeronDeltaTime;
                    break;
                }

                // 天敵關:一口做完後原地吃痛甩頭,期間不走不咬(結束時 phaseEnd = painUntil,玩家還在攻擊距離內就馬上再預告)
                if (HeronTime < painUntil) break;

                // 玩家走遠了:重新走過去,不要在原地對空氣(地板)一直咬
                if (toPlayer.magnitude > attackDistance + reengageMargin)
                {
                    LogPhase($"玩家離開攻擊距離({toPlayer.magnitude:F2}m),重新走過去");
                    CurrentState = State.Approach;
                    return;
                }
                // 玩家躲到牆後面:不能隔牆咬,回去接近(會在牆邊等)
                if (!ClearLineToPlayer())
                {
                    LogPhase("玩家躲到牆後面,不咬");
                    CurrentState = State.Approach;
                    return;
                }

                // 上一口咬空:走近一點再咬(一樣會被牆擋;身上有螞蟻時變慢)
                if (stepPending)
                {
                    Vector3 want = Vector3.MoveTowards(attackPos, stepTarget, walkSpeed * SuppressedSpeedFactor * HeronDeltaTime) - attackPos;
                    Vector3 moved = MoveWithWalls(attackPos, want);
                    bool stuck = Flat(moved - attackPos).magnitude < want.magnitude * 0.2f;
                    attackPos = moved;
                    if (stuck || Flat(attackPos - stepTarget).sqrMagnitude < 0.000001f) stepPending = false;
                }

                if (HeronTime >= phaseEnd && !stepPending) StartWindup();
                break;
            }

            case BitePhase.Windup:
            {
                // 玩家跑開了:這一口取消,重新追過去
                if (cancelWindupWhenPlayerLeaves && toPlayer.magnitude > attackDistance + reengageMargin)
                {
                    LogPhase($"預告中玩家跑開({toPlayer.magnitude:F2}m > {attackDistance + reengageMargin:F2}m),這一口取消,追過去");
                    CancelAttackToApproach();
                    OnBiteCancelled?.Invoke();
                    return;
                }
                // 被螞蟻逼得停住:取消這一口,回到等待(姿勢直接回正);停住期間倒數暫停,解除後隔 interruptedRetrySeconds 再預告
                if (forcedStop && fleeOnStun) { StopAttackToFlee(); return; }
                if (forcedStop)
                {
                    CurrentBitePhase = BitePhase.Waiting;
                    phaseEnd = HeronTime + interruptedRetrySeconds;
                    judgeMax = 0f;
                    LogPhase("身上螞蟻太多,這一口取消,原地甩頭");
                    break;   // offset、tilt 維持 0
                }

                // 倒數暫停:預告的起點、終點跟著往後推,進度和剩餘時間都停住
                if (WindupPaused)
                {
                    windupRealStart += Time.deltaTime;
                    windupStart += HeronDeltaTime;
                    phaseEnd += HeronDeltaTime;
                }

                float t = WindupProgress01;
                float s = Mathf.SmoothStep(0f, 1f, t);
                offset = -windupBackDistance * s;
                tilt = windupTiltDeg * s;

                // 預告結束前 biteGraceSeconds 內的最大膨脹值(含結束那一幀);預告用真實時間時,這段也用真實時間
                if (!WindupPaused && WindupSecondsLeft <= Mathf.Max(biteGraceSeconds, judgeWindowSeconds))
                    judgeMax = Mathf.Max(judgeMax, ReadExpand());

                // 撐住就馬上咬:膨脹到擋得住、連續撐住 holdSecondsToStrike 秒 → 現在就判定(擋下),天敵關控制器會恢復正常速度
                if (strikeAsSoonAsHeld && WindupSecondsLeft > 0f)
                {
                    float e = ReadExpand();
                    if (e >= expandThreshold)
                    {
                        lastHeldReal = Time.time;
                        if (heldSinceReal < 0f) heldSinceReal = Time.time;
                        if (Time.time - heldSinceReal >= holdSecondsToStrike)
                        {
                            judgeMax = Mathf.Max(judgeMax, e);
                            LogPhase($"玩家撐住膨脹 {holdSecondsToStrike:F1} 秒(膨脹 {e:F2}),不等預告結束,馬上咬下去");
                            strikeFromOffset = offset; strikeFromTilt = tilt;
                            ResolveBite(toPlayer.magnitude);
                            if (CurrentState != State.Attack) return;
                            break;
                        }
                    }
                    else if (Time.time - lastHeldReal > holdDropToleranceSeconds) heldSinceReal = -1f;
                }

                if (WindupSecondsLeft <= 0f)
                {
                    strikeFromOffset = -windupBackDistance; strikeFromTilt = windupTiltDeg;
                    ResolveBite(toPlayer.magnitude);
                    if (CurrentState != State.Attack) return;   // 被抓了,已經停下
                    offset = -windupBackDistance;               // 撞開動畫從預告的位置開始
                    tilt = windupTiltDeg;
                }
                break;
            }

            case BitePhase.Stagger:
            {
                float t = staggerSeconds > 0f ? Mathf.Clamp01((HeronTime - staggerStart) / staggerSeconds) : 1f;
                // 前 30%:從後退的位置撲到最前面;後 70%:被彈回原位
                const float LungePart = StaggerLungePart;
                if (t < LungePart)
                {
                    float u = t / LungePart;
                    offset = Mathf.Lerp(strikeFromOffset, lungeActual, u * u);
                    tilt = Mathf.Lerp(strikeFromTilt, -biteLeanDeg, u);   // 從後仰撲到前傾
                }
                else
                {
                    float u = Mathf.SmoothStep(0f, 1f, (t - LungePart) / (1f - LungePart));
                    offset = Mathf.Lerp(lungeActual, 0f, u);
                    tilt = Mathf.Lerp(-biteLeanDeg, 0f, u);              // 被彈回時慢慢站直
                }

                if (HeronTime >= phaseEnd)
                {
                    offset = 0f; tilt = 0f;
                    if (blockedCount >= bitesToGiveUp)
                    {
                        GiveUp();
                        return;
                    }
                    FinishBite();
                }
                break;
            }

            case BitePhase.Strike:
            {
                // 動作和撞開一樣:前 30% 撲出去,後面縮回來;差別是這裡要看嘴有沒有真的碰到
                float t = strikeSeconds > 0f ? Mathf.Clamp01((HeronTime - staggerStart) / strikeSeconds) : 1f;
                const float LungePart = StaggerLungePart;
                if (t < LungePart)
                {
                    float u = t / LungePart;
                    offset = Mathf.Lerp(strikeFromOffset, lungeActual, u * u);
                    tilt = Mathf.Lerp(strikeFromTilt, -biteLeanDeg, u);
                }
                else
                {
                    float u = Mathf.SmoothStep(0f, 1f, (t - LungePart) / (1f - LungePart));
                    offset = Mathf.Lerp(lungeActual, 0f, u);
                    tilt = Mathf.Lerp(-biteLeanDeg, 0f, u);
                }

                // 有沒有咬到由 HeronNeckAim 在 LateUpdate 擺好姿勢後呼叫 CheckBeakContact 判定
                if (HeronTime >= phaseEnd)
                {
                    offset = 0f; tilt = 0f;
                    if (strikeHit)
                    {
                        FinishBite();   // 天敵關:已經碰到玩家(扣血由 OnBeakHit 處理),不算咬空
                        break;
                    }
                    MissCount++;
                    Debug.Log($"[Heron] t={Time.time:F1}s 咬空:嘴尖最近離玩家頭 {strikeClosest:F3}m,要 ≤ {HitRadius:F3}m 才算咬到"
                            + $"(換算玩家真實大小 {strikeClosest / RigScaleNow:F2}m / {biteHitRadius:F2}m)", this);
                    OnBiteMissed?.Invoke();
                    FinishBite();
                    PlanStepAfterMiss();
                }
                break;
            }
        }

        transform.position = attackPos + Forward() * offset;
        ApplyRotation(tilt);
    }

    void UpdateBiteLean()
    {
        float fixedLean = windupTiltDeg * 0.5f;
        biteLeanDeg = autoBiteLean && neckAim != null && neckAim.isActiveAndEnabled
            ? neckAim.RequiredBiteLean(maxBiteLeanDeg, fixedLean)
            : fixedLean;
    }

    void StartWindup()
    {
        CurrentBitePhase = BitePhase.Windup;
        windupStart = HeronTime;
        phaseEnd = HeronTime + windupSeconds;
        windupReal = windupRealSeconds > 0f;
        windupRealStart = Time.time;
        windupRealLen = windupRealSeconds;
        judgeMax = 0f;
        heldSinceReal = -1f;
        strikeHit = false;
        PlayClip(windupClip);
        LogPhase($"第 {blockedCount + 1} 口 預告開始");
        UpdateBiteLean();
        OnBiteWindup?.Invoke();
    }

    void ResolveBite(float distToHead)
    {
        // 擋下或被抓都會往前撲,但不得撲進玩家頭部 lungeMinHeadDistance 以內
        lungeActual = PredictLunge(distToHead);
        UpdateBiteLean();   // 玩家可能在預告時移動,用最新的頭位置再算一次
        bool blocked = judgeMax >= expandThreshold;
        Debug.Log($"[Heron] t={Time.time:F1}s 第 {blockedCount + 1} 口判定:膨脹最大={judgeMax:F2} 需要={expandThreshold:F2}"
                + $"(現在實際={RawExpand():F2}{(expandLocked ? ",尚未收手所以不算" : "")}) → {(blocked ? "擋下" : (ContactCheckReady ? "沒擋下,撲咬" : "被抓"))}", this);

        if (blocked)
        {
            blockedCount++;
            bool realDecay = expansion != null && expansion.useDecay && !DebugInput.Active;
            expandLocked = !realDecay;
            if (realDecay) expansion.ConsumeCharge(blockDeflateSeconds);
            CurrentBitePhase = BitePhase.Stagger;
            staggerStart = HeronTime;
            phaseEnd = HeronTime + staggerSeconds;
            PlayBlockedFeedback();
            OnBiteBlocked?.Invoke();
        }
        else if (ContactCheckReady)
        {
            // 沒擋下:撲出去咬,嘴尖碰到才算被抓
            CurrentBitePhase = BitePhase.Strike;
            staggerStart = HeronTime;
            phaseEnd = HeronTime + strikeSeconds;
            strikeClosest = float.PositiveInfinity;
        }
        else
        {
            if (requireBeakContact && !warnedNoContactCheck)
            {
                warnedNoContactCheck = true;
                Debug.LogWarning("[HeronThreat] 勾了 Require Beak Contact,但沒有可用的 HeronNeckAim(找不到嘴尖),改用舊行為:沒擋下就算被抓。", this);
            }
            if (!caughtEndsRound)
            {
                // 天敵關:沒有嘴尖可以判定 → 沒擋下就算碰到(扣血),撲咬動作照常做完
                CurrentBitePhase = BitePhase.Strike;
                staggerStart = HeronTime;
                phaseEnd = HeronTime + strikeSeconds;
                strikeClosest = float.PositiveInfinity;
                strikeHit = true;
                OnBeakHit?.Invoke();
            }
            else Caught(holdAtFullLunge: false);
        }
    }

    float heldSinceReal = -1f;      // 預告中膨脹到擋得住的那一刻(真實時間);-1 = 沒撐住
    float lastHeldReal = -10f;      // 最後一次膨脹在門檻以上(真實時間)
    float strikeFromOffset, strikeFromTilt;   // 撲出去(擋下/咬)動畫從哪個姿勢開始:預告做到哪就從哪開始

    const float AttackReachEpsilon = 0.001f;   // 公尺,見 TickApproach

    // ---- 被螞蟻攻擊 ----
    float SuppressedSpeedFactor => forcedStop ? 0f : 1f - Mathf.Clamp01(suppression01);

    // ---- 咬中判定 ----
    public int MissCount { get; private set; }
    float strikeClosest;
    bool warnedNoContactCheck;
    bool ContactCheckReady => requireBeakContact && neckAim != null && neckAim.isActiveAndEnabled && neckAim.HasBeakTip;
    float RigScaleNow => expansion != null ? Mathf.Max(0.0001f, expansion.RigScale) : 1f;
    float HitRadius => biteHitRadius * RigScaleNow;

    bool stepPending;
    Vector3 stepTarget;

    // ================= 牆壁 =================
    // 鳥用 Transform 直接移動,沒有 CharacterController;這裡用膠囊往前掃,撞到陡的面(牆、峭壁)就停下並沿著牆滑。
    // 法線朝上的面(地面、緩坡)不擋,交給貼地處理。

    static readonly RaycastHit[] wallHits = new RaycastHit[32];
    bool wallBlocked;
    // 走向玩家時被牆擋住(貼牆滑、跳不過去)
    public bool WallBlocked => wallBlocked && CurrentState == State.Approach && !Hopping;

    // 站在 feet(地面點)時,胸口到玩家中間有沒有牆
    public bool ClearLineFromFeet(Vector3 feet) => player == null || ClearLine(feet + Vector3.up * (groundOffset + bodyHeight * 0.8f), player.position);

    // 直接換位置(天敵關:卡在牆邊太久時,在玩家看不到的時候搬到空曠點)
    public void WarpTo(Vector3 feet)
    {
        AbortHop();
        CurrentBitePhase = BitePhase.Waiting;
        judgeMax = 0f;
        stepPending = false;
        transform.position = feet + Vector3.up * groundOffset;
        attackPos = transform.position;
        wallBlocked = false;
        if (CurrentState == State.Attack) CurrentState = State.Approach;
        if (player != null) { Vector3 d = Flat(player.position - transform.position); if (d.sqrMagnitude > 1e-6f) TurnToward(d); }
        ApplyRotation(0f);
        LogPhase($"卡住太久,換位置到 {transform.position:F2}");
    }
    float retreatStuckTime;
    const float WallSkin = 0.005f;

    Vector3 ChestPoint => transform.position + Vector3.up * (bodyHeight * 0.8f);

    bool IgnoredCollider(Collider c)
    {
        if (c.transform.IsChildOf(transform)) return true;
        if (player != null && c.transform.IsChildOf(player.root)) return true;
        return false;
    }

    bool IsWall(RaycastHit h) => h.normal.y <= walkableNormalY;

    // 走路:先照牆壁規則移動;Forbidden Zones Block Walking 打勾時,下一步會從外面走進禁止範圍就不走進去,
    // 改沿著範圍的邊滑(取範圍左右、前後方向的分量,選走得比較遠的那個);都不行就停在原地
    Vector3 MoveWithWalls(Vector3 feet, Vector3 delta)
    {
        Vector3 next = MoveWithWallsRaw(feet, delta);
        if (!forbiddenZonesBlockWalking || hopForbiddenZones == null || InHopForbidden(feet) || !InHopForbidden(next)) return next;
        delta.y = 0f;
        Vector3 best = feet; float bestLen = 0f;
        foreach (var z in hopForbiddenZones)
        {
            if (z == null || !z.Contains(next)) continue;
            foreach (Vector3 axis in new[] { z.transform.right, z.transform.forward })
            {
                Vector3 a = Flat(axis);
                if (a.sqrMagnitude < 1e-6f) continue;
                a.Normalize();
                Vector3 slide = a * Vector3.Dot(delta, a);
                if (slide.sqrMagnitude < 1e-10f) continue;
                Vector3 p = MoveWithWallsRaw(feet, slide);
                float len = Flat(p - feet).magnitude;
                if (!InHopForbidden(p) && len > bestLen) { best = p; bestLen = len; }
            }
        }
        return best;
    }

    // 從 feet 往水平方向 delta 移動,被牆擋住就停在牆前,剩下的距離沿牆滑(最多滑一次)
    Vector3 MoveWithWallsRaw(Vector3 feet, Vector3 delta)
    {
        delta.y = 0f;
        if (!blockByWalls || delta.sqrMagnitude < 1e-12f) return feet + delta;

        Vector3 pos = feet;
        for (int iter = 0; iter < 2; iter++)
        {
            float len = delta.magnitude;
            if (len < 1e-6f) break;
            Vector3 dir = delta / len;
            if (!CastWall(pos, dir, len + WallSkin, out RaycastHit hit)) { pos += delta; break; }

            float allowed = Mathf.Max(0f, hit.distance - WallSkin);
            pos += dir * allowed;
            Vector3 n = hit.normal; n.y = 0f;
            if (n.sqrMagnitude < 1e-6f) break;
            n.Normalize();
            Vector3 remaining = dir * (len - allowed);
            delta = remaining - Vector3.Dot(remaining, n) * n;   // 沿牆滑
        }
        return pos;
    }

    bool CastWall(Vector3 feet, Vector3 dir, float dist, out RaycastHit best)
    {
        float bottom = stepHeight + bodyRadius;
        float top = Mathf.Max(bottom, bodyHeight - bodyRadius);
        int n = Physics.CapsuleCastNonAlloc(feet + Vector3.up * bottom, feet + Vector3.up * top, bodyRadius, dir,
                                            wallHits, dist, wallMask, QueryTriggerInteraction.Ignore);
        best = default;
        float bd = float.MaxValue;
        for (int i = 0; i < n; i++)
        {
            var h = wallHits[i];
            if (h.distance <= 0f) continue;          // 一開始就重疊的不算,讓鳥可以離開
            if (IgnoredCollider(h.collider)) continue;
            if (!IsWall(h)) continue;
            if (h.distance < bd) { bd = h.distance; best = h; }
        }
        return bd < float.MaxValue;
    }

    // from → to 之間有沒有牆(法線朝上的地面不算)
    bool ClearLine(Vector3 from, Vector3 to)
    {
        if (!blockByWalls) return true;
        Vector3 d = to - from;
        float len = d.magnitude;
        if (len < 1e-5f) return true;
        int n = Physics.RaycastNonAlloc(from, d / len, wallHits, len, wallMask, QueryTriggerInteraction.Ignore);
        for (int i = 0; i < n; i++)
        {
            if (IgnoredCollider(wallHits[i].collider)) continue;
            if (IsWall(wallHits[i])) return false;
        }
        return true;
    }

    bool ClearLineToPlayer() => player == null || ClearLine(ChestPoint, player.position);

    // 咬空後往玩家靠近「差的距離」(上限 missStepMax),但不靠到比 lungeMinHeadDistance 更近
    void PlanStepAfterMiss()
    {
        stepPending = false;
        if (!stepCloserAfterMiss || player == null || float.IsInfinity(strikeClosest)) return;

        Vector3 toPlayer = Flat(player.position - attackPos);
        float dist = toPlayer.magnitude;
        if (dist < 0.0001f) return;

        float shortfall = strikeClosest - HitRadius * 0.5f;   // 多走一點,讓嘴尖落在判定範圍中間
        float step = Mathf.Min(shortfall, missStepMax * RigScaleNow, dist - lungeMinHeadDistance);
        if (step <= 0.001f)
        {
            LogPhase("咬空,但已經靠到最近了,不再往前");
            return;
        }
        stepTarget = attackPos + toPlayer / dist * step;
        stepPending = true;
        LogPhase($"咬空,往前走 {step:F3}m 再咬");
    }

    // 由 HeronNeckAim 每幀 LateUpdate 最後呼叫,beakTip = 畫面上真正看到的嘴尖位置
    // (已含 HeronHipLean 的前傾;在 Update 裡量會量到還原成直立的姿勢)
    public void CheckBeakContact(Vector3 beakTip)
    {
        if (!heronEnabled || player == null) return;
        if (CurrentState != State.Attack || CurrentBitePhase != BitePhase.Strike) return;
        if (StaggerProgress01 > strikeContactPart) return;

        // 嘴穿過牆碰到的不算(鳥在牆外、玩家在牆內)
        if (!ClearLine(ChestPoint, beakTip)) return;

        float d = Vector3.Distance(beakTip, player.position);
        strikeClosest = Mathf.Min(strikeClosest, d);
        if (d <= HitRadius && !strikeHit)
        {
            if (!caughtEndsRound)
            {
                // 天敵關:碰到 = 扣血(OnBeakHit),不停住,撲咬動作照常做完
                strikeHit = true;
                Debug.Log($"[Heron] t={Time.time:F1}s 嘴尖碰到玩家(距離 {d:F3}m ≤ {HitRadius:F3}m)→ 戳中", this);
                PlayCaughtFeedback();
                OnBeakHit?.Invoke();
                return;
            }
            Debug.Log($"[Heron] t={Time.time:F1}s 嘴尖碰到玩家(距離 {d:F3}m ≤ {HitRadius:F3}m)→ 被抓", this);
            Caught(holdAtFullLunge: true);
        }
    }

    // holdAtFullLunge:已經撲到底才咬到(撲咬中),被抓的姿勢直接停在撲到底,不再從後仰重撲一次
    void Caught(bool holdAtFullLunge)
    {
        CaughtCount++;
        LogRoundEnd("被抓");
        PlayCaughtFeedback();
        OnPlayerCaught?.Invoke();

        // 撲出去後停在原地待命,不自己再出發;等 ResetRound() 或 BeginApproach()
        float lunge = lungeActual;      // EnterHidden 會清掉,先存起來
        EnterHidden(false);
        lungeActual = lunge;
        waitingAfterCatch = true;
        caughtStart = holdAtFullLunge ? HeronTime - caughtLungeSeconds : HeronTime;
    }

    // 一口做完(撞開或撲咬結束):回到等待;天敵關有吃痛時間就先原地甩頭
    void FinishBite()
    {
        CurrentBitePhase = BitePhase.Waiting;
        if (painSecondsAfterBite > 0f)
        {
            painUntil = HeronTime + painSecondsAfterBite;
            phaseEnd = painUntil;
            LogPhase($"這一口做完,原地吃痛甩頭 {painSecondsAfterBite:F1} 秒");
        }
        else phaseEnd = HeronTime + biteInterval;
        OnBiteFinished?.Invoke();
    }

    void GiveUp()
    {
        GaveUpCount++;
        LogRoundEnd("天敵放棄");
        OnHeronGaveUp?.Invoke();
        transform.position = attackPos;
        CurrentState = State.Retreat;
    }

    void TickRetreat()
    {
        Vector3 pos = transform.position;
        Vector3 toHome = Flat(home - pos);
        float dist = toHome.magnitude;
        float step = walkSpeed * HeronDeltaTime;

        // 還沒到:邊轉身邊走回去
        if (dist > 0.001f)
        {
            TurnToward(toHome);
            Vector3 next = step >= dist ? new Vector3(home.x, pos.y, home.z) : pos + toHome / dist * step;
            Vector3 moved = MoveWithWalls(pos, next - pos);
            // 被牆卡住回不去太久:直接回到起點(避免永遠卡在牆邊)
            if (Flat(moved - pos).magnitude < Mathf.Min(step, dist) * 0.2f)
            {
                retreatStuckTime += HeronDeltaTime;
                if (retreatStuckTime > 3f)
                {
                    LogPhase("回起點的路被牆擋住,直接回到起點");
                    moved = home;
                    retreatStuckTime = 0f;
                }
            }
            else retreatStuckTime = 0f;
            transform.position = moved;
            ApplyRotation(0f);
            return;
        }

        // 到了:轉回起點原本的方向,轉好才開始待命
        transform.position = home;
        float homeYaw = homeRotation.eulerAngles.y - modelYawOffsetDeg;
        yaw = Mathf.MoveTowardsAngle(yaw, homeYaw, turnSpeedDeg * HeronDeltaTime);
        ApplyRotation(0f);
        if (Mathf.Abs(Mathf.DeltaAngle(yaw, homeYaw)) < 0.5f)
        {
            transform.rotation = homeRotation;
            EnterHidden(true);
            LogPhase("回到起點,待命");
        }
    }

    // ================= 膨脹輸入 =================

    // 判定用:擋下一口後到玩家先收手之前,以及被撞開期間,一律回傳 0
    private float ReadExpand()
    {
        if (expandLocked) return 0f;
        if (CurrentState == State.Attack && CurrentBitePhase == BitePhase.Stagger) return 0f;
        if (!FacingOk) return 0f;   // 沒面向天敵:膨脹不算(2026-12-22)
        return RawExpand();
    }

    [Tooltip("膨脹防禦要面向天敵:天敵在玩家頭的水平正前方幾度以內,膨脹才擋得住。0 = 不看方向。HeronLevel 會設定")]
    [Range(0f, 180f)] public float blockFacingDegrees = 0f;

    /// 玩家頭的水平方向和「頭→天敵」的夾角(度)
    public float FacingAngle
    {
        get
        {
            if (player == null) return 0f;
            Vector3 f = Vector3.ProjectOnPlane(player.forward, Vector3.up);
            Vector3 to = transform.position - player.position; to.y = 0f;
            if (f.sqrMagnitude < 1e-6f || to.sqrMagnitude < 1e-6f) return 0f;
            return Vector3.Angle(f, to);
        }
    }

    /// 有沒有面向天敵(blockFacingDegrees = 0 永遠算有)
    public bool FacingOk => blockFacingDegrees <= 0f || DebugInput.Active || FacingAngle <= blockFacingDegrees;

    // 玩家的真實膨脹程度 0~1
    float RawExpand()
    {
        if (DebugInput.Active) return DebugInput.Expand01;

        if (expansion == null)
        {
            if (!warnedNoExpansion) { warnedNoExpansion = true; Debug.LogWarning("[HeronThreat] 沒有指定 Expansion,膨脹一律當 0。", this); }
            return 0f;
        }
        if (!expansion.isActiveAndEnabled && !warnedNoExpansion)
        {
            warnedNoExpansion = true;
            Debug.LogWarning("[HeronThreat] Systems/Expansion 是停用的,scale 不會變,膨脹一律是 0。", this);
        }

        // scale 範圍 1 ~ maxScale,換成 0 ~ 1
        return Mathf.Clamp01(Mathf.InverseLerp(1f, expansion.maxScale, expansion.scale));
    }

    // ================= 回饋 =================

    void PlayBlockedFeedback()
    {
        if (hapticOnBlocked)
        {
            OVRInput.SetControllerVibration(1f, hapticAmplitude, OVRInput.Controller.LTouch);
            OVRInput.SetControllerVibration(1f, hapticAmplitude, OVRInput.Controller.RTouch);
            hapticStopAt = Time.time + hapticSeconds;
        }
        PlayClip(blockedClip);
    }

    void PlayCaughtFeedback()
    {
        if (!hapticOnCaught) return;
        OVRInput.SetControllerVibration(1f, caughtHapticAmplitude, OVRInput.Controller.LTouch);
        OVRInput.SetControllerVibration(1f, caughtHapticAmplitude, OVRInput.Controller.RTouch);
        hapticStopAt = Time.time + caughtHapticSeconds;
    }

    void PlayClip(AudioClip clip)
    {
        if (clip != null && audioSource != null) audioSource.PlayOneShot(clip);
    }

    void StopHaptics()
    {
        if (hapticStopAt < 0f) return;
        hapticStopAt = -1f;
        OVRInput.SetControllerVibration(0f, 0f, OVRInput.Controller.LTouch);
        OVRInput.SetControllerVibration(0f, 0f, OVRInput.Controller.RTouch);
    }

    // ================= 小工具 =================

    void ClearRoundValues()
    {
        blockedCount = 0;
        judgeMax = 0f;
        lungeActual = 0f;
        expandLocked = false;
        waitingAfterCatch = false;
        CurrentBitePhase = BitePhase.Waiting;
        fleeing = false;
        painUntil = float.NegativeInfinity;
        strikeHit = false;
        windupReal = false;
    }

    void LogRoundEnd(string result)
    {
        Debug.Log($"[Heron] t={Time.time:F1}s 結果={result} 擋下={blockedCount}/{bitesToGiveUp}", this);
    }

    void LogPhase(string what)
    {
        Debug.Log($"[Heron] t={Time.time:F1}s {what}", this);
    }

    // ================= 除錯文字 =================
    // 字型只有英文(LiberationSans),所以文字用英文;中文會變成方框。
    // 文字是獨立物件,不放在 HeronRoot 底下,才不會跟著縮放 0.01 和後仰。

    void UpdateLabel()
    {
        bool show = showDebugLabel && heronEnabled && isActiveAndEnabled;
        if (!show)
        {
            if (label != null && label.gameObject.activeSelf) label.gameObject.SetActive(false);
            return;
        }

        if (label == null)
        {
            var go = new GameObject("HeronDebugLabel");
            go.layer = 2;   // Ignore Raycast
            label = go.AddComponent<TextMeshPro>();
            label.alignment = TextAlignmentOptions.Center;
            label.rectTransform.sizeDelta = new Vector2(4f, 1f);
            label.richText = true;
        }
        if (!label.gameObject.activeSelf) label.gameObject.SetActive(true);

        label.fontSize = labelFontSize;
        Vector3 p = transform.position;
        label.transform.position = new Vector3(p.x, p.y + labelHeight, p.z);
        if (player != null)
        {
            Vector3 away = label.transform.position - player.position;
            if (away.sqrMagnitude > 0.0001f) label.transform.rotation = Quaternion.LookRotation(away, Vector3.up);
        }

        label.text = LabelText();
    }

    string LabelText()
    {
        float now = HeronTime;
        string line1;
        switch (CurrentState)
        {
            case State.Hidden:
                if (waitingAfterCatch)
                    line1 = "<color=#FF4040>CAUGHT!</color>\n<size=60%>right-click ResetRound to retry</size>";
                else if (ZoneActive && !PlayerInZone)
                    line1 = "IDLE  (waiting player in zone)";
                else if (useTimer && !float.IsPositiveInfinity(hiddenUntil))
                    line1 = $"IDLE  go in {Mathf.Max(0f, hiddenUntil - now):F1}s";
                else
                    line1 = "IDLE  (waiting BeginApproach)";
                return line1;

            case State.Approach:
            {
                float d = player != null ? Flat(player.position - transform.position).magnitude : 0f;
                line1 = approachOnly ? $"APPROACH (no bite, hold {holdDistance:F1}m)  {d:F1}m" : $"APPROACH  {d:F1}m";
                if (heronTimeScale < 0.999f) line1 += $"  <color=#80C0FF>SLOW x{heronTimeScale:F2}</color>";
                break;
            }

            case State.Recoil:
                return recoilArrived ? "<color=#80C0FF>RECOILED  (holding)</color>" : "<color=#FFA040>OUCH! recoiling</color>";

            case State.Attack:
                switch (CurrentBitePhase)
                {
                    case BitePhase.Windup:
                        line1 = $"<color=#FFE040>WINDUP! EXPAND NOW  {Mathf.Max(0f, phaseEnd - now):F1}s</color>";
                        break;
                    case BitePhase.Stagger:
                        line1 = $"<color=#40FF60>BLOCKED! {blockedCount}/{bitesToGiveUp}</color>";
                        break;
                    case BitePhase.Strike:
                        line1 = "<color=#FF8040>STRIKE!</color>";
                        break;
                    default:
                        line1 = HeronTime < painUntil
                            ? $"<color=#FFA040>OUCH! shaking {painUntil - HeronTime:F1}s</color>"
                            : $"WAIT  next bite in {Mathf.Max(0f, phaseEnd - now):F1}s";
                        break;
                }
                break;

            case State.Retreat:
                return $"<color=#80C0FF>GAVE UP  going home</color>\n<size=60%>blocked {blockedCount}/{bitesToGiveUp}</size>";

            default:
                line1 = CurrentState.ToString();
                break;
        }

        // 第二行:現在的膨脹值與門檻;第三行:擋下幾口、要不要先收手
        float raw = RawExpand();
        string expColor = raw >= expandThreshold ? "#40FF60" : "#FFFFFF";
        string line2 = $"<size=70%>expand <color={expColor}>{raw:F2}</color> / need {expandThreshold:F2}</size>";
        string line3 = expandLocked
            ? "<size=60%><color=#FFA040>close hands first</color></size>"
            : $"<size=60%>blocked {blockedCount}/{bitesToGiveUp}</size>";
        if (antsOnBody > 0 || forcedStop)
            line3 += $"\n<size=60%><color=#C080FF>ants {antsOnBody}/{antsMax}{(forcedStop ? " STUNNED" : "")}</color></size>";
        return line1 + "\n" + line2 + "\n" + line3;
    }

    // ================= 黏滿螞蟻:跑開躲避(Flee On Stun) =================

    bool fleeing;
    Vector3 fleeStart;

    // 等待或預告中被迫停住:取消這一口,回到接近狀態(由 TickApproach 呼叫 FleeStep 跑開)
    void StopAttackToFlee()
    {
        CurrentBitePhase = BitePhase.Waiting;
        judgeMax = 0f;
        stepPending = false;
        transform.position = attackPos;   // 預告的後退位移歸零
        ApplyRotation(0f);
        CurrentState = State.Approach;
        LogPhase("身上螞蟻太多,這一口取消,跑開躲避");
    }

    void FleeStep()
    {
        Vector3 pos = transform.position;
        if (!fleeing) { fleeing = true; fleeStart = pos; LogPhase("身上螞蟻太多,跑開躲避"); }

        Vector3 away = Flat(pos - player.position);
        if (away.sqrMagnitude < 1e-6f) away = -Forward();
        away.Normalize();

        float done = Flat(pos - fleeStart).magnitude;
        if (done < fleeDistance)
        {
            TurnToward(away);
            float step = Mathf.Min(fleeSpeed * HeronDeltaTime, fleeDistance - done);
            transform.position = MoveWithWalls(pos, away * step);
        }
        else TurnToward(-away);   // 躲好了:轉回來看著玩家,原地甩頭直到螞蟻掉光
        ApplyRotation(0f);
    }

    void TurnToward(Vector3 flatDir)
    {
        float target = Mathf.Atan2(flatDir.x, flatDir.z) * Mathf.Rad2Deg;
        yaw = Mathf.MoveTowardsAngle(yaw, target, turnSpeedDeg * HeronDeltaTime);
    }

    Vector3 Forward()
    {
        return Quaternion.Euler(0f, yaw, 0f) * Vector3.forward;
    }

    // 只轉 Y 軸;tilt > 0 = 往後仰(只在預告/撞開時使用)
    // 天敵身體面向的水平方向(不含模型的 Model Yaw Offset、前傾、吃痛擺動)
    public Vector3 FacingDirection => Quaternion.Euler(0f, yaw, 0f) * Vector3.forward;

    float flinchStart = -10f;
    float flinchSide = 1f;                       // 往天敵自己的右(+1)/左(-1)/正後方(0)彎
    Vector3 flinchDir = Vector3.back;            // 彎過去的方向(世界、水平、單位向量)

    // 被打中:沒給位置 = 往後彎
    public void HitFlinch()
    {
        flinchSide = 0f;
        flinchDir = -FacingDirection;
        flinchStart = Time.time;
    }

    // 以嘴尖(標靶的中心)為準,往打中位置的反方向彎:從玩家看打在中間偏右 → 往玩家的左邊彎。
    // 打在正中間(左右偏不到 Center 那麼多)→ 往後仰。2026-12-22 使用者:要彎折,不要搖動
    public void HitFlinchFrom(Vector3 hitPoint, Vector3 reference)
    {
        Vector3 right = Quaternion.Euler(0f, yaw, 0f) * Vector3.right;
        float x = Vector3.Dot(hitPoint - reference, right);   // 打中位置在天敵自己的右邊(+)/左邊(-)
        const float center = 0.01f;                            // 世界公尺:比這個還靠中間就算正中間
        if (Mathf.Abs(x) > center) { flinchSide = -Mathf.Sign(x); flinchDir = right * flinchSide; }
        else { flinchSide = 0f; flinchDir = -FacingDirection; }
        flinchStart = Time.time;
        string side = flinchSide > 0f ? "天敵自己的右邊(玩家看是左邊)" : flinchSide < 0f ? "天敵自己的左邊(玩家看是右邊)" : "後面";
        Debug.Log($"[Heron] 被標靶打中(偏 {x:F3}),身體往{side}彎", this);
    }

    // 目前彎折的角度(度,0 以上);方向是 FlinchDirection。HeronNeckAim 用它讓脖子和頭一起彎
    public float FlinchDegrees => FlinchDeg();
    /// 彎過去的方向(世界、水平)
    public Vector3 FlinchDirection => flinchDir;

    // 0.08 秒內彎到底 → 停住 → 平順回正,不搖擺
    float FlinchDeg()
    {
        float t = Time.time - flinchStart;
        if (hitFlinchDeg <= 0f || t < 0f || t > hitFlinchSeconds) return 0f;
        const float attack = 0.08f;
        float holdEnd = Mathf.Max(attack, hitFlinchSeconds * hitFlinchHoldPart);
        float v = t < attack ? Mathf.Sin(t / attack * Mathf.PI * 0.5f)
            : t < holdEnd ? 1f
            : 1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(holdEnd, hitFlinchSeconds, t));
        return hitFlinchDeg * v;
    }

    void ApplyRotation(float tilt)
    {
        // 吃痛時身體左右擺(繞面向軸滾動;HeronHipLean 會讓腳留在地上)
        float sway = PainShaking && painBodySwayDeg > 0f
            ? Mathf.Sin(HeronTime * painBodySwayHz * 2f * Mathf.PI) * painBodySwayDeg : 0f;
        // 被打中:整個身體往 flinchDir 傾倒(繞腳底),頭和身體也轉開一點(往右彎就往右轉)
        float flinch = FlinchDeg();
        Quaternion lean = flinch > 0f ? Quaternion.AngleAxis(flinch, Vector3.Cross(Vector3.up, flinchDir)) : Quaternion.identity;
        transform.rotation = lean
                           * Quaternion.Euler(0f, yaw + flinch * flinchSide * hitFlinchYawMul, 0f)
                           * Quaternion.Euler(-tilt, 0f, sway)
                           * Quaternion.Euler(0f, modelYawOffsetDeg, 0f);
    }

    void SetVisible(bool v)
    {
        if (renderers == null) return;
        for (int i = 0; i < renderers.Length; i++)
            if (renderers[i] != null) renderers[i].enabled = v && rendererWasEnabled[i];
    }

    static Vector3 Flat(Vector3 v) { return new Vector3(v.x, 0f, v.z); }
}
