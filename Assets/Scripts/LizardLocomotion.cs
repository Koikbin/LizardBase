using UnityEngine;
using UnityEngine.XR;

/// 手抓住表面後，手相對身體移動多少，身體就往反方向移動多少。
/// 一般表面（地面）：手碰到就抓住，只能水平爬行。
/// Tag 為 Climbable 的表面（牆）：手碰到並按住 Grip 才抓住，可以往任何方向爬，抓住時不受重力影響，放開 Grip 才會放手。
/// （Climb Without Grip 勾選時不用按 Grip：手碰到牆就抓住，手離開牆就放開。）
///
/// 用手(手部追蹤,HandInput.UsingHands)時:
///   地面:不看模型表面,手掌低於「校準的地面高度 + Ground Grab Margin」就算抓地(虛擬平面,坐著站著都一樣);
///         手往後拖多少、身體往頭的前方走多少;放開後有一小段滑行。
///   牆(Climbable):手碰到表面就抓住、手離開表面就放開(Climb Grip With Fist 打勾時改成要握拳)。
///   手的位置用手掌中心(HandInput),不用手把錨點。手把模式完全照舊。
///
/// 沒有頭顯時（場景裡有啟用的 DebugInput、Simulate Hands 有勾、沒有偵測到 XR 裝置），改用滑鼠模擬手：
/// 按住滑鼠左鍵 = 左手、按住 F = 右手，手會放到滑鼠游標指到的表面上並按住 Grip；
/// 按著往下拖，手就往身體拉，身體會往前（地面）或往上（牆）移動。
[RequireComponent(typeof(CharacterController))]
public class LizardLocomotion : MonoBehaviour
{
    private const string ClimbableTag = "Climbable";

    [Header("References")]
    [SerializeField] private CharacterController characterController;
    [SerializeField] private Transform trackingSpace;
    [SerializeField] private Transform leftHandAnchor;
    [SerializeField] private Transform rightHandAnchor;
    [SerializeField] private Transform cameraTransform;

    [Header("Grab")]
    [Tooltip("手距離表面多近會抓住（公尺）")]
    [SerializeField] private float grabRadius = 0.12f;
    [Tooltip("手距離地面多遠會放開（公尺），要比 Grab Radius 大，避免在邊界反覆抓放")]
    [SerializeField] private float releaseRadius = 0.18f;
    [SerializeField] private LayerMask surfaceMask = ~0;
    [Tooltip("用手時:除了掌心,五根手指(指尖 + 中段)碰到牆也算抓住")]
    [SerializeField] private bool grabWithFingers = true;
    [Tooltip("手指碰到牆的距離(真實公尺);已經抓著時放開的距離是這個 × (Release Radius / Grab Radius)")]
    [SerializeField] private float fingerGrabRadius = 0.04f;
    [Tooltip("在這些範圍裡,手碰到的任何物件都可以抓(不用 Climbable 標籤),例如整個實驗室。手在校準地面高度時照樣算地面(爬行)")]
    [SerializeField] private GameZone[] grabAnythingZones = new GameZone[0];
    [Tooltip("站在地面或桌面上、兩手都沒抓著牆時,手在這些範圍裡不吸牆(例如放硬碟的電腦桌:螢幕、主機、旁邊的斜牆都很近,一伸手就被吸過去)。" +
             "已經抓著牆往上爬時照樣可以抓,從桌子前緣爬上來不受影響。有 Climbable 標籤的照樣可以抓")]
    [SerializeField] private GameZone[] groundedNoClimbZones = new GameZone[0];
    [Tooltip("就算在上面的範圍裡也不能抓的碰撞體(例如看不見的擋牆)")]
    [SerializeField] private Collider[] neverClimbable = new Collider[0];
    [Tooltip("這些物件(含所有子物件)的碰撞體手都不能抓,例如地洞的水晶。舌頭照樣可以黏")]
    [SerializeField] private Transform[] neverClimbableRoots = new Transform[0];
    [Tooltip("勾選 = 舌頭可以吃的東西(TongueFood:水晶礦石、水珠)手不能抓著爬")]
    [SerializeField] private bool edibleNotClimbable = true;
    private readonly System.Collections.Generic.Dictionary<Collider, bool> neverClimbCache = new System.Collections.Generic.Dictionary<Collider, bool>();
    [Tooltip("勾選 = 拿手把時也能在上面的範圍裡抓任何牆面(和徒手一樣:靠近就吸上去、手往上伸不會把身體往下拉)。不勾 = 拿手把只能抓 Climbable 牆")]
    [SerializeField] private bool zoneClimbWithControllers = true;
    [Tooltip("勾選 = 拿手把在上面的範圍裡時,移動規則和徒手完全一樣:地面看校準高度、不看掌心方向、往頭的前方走、放開會滑一小段、爬牆平滑;" +
             "而且往上伸的手不會帶動身體。不勾 = 2026-12-16 早上的舊規則")]
    [SerializeField] private bool zoneControllersLikeHands = true;
    [Tooltip("拿手把照徒手規則爬牆時,兩手都離開牆之後這麼久(秒)內先停在原地不往下掉;換手、經過窗洞短暫抓空時不會一頓一頓往下掉。0 = 馬上掉")]
    [SerializeField] private float controllerReleaseGrace = 0.3f;
    private float climbGraceLeft;
    [Tooltip("拿手把時:手離校準地面不到這麼高(真實公尺)就當成在地上爬,不會吸到旁邊的牆或桌腳")]
    [SerializeField] private float controllerZoneGroundMargin = 0.2f;
    [Tooltip("拿手把時,手離牆多近就吸上去抓住(真實公尺)。2026-12-16 實測:站在南窗下的岩石平台上,手離實驗室牆面還差 0.4~0.6")]
    [SerializeField] private float controllerZoneGrabRadius = 0.5f;
    [Tooltip("拿手把時,抓住後手離牆多遠才放開(真實公尺),要比上面大")]
    [SerializeField] private float controllerZoneReleaseRadius = 0.6f;
    [Tooltip("在上面的範圍裡,掌心離牆多近就吸上去抓住(真實公尺;範圍外用 Grab Radius)")]
    [SerializeField] private float zoneGrabRadius = 0.3f;
    [Tooltip("在上面的範圍裡,已經抓著時掌心離牆多遠才放開(真實公尺)")]
    [SerializeField] private float zoneReleaseRadius = 0.4f;
    [Tooltip("在上面的範圍裡,表面法線的 y 小於這個才算牆(可以抓);大於 = 地板、桌面,照原本爬行的規則")]
    [Range(0f, 1f)] [SerializeField] private float zoneWallMaxNormalY = 0.7f;

    [Header("Movement")]
    [Tooltip("手移動 1 公尺時，身體移動幾公尺")]
    [SerializeField] private float pullGain = 1f;
    [Tooltip("爬牆時手移動 1 公尺,身體移動幾公尺。1 = 手釘在牆上不滑;大於 1 手會沿著牆滑走、容易鬆手")]
    [SerializeField] private float climbPullGain = 1f;
    [Tooltip("手速超過這個值（公尺/秒）視為追蹤跳動，該幀不移動")]
    [SerializeField] private float maxHandSpeed = 6f;
    [Tooltip("在地面上能否往視線後方移動。關閉時，手貼地往前伸不會把身體往後推")]
    [SerializeField] private bool allowBackwardOnGround = false;
    [Tooltip("手在地面上主要是上下動(上下量 > 水平量 × 這個比例)時不算拖地,避免抬手、放手時身體往前挪")]
    [SerializeField] private float verticalMoveRatio = 1f;
    [Tooltip("手抓住地面後,要先往後拖超過這個距離(真實公尺)才開始移動身體;手輕微晃動不會觸發")]
    [SerializeField] private float dragStartDistance = 0.02f;
    [SerializeField] private float gravity = -9.8f;

    [Header("攀爬")]
    [Tooltip("勾選 = 手碰到 Climbable 表面就自動抓住開始攀爬,不用按 Grip;手離開表面就放開")]
    [SerializeField] private bool climbWithoutGrip = false;

    [Header("手部追蹤(用手時;拿手把時不影響)")]
    [Tooltip("打勾 = 偵測到用手(沒有拿手把)時改用 HandInput 的手掌位置與下面的規則")]
    [SerializeField] private bool useHandTracking = true;
    [Tooltip("手掌低於「校準的地面高度 + 這個值」(真實公尺)就算抓住地面")]
    [SerializeField] private float groundGrabMargin = 0.04f;
    [Tooltip("抓住地面後,手掌高於「地面 + 這個值」才放開(要比 Grab Margin 大,避免在邊界反覆抓放)")]
    [SerializeField] private float groundReleaseMargin = 0.07f;
    [Tooltip("打勾 = 用手時也要掌心朝下才算抓地(掌心方向還沒在頭盔上驗證,預設關)")]
    [SerializeField] private bool requirePalmDownWithHands = false;
    [Tooltip("打勾 = 地面爬行時身體只往頭的前方走(手往後拖的量),左右的手部移動不算;轉向靠真的轉身")]
    [SerializeField] private bool steerByHead = true;
    [Tooltip("用手:手抓著地面(低於虛擬地面)時往左或右橫撥 → 轉向。拿手把時不影響")]
    [SerializeField] private bool enableHandSnapTurn = true;
    public enum HandTurnMode { Continuous, Snap, Fist }
    [Tooltip("Fist = 單手握拳往旁邊拉,手移多少轉多少,放開就停(任何高度,兩手同時握拳不轉);\n" +
             "Continuous = 抓著地面往旁邊拖(轉完要手回起點才能再轉);Snap = 抓著地面一撥一次轉 Snap Turn Angle 度")]
    [SerializeField] private HandTurnMode handTurnMode = HandTurnMode.Fist;
    [Tooltip("握拳:握拳後手要先往旁邊移這麼多(真實公尺)才開始轉,握拳那一下的晃動不算")]
    [SerializeField] private float fistTurnStartDistance = 0.02f;
    [Tooltip("握拳:打勾 = 右手只能往右拉(身體往左轉)、左手只能往左拉(身體往右轉),往內拉不轉")]
    [SerializeField] private bool fistTurnOutwardOnly = false;
    [Tooltip("握拳:轉向中手指一開始張開、握拳程度(0~1)低於這個值就馬上停止轉向,不等 HandInput 的放開判定(0.3 + 0.15 秒)。" +
             "停止後要真的張開手再握一次才能再轉")]
    [Range(0.3f, 0.95f)] [SerializeField] private float fistTurnReleaseAt = 0.65f;
    [Tooltip("握拳:開始轉的時候,轉向那隻手的握拳程度(0~1)至少要這麼多(半握的手不會開始轉)")]
    [Range(0.5f, 1f)] [SerializeField] private float fistTurnMinFist = 0.8f;
    [Tooltip("握拳:開始轉的時候,兩隻手的握拳程度要相差這麼多以上(一手握拳、一手張開才轉;另一隻手追蹤不到算 0)。只在開始時檢查")]
    [Range(0f, 1f)] [SerializeField] private float fistTurnMinDifference = 0.3f;
    [Tooltip("握拳:打勾 = 一次握拳只往開始拉的那個方向轉,往回拉不轉(放開拳頭時順勢往回不會轉回去)")]
    [SerializeField] private bool fistTurnOneWay = true;
    [Tooltip("握拳:印出轉向開始/結束,以及「握著拳往旁邊移、卻沒有轉」的原因(每隻手每 0.5 秒最多一行),用來查轉向不靈敏")]
    [SerializeField] private bool logFistTurn = true;
    [Tooltip("握拳/連續:手橫向移動 1 公尺(真實)轉幾度。200 = 手移 30 公分轉 60°")]
    [SerializeField] private float turnDegreesPerMeter = 200f;
    [Tooltip("Snap:一次轉幾度")]
    [SerializeField] private float snapTurnAngle = 30f;
    [Tooltip("橫向手速超過這個值(真實公尺/秒)才開始轉")]
    [SerializeField] private float snapTurnSpeed = 0.4f;
    [Tooltip("連續:橫向手速低於這個值(真實公尺/秒)持續 0.1 秒 = 這一撥結束")]
    [SerializeField] private float turnEndSpeed = 0.15f;
    [Tooltip("橫向速度要大於「前後速度 × 這個比例」才算橫撥(也用來判斷這一撥不算爬行)")]
    [SerializeField] private float snapTurnSideRatio = 2f;
    [Tooltip("轉完後這隻手停用轉向,直到手往回移到離起點(左右方向)這個距離內(真實公尺)才能再轉;擺回去的動作不會轉回去")]
    [SerializeField] private float turnReturnMargin = 0.05f;
    [Tooltip("停用轉向最多幾秒(手一直沒回到起點時解鎖);0 = 一定要回到起點")]
    [SerializeField] private float turnLockTimeout = 0f;
    [Tooltip("兩次轉向至少間隔幾秒(兩手同時撥只轉一隻)")]
    [SerializeField] private float snapTurnCooldown = 0.3f;
    [Tooltip("不勾 = 抓住地面拖動世界:手往右撥 → 身體往左轉。勾選 = 反過來")]
    [SerializeField] private bool invertSnapTurn = false;
    [Tooltip("放開地面後滑行多久(秒)才停下;0 = 不滑行")]
    [SerializeField] private float glideSeconds = 0.35f;
    [Tooltip("滑行速度上限(真實公尺/秒)")]
    [SerializeField] private float maxGlideSpeed = 1.5f;
    [Tooltip("抓地時估計滑行速度的平滑時間(秒)")]
    [SerializeField] private float glideVelocitySmoothing = 0.08f;
    [Tooltip("用手時:打勾 = 手碰到牆 + 握拳才抓得住,張開手就放開(可以換手、往上伸不會把自己拖下去)。" +
             "不勾 = 手碰到牆就抓住、離開牆才放開(同 Climb Without Grip)。拿手把時照 Climb Without Grip")]
    [SerializeField] private bool climbGripWithFist = false;
    [Tooltip("抓著牆時手的追蹤中斷,這麼久(秒)內維持抓住,不會突然掉下去")]
    [SerializeField] private float lostTrackingHoldSeconds = 0.5f;
    [Tooltip("用手爬牆時,身體移動的平滑時間(秒)。手部追蹤的位置一直有小幅跳動,爬牆時手的移動 1:1 變成視角移動,畫面會抖;" +
             "平滑後比較順,但身體會比手慢一點點跟上。0 = 不平滑(舊的行為)。拿手把時不影響")]
    [SerializeField] private float handClimbSmoothing = 0.08f;
    [Tooltip("用手爬牆時,平滑後的身體速度低於這個值(真實公尺/秒)就當作手沒在動,身體不動(濾掉手停在牆上時的跳動)。0 = 不過濾")]
    [SerializeField] private float handClimbStillSpeed = 0.03f;
    [Tooltip("用手爬牆時,手速超過這個值(真實公尺/秒)當作追蹤跳動,該幀不移動(比 Max Hand Speed 嚴;正常往下拉很少超過 2)")]
    [SerializeField] private float handClimbMaxSpeed = 2.5f;

    [Header("掌心朝下才算摸地(拖地前進、兩手往下推跳躍都要)")]
    [Tooltip("打勾 = 掌心朝下時手才算碰到地面;手側著、手背朝下碰到地面不會前進也不會跳。抓牆不受影響")]
    [SerializeField] private bool requirePalmDown = true;
    [Tooltip("掌心方向和正下方的夾角小於這個值(度)才算掌心朝下")]
    [SerializeField] private float palmDownMaxAngle = 60f;
    [Tooltip("已經抓住地面時放寬這麼多度,避免在邊界反覆抓放")]
    [SerializeField] private float palmDownHysteresis = 10f;
    [Tooltip("左手掌心方向(手把的本地座標)。握著手把時左手掌心朝 +X;右手自動把 X 反過來(-X)")]
    [SerializeField] private Vector3 leftPalmLocalNormal = Vector3.right;

    [Header("跳躍:兩手同時碰著地面、一起快速往下推 → 往看的方向彈出去")]
    [SerializeField] private bool enableJump = true;
    [Tooltip("兩隻手往下推的速度都超過這個值才跳(公尺/秒,真實的手速)")]
    [SerializeField] private float jumpPushSpeed = 0.8f;
    [Tooltip("手往下推到這個速度 = 跳最遠")]
    [SerializeField] private float jumpFullPushSpeed = 2.0f;
    [Tooltip("起跳往上的速度(公尺/秒):最輕 ~ 最用力")]
    [SerializeField] private Vector2 jumpUpSpeed = new Vector2(1.6f, 2.6f);
    [Tooltip("起跳往前的速度(公尺/秒):最輕 ~ 最用力")]
    [SerializeField] private Vector2 jumpForwardSpeed = new Vector2(1.2f, 3.0f);
    [Tooltip("手離開地面後多久內往下推還算數(秒);往下推時手會穿進地面,碰不到了")]
    [SerializeField] private float jumpGroundMemory = 0.2f;
    [SerializeField] private float jumpCooldown = 0.4f;
    [Tooltip("打勾(預設)= 兩手都掌心朝下摸著地面、同時快速往後滑才跳(下面兩個速度)。\n" +
             "不勾 = 舊的方式:兩手碰著地面一起往下推(Jump Push Speed)")]
    [SerializeField] private bool jumpBySlidingBack = true;
    [Tooltip("兩隻手往後滑的水平速度都超過這個值才跳(公尺/秒,真實的手速)。平常爬行是一手一手拖,比這個慢")]
    [SerializeField] private float jumpSlideSpeed = 1.0f;
    [Tooltip("兩手往後滑到這個速度 = 跳最遠")]
    [SerializeField] private float jumpFullSlideSpeed = 2.2f;

    [Header("坐著玩:把真實的某個高度當作遊戲地面(手放在這個高度 = 摸到地面)")]
    [Tooltip("打勾 = 坐姿。真實高度 Seated Ground Height 會對到遊戲的地面")]
    [SerializeField] private bool seated = true;
    [Tooltip("坐著時當作地面的真實高度(公尺,從真實地板算)。0.62 ≈ 坐著手放在大腿上")]
    [SerializeField] private float seatedGroundHeight = 0.62f;
    [Tooltip("按右手 B:把現在兩手的高度設成地面(會記住)")]
    [SerializeField] private bool allowGroundCalibration = true;
    private const string GroundHeightKey = "seatedGroundHeight";
    private static float? sessionGroundHeight;   // 這次執行中按 B 校準的地面,換場景、重設視角都沿用
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)] static void ResetSessionGround() { sessionGroundHeight = null; }

    [Header("重設視角:依照玩家現在的頭的位置,把視角放回蜥蜴身上")]
    [Tooltip("打勾 = 開始時自動重設一次(頭部追蹤穩定後)。每個人坐的高度、位置不同,不重設容易穿進地裡或摸不到地面")]
    [SerializeField] private bool autoResetViewOnStart = true;
    [Tooltip("重設後,眼睛離遊戲地面的真實高度(公尺)。坐著時眼睛到大腿/桌面大約 0.55 m")]
    [SerializeField] private float eyeHeightAboveGround = 0.55f;
    [Tooltip("開始後等幾秒、頭部追蹤穩定了才自動重設")]
    [SerializeField] private float autoResetDelay = 0.5f;
    [Tooltip("左手 Y:隨時重設視角。另外長按 Meta 鍵重新置中時也會自動重設")]
    [SerializeField] private bool allowManualReset = true;
    private bool viewResetDone;
    [System.NonSerialized] public bool SkipAutoResetOnce;   // 下次啟用(OnEnable)時不自動重設視角
    private float viewResetAt;

    [Header("回饋 / 除錯")]
    [Tooltip("抓住地面或牆面時手把震一下")]
    [SerializeField] private bool hapticOnGrab = true;
    [Tooltip("每秒在 Log 印一次雙手離最近表面多遠、有沒有抓住(用 adb logcat 看)")]
    [SerializeField] private bool logDiagnostics = true;

    [Header("Debug")]
    [SerializeField] private bool logGrabEvents = true;
    [Tooltip("模擬手時，手最遠能伸多遠（公尺，從相機算起）")]
    [SerializeField] private float debugReach = 1.5f;
    [Tooltip("模擬手放開時的位置（相機的本地座標，左手會自動把 X 變負）")]
    [SerializeField] private Vector3 debugRestOffset = new Vector3(0.2f, -0.05f, 0.1f);

    private class Hand
    {
        public string name;
        public float side;               // 左手 -1、右手 +1，模擬手用
        public Transform anchor;
        public Vector3 position;         // 這一幀手的世界座標（真實追蹤或模擬）
        public bool simulatedPressed;
        public Vector3 previousLocalPosition;
        public bool hasPreviousPosition;
        public bool isGrabbing;
        public bool onClimbable;
        public Vector3 localVelocity;    // 手在 TrackingSpace 裡的速度(真實公尺/秒,平滑過)
        public float hapticUntil;
        public bool hapticOn;
        public float lastGroundTime = -10f;
        public float dragAccum;          // 這次抓住地面後往後拖了多遠(真實公尺)
        public bool dragStarted;         // 已經拖超過 dragStartDistance,開始移動身體
        public float palmAngle;          // 掌心和正下方的夾角(度),除錯用
        public bool tracked = true;      // 用手時:這隻手有追蹤到(手把模式一律 true)
        public float lostSince = -10f;   // 用手時:開始追蹤不到的時間
        public Vector3 palmNormal;       // 用手時:掌心方向(HandInput)
        public readonly Vector3[] fingerPoints = new Vector3[10];   // 用手時:指尖 + 手指中段(世界)
        public int fingerCount;
        // 用手轉向:Idle → Turning(連續轉中)→ Locked(轉完,等手回到起點)→ Idle
        public TurnState turnState;
        public bool turnArmed;           // Idle 時要先有一幀橫向速度低於門檻才能開始(剛解鎖還在往回擺不會反向轉)
        public Vector3 turnStart;        // 這一撥起點(TrackingSpace 本地,真實公尺)
        public Vector3 turnRight;        // 這一撥開始時頭的右方(TrackingSpace 本地)
        public float turnSign;           // 這一撥往右 +1、往左 -1
        public float turnSlowTime;       // 橫向速度低於 turnEndSpeed 的累積時間
        public float lockedAt;
        public Vector3 turnPrevLocal;
        public bool hasTurnPrev;
        public bool fist;                // 用手時這隻手握拳(HandInput)
        public float turnAccum;          // 握拳轉向:握拳後還沒開始轉前累積的橫向移動(真實公尺)
        public float fist01;             // 握拳程度 0~1(HandInput,沒有遲滯)
        public bool fistTurnSpent;       // 這次握拳已經因為手指張開而停止,要真的放開再握才能再轉
        public float lastFistTurnMissLog = -10f;
        public float climbSince = -10f;  // 這隻手這次開始抓著牆的時間
        public float pushAccum;          // 往牆推:連續往牆推了多遠(真實公尺)
    }
    private enum TurnState { Idle, Turning, Locked }

    private readonly Collider[] overlapResults = new Collider[16];
    private readonly RaycastHit[] rayResults = new RaycastHit[16];
    private Hand leftHand;
    private Hand rightHand;
    private float verticalVelocity;
    private Camera debugCamera;

    public bool IsAirborne => airborne;
    public event System.Action Jumped;
    public event System.Action GroundCalibrated;
    public bool ExternalPause { get; set; }
    /// 這一幀是不是用手(手部追蹤)在爬
    public bool HandMode => handMode;
    /// 目前的地面高度(真實公尺,從真實地板算;用手時手掌低於這個 + 餘裕 = 抓地)
    public float GroundHeight => seated ? seatedGroundHeight : 0f;
    private bool handMode;
    private bool controllersLikeHands;   // 這一幀:拿手把、在「任何牆面都能抓」的範圍裡 → 照徒手的規則
    /// 用手轉向:是否啟用、最近一次轉的方向(-1 = 往左、+1 = 往右)和時間(偵錯面板用)
    public bool HandSnapTurnEnabled => enableHandSnapTurn;
    public bool HandTurnLocked => (leftHand != null && leftHand.turnState == TurnState.Locked) || (rightHand != null && rightHand.turnState == TurnState.Locked);
    public bool HandTurning => (leftHand != null && leftHand.turnState == TurnState.Turning) || (rightHand != null && rightHand.turnState == TurnState.Turning);
    public int LastSnapTurnDirection { get; private set; }
    public float LastSnapTurnTime { get; private set; } = -10f;
    private TonguePull tonguePull;
    private Vector3 glideVelocity;   // 抓地時估計的身體速度(世界,水平)
    private Vector3 glideDirection;
    private float glideSpeed, glideStartSpeed;
    private bool gliding;   // 舌頭拉動時暫停爬行與重力(不用 enabled,避免 OnEnable 觸發自動重設視角)
    private bool airborne;
    private Vector3 airVelocity;
    private float lastJumpTime = -10f;

    [Header("撞到場地邊界會彈回來")]
    [Tooltip("從側面撞到 BounceSurface(場地外圍隱形牆)時,往回彈一小段,不會卡住")]
    [SerializeField] private bool bounceOffSurfaces = true;
    [Tooltip("彈回去的距離(真實公尺,會乘上玩家縮放)")]
    [SerializeField] private float bounceDistance = 0.2f;
    [Tooltip("彈回去花多久(秒),這段時間手的拉動不算")]
    [SerializeField] private float bounceDuration = 0.18f;
    [Tooltip("彈完之後多久內不會再彈(避免貼著葉子一直抖)")]
    [SerializeField] private float bounceCooldown = 0.1f;
    private Vector3 bounceDirection;
    private float bounceRemaining;        // 還要退多遠(世界座標);用距離算,幀率低也會退完整段
    private float bounceSpeed;
    private float bounceEndTime = -10f;
    public bool IsBouncing => bounceRemaining > 0f;

    // 站在石頭階梯旁、比石頭低的坑壁上:抓不住,一直往下滑(SlipperySlope)
    public bool IsSliding { get; private set; }
    private float slideSpeed;

    // 沼澤(SwampZone):站在沼澤上會慢慢下沉,手抓不住泥巴,要快速揮手才浮得起來、往前走
    public bool InSwamp { get; private set; }
    public float SwampDepth01 => SwampZone.Instance != null && SwampZone.Instance.maxSinkDepth > 0f ? swampDepth / SwampZone.Instance.maxSinkDepth : 0f;
    public float SwampWave => swampWave;
    private float swampDepth;   // 已經沉多深(真實公尺)
    private float swampWave;    // 揮手力道 0~1(平滑過)

    // 給模型動畫用(LizardPoseDriver):手有沒有抓住地面或牆
    public bool IsLeftGrabbing => leftHand != null && leftHand.isGrabbing;
    public bool IsRightGrabbing => rightHand != null && rightHand.isGrabbing;

    public bool IsClimbing => (leftHand != null && leftHand.onClimbable)
                           || (rightHand != null && rightHand.onClimbable);

    // 給其他元件看手在哪(例如窗戶爬進去輔助):這一幀手的世界座標、有沒有追蹤到
    public bool TryGetHand(bool left, out Vector3 position, out bool tracked, out bool onClimbable)
    {
        var h = left ? leftHand : rightHand;
        position = h != null ? h.position : Vector3.zero;
        tracked = h != null && h.tracked;
        onClimbable = h != null && h.onClimbable;
        return h != null;
    }

    /// 有啟用 DebugInput 並勾選 Simulate Hands，而且沒有接頭顯時，用滑鼠模擬手。
    public static bool UseSimulatedHands =>
        DebugInput.Active && DebugInput.SimulateHands && !XRSettings.isDeviceActive;

    private void Awake()
    {
        // 自動重設視角時,地面高度每次都依當下的人重新算,不沿用上一位玩家存的校準
        if (!autoResetViewOnStart && PlayerPrefs.HasKey(GroundHeightKey)) seatedGroundHeight = PlayerPrefs.GetFloat(GroundHeightKey);
        leftHand = new Hand { name = "左手", side = -1f, anchor = leftHandAnchor };
        rightHand = new Hand { name = "右手", side = 1f, anchor = rightHandAnchor };
        if (cameraTransform != null) debugCamera = cameraTransform.GetComponent<Camera>();
    }

    private void OnEnable()
    {
        verticalVelocity = 0f;
        ResetHand(leftHand);
        ResetHand(rightHand);
        // 2026-12-22:爬窗動畫(WindowClimbIn)暫停再恢復爬行時不要自動重設視角,不然一爬出窗戶視角就突然轉
        viewResetDone = SkipAutoResetOnce;
        SkipAutoResetOnce = false;
        viewResetAt = Time.time + autoResetDelay;
        HookSystemRecenter();
    }

    private void OnDisable()
    {
        ResetHand(leftHand);
        ResetHand(rightHand);
        if (hookedDisplay != null) hookedDisplay.RecenteredPose -= OnSystemRecenter;
        hookedDisplay = null;
    }

    private OVRDisplay hookedDisplay;
    // OVRManager 可能比這個元件晚建立,所以 Update 裡也會再試
    private void HookSystemRecenter()
    {
        if (hookedDisplay != null || OVRManager.display == null) return;
        hookedDisplay = OVRManager.display;
        hookedDisplay.RecenteredPose += OnSystemRecenter;
    }

    // 長按 Meta 鍵重新置中後,系統會把追蹤原點移到頭的位置,這時再把視角放回蜥蜴身上
    private void OnSystemRecenter() => ResetView();

    private void Update()
    {
        if (Time.deltaTime <= 0f) return;
        TickFaceTurn();

        bool leftGrip, rightGrip;
        if (UseSimulatedHands)
        {
            leftGrip = SimulateHand(leftHand, DebugInput.LeftHand);
            rightGrip = SimulateHand(rightHand, DebugInput.RightHand);
        }
        else
        {
            ApplySeatedOffset();
            HookSystemRecenter();
            if (autoResetViewOnStart && !viewResetDone && Time.time >= viewResetAt && HeadTracked()) ResetView();
            // 按住 BlowMicDetector 的修飾鍵(左手食指扳機)時,Y 和左握把是偵錯鍵:不重設視角、左手不抓
            bool debugModifier = BlowMicDetector.ModifierHeld;
            if (allowManualReset && !debugModifier && OVRInput.GetDown(OVRInput.Button.Two, OVRInput.Controller.LTouch)) ResetView();
            if (allowGroundCalibration && OVRInput.GetDown(OVRInput.Button.Two, OVRInput.Controller.RTouch)) CalibrateGround();
            var hi = useHandTracking ? HandInput.Instance : null;
            handMode = hi != null && hi.UsingHands;
            if (handMode)
            {
                leftGrip = ReadTrackedHand(leftHand, hi.left);
                rightGrip = ReadTrackedHand(rightHand, hi.right);
            }
            else
            {
                leftHand.tracked = rightHand.tracked = true;
                leftHand.position = leftHand.anchor.position;
                rightHand.position = rightHand.anchor.position;
                leftGrip = !debugModifier && OVRInput.Get(OVRInput.Button.PrimaryHandTrigger, OVRInput.Controller.LTouch);
                rightGrip = OVRInput.Get(OVRInput.Button.PrimaryHandTrigger, OVRInput.Controller.RTouch);
            }
        }
        if (ExternalPause) { ResetHand(leftHand); ResetHand(rightHand); verticalVelocity = 0f; airborne = false; airVelocity = Vector3.zero; ResetGlide(); wallHold = false; wasSupported = false; }
        else Tick(Time.deltaTime, leftGrip, rightGrip);
        UpdateHaptics(leftHand, OVRInput.Controller.LTouch);
        UpdateHaptics(rightHand, OVRInput.Controller.RTouch);
        if (logDiagnostics && Time.time >= nextDiagTime)
        {
            nextDiagTime = Time.time + 1f;
            Debug.Log($"[Loco] 玩家 {transform.position} 著地={characterController.isGrounded} 縮放={SizeScale:F2}" +
                      (InSwamp || swampDepth > 0f ? $" 沼澤={InSwamp} 沉 {swampDepth:F2}m 揮手 {swampWave:F2}" : "") + " | " +
                      $"{Diag(leftHand, leftGrip)} | {Diag(rightHand, rightGrip)}");
        }
    }

    // 用手:手的位置 = 手掌中心;追蹤不到時不移動身體。回傳「握拳」(爬牆的 Grip)
    private bool ReadTrackedHand(Hand hand, HandInput.Hand d)
    {
        hand.fist = d.valid && d.isFist;
        hand.fist01 = d.valid ? d.fist01 : 0f;
        if (!d.valid)
        {
            if (hand.tracked) hand.lostSince = Time.time;
            hand.tracked = false;
            hand.hasPreviousPosition = false;   // 追蹤回來那一幀手會跳,不能算成拉動
            hand.fingerCount = 0;
            if (hand.anchor != null) hand.position = hand.anchor.position;
            return false;
        }
        hand.tracked = true;
        hand.position = d.palm;
        hand.palmNormal = d.palmNormal;
        hand.fingerCount = Mathf.Min(d.fingerPointCount, hand.fingerPoints.Length);
        for (int i = 0; i < hand.fingerCount; i++) hand.fingerPoints[i] = d.fingerPoints[i];
        return climbGripWithFist && d.isFist;
    }

    /// 按著：手放到游標指到的表面（太遠就停在最遠處的空中）；放開：手回到相機旁邊。回傳是否按住 Grip。
    private bool SimulateHand(Hand hand, bool pressed)
    {
        // 按下或放開那一幀手會瞬移，不能算成拉動
        if (pressed != hand.simulatedPressed) hand.hasPreviousPosition = false;
        hand.simulatedPressed = pressed;

        if (!pressed)
        {
            Vector3 rest = new Vector3(debugRestOffset.x * hand.side, debugRestOffset.y, debugRestOffset.z);
            hand.position = cameraTransform.TransformPoint(rest);
            return false;
        }

        Ray ray = debugCamera != null
            ? debugCamera.ScreenPointToRay(DebugInput.PointerPosition)
            : new Ray(cameraTransform.position, cameraTransform.forward);

        float reach = debugReach * SizeScale;
        hand.position = ray.GetPoint(reach);
        float nearest = reach;
        int count = Physics.RaycastNonAlloc(ray, rayResults, reach, surfaceMask, QueryTriggerInteraction.Ignore);
        for (int i = 0; i < count; i++)
        {
            RaycastHit hit = rayResults[i];
            if (hit.collider.transform.IsChildOf(transform) || hit.distance >= nearest) continue;
            nearest = hit.distance;
            hand.position = hit.point;
        }
        return true;
    }

    private float nextDiagTime;

    // 坐姿:TrackingSpace 往下移 Seated Ground Height,真實的這個高度就剛好是遊戲地面(TrackingSpace 的本地單位 = 真實公尺)
    private void ApplySeatedOffset()
    {
        if (trackingSpace == null) return;
        Vector3 lp = trackingSpace.localPosition;
        float y = seated ? -seatedGroundHeight : 0f;
        if (!Mathf.Approximately(lp.y, y)) trackingSpace.localPosition = new Vector3(lp.x, y, lp.z);
    }

    private const float MinTrackedHeadHeight = 0.5f;

    private bool HeadTracked()
    {
        if (cameraTransform == null) return false;
        if (OVRManager.instance != null && !OVRManager.isHmdPresent) return false;
        // 追蹤還沒開始時頭在原點。頭盔上剛開遊戲時,頭的 x、z 已經有值、高度卻還是 0,
        // 這時重設會把地面設在真實地板(2026-11-11 實測:頭高 0.00 → 地面 0.00,眼睛離地變成一公尺多),
        // 所以頭的真實高度至少要 MinTrackedHeadHeight 才算追蹤好了。坐著的人頭不會低於這個高度。
        return cameraTransform.localPosition.y > MinTrackedHeadHeight;
    }

    // 重設視角:
    //   1. 高度:地面 = 頭現在的真實高度 - Eye Height Above Ground → 不管多高、坐多低,眼睛離地面都一樣高
    //   2. 位置與方向:轉動、平移 TrackingSpace,讓頭剛好在蜥蜴身體正上方、面向蜥蜴的前方
    // TrackingSpace 的本地單位 = 真實公尺;OVRCameraRig 的縮放(0.25)會把它變成蜥蜴大小。
    public void ResetView()
    {
        if (trackingSpace == null || cameraTransform == null) return;
        viewResetDone = true;

        Vector3 head = cameraTransform.localPosition;   // 頭在 TrackingSpace 裡(真實公尺)
        seatedGroundHeight = Mathf.Clamp(head.y - eyeHeightAboveGround, 0f, 1.5f);
        if (sessionGroundHeight.HasValue) seatedGroundHeight = sessionGroundHeight.Value;

        Vector3 forward = cameraTransform.localRotation * Vector3.forward;
        float headYaw = Mathf.Atan2(forward.x, forward.z) * Mathf.Rad2Deg;
        Quaternion rot = Quaternion.Euler(0f, -headYaw, 0f);
        Vector3 rotatedHead = rot * head;

        trackingSpace.localRotation = rot;
        trackingSpace.localPosition = new Vector3(-rotatedHead.x, seated ? -seatedGroundHeight : 0f, -rotatedHead.z);

        // 膨脹放大/縮小時 ExpansionInput 會水平挪動 OVRCameraRig(讓頭不跳),來回幾次會累積偏移,
        // 視角就不在碰撞膠囊正上方、容易穿模。重設時一起歸零。
        Transform rig = trackingSpace.parent;
        if (rig != null && rig.parent == transform)
            rig.localPosition = new Vector3(0f, rig.localPosition.y, 0f);

        // 手的位置瞬間跳了,不能算成一次拉動
        ResetHand(leftHand);
        ResetHand(rightHand);
        if (leftHand != null && rightHand != null && Application.isPlaying)
        {
            Buzz(leftHand, 0.15f, 0.6f);
            Buzz(rightHand, 0.15f, 0.6f);
        }
        Debug.Log($"[Loco] 重設視角:頭高 {head.y:F2} m → 地面 {seatedGroundHeight:F2} m(眼睛離地 {eyeHeightAboveGround:F2} m),轉 {-headYaw:F0}°");
    }

    // 右手 B:兩手現在的高度(真實)當作地面,稍微往下 3 公分,手放著就算摸到
    private void CalibrateGround()
    {
        if (leftHand.anchor == null || rightHand.anchor == null) return;
        float h = (leftHand.anchor.localPosition.y + rightHand.anchor.localPosition.y) * 0.5f;   // 相對 TrackingSpace = 真實地板
        ApplyGroundCalibration(h - 0.03f);
    }

    /// 地面校準按鈕(伸手碰):玩家一隻手放在自己要爬行的高度、另一隻手去碰按鈕,
    /// 取兩隻手中「比較低的那隻」的手掌高度當地面(碰按鈕的手在胸口,比較高)。坐著、站著都一樣。
    /// 用手把時取兩個手把錨點中比較低的,稍微往下 3 公分(和右手 B 一樣)。回傳有沒有校準成功。
    public bool CalibrateGroundAtHands()
    {
        float h;
        var hi = useHandTracking ? HandInput.Instance : null;
        if (hi != null && hi.UsingHands)
        {
            bool l = hi.left.valid, r = hi.right.valid;
            if (!l && !r) { Debug.LogWarning("[Loco] 地面校準:兩隻手都沒追蹤到,沒有校準"); return false; }
            h = l && r ? Mathf.Min(hi.left.palmLocal.y, hi.right.palmLocal.y) : (l ? hi.left.palmLocal.y : hi.right.palmLocal.y);
            if (!(l && r)) Debug.LogWarning("[Loco] 地面校準:只追蹤到一隻手,用它的高度(可能是碰按鈕的那隻)");
        }
        else
        {
            if (leftHand.anchor == null || rightHand.anchor == null) return false;
            h = Mathf.Min(leftHand.anchor.localPosition.y, rightHand.anchor.localPosition.y) - 0.03f;
        }
        ApplyGroundCalibration(h);
        return true;
    }

    private void ApplyGroundCalibration(float realHeight)
    {
        seatedGroundHeight = Mathf.Clamp(realHeight, 0f, 1.5f);
        sessionGroundHeight = seatedGroundHeight;
        PlayerPrefs.SetFloat(GroundHeightKey, seatedGroundHeight);
        PlayerPrefs.Save();
        ApplySeatedOffset();
        Buzz(leftHand, 0.25f, 1f);
        Buzz(rightHand, 0.25f, 1f);
        Debug.Log($"[Loco] 地面高度校準 = 真實 {seatedGroundHeight:F2} m");
        GroundCalibrated?.Invoke();
    }

    // 手離最近的表面多遠(換算成真實公尺,跟抓取半徑比)
    private string Diag(Hand hand, bool grip)
    {
        float s = SizeScale;
        string nearest = "附近 0.5m 內沒有表面";
        int count = Physics.OverlapSphereNonAlloc(hand.position, 0.5f * s, overlapResults, surfaceMask, QueryTriggerInteraction.Ignore);
        float best = float.MaxValue;
        Collider bestC = null;
        for (int i = 0; i < count; i++)
        {
            var c = overlapResults[i];
            if (c.transform.IsChildOf(transform)) continue;
            Vector3 p = c is MeshCollider mc && !mc.convex ? c.ClosestPointOnBounds(hand.position) : c.ClosestPoint(hand.position);
            float d = Vector3.Distance(p, hand.position);
            if (d < best) { best = d; bestC = c; }
        }
        if (bestC != null)
            nearest = $"最近表面 {best / s:F2}m(真實,抓取半徑 {grabRadius:F2}m) {(bestC.transform.parent != null ? bestC.transform.parent.name : bestC.name)}/{bestC.name}";
        string below = Physics.Raycast(hand.position + Vector3.up * 0.05f * s, Vector3.down, out RaycastHit hb, 1.5f * s, surfaceMask, QueryTriggerInteraction.Ignore)
            ? $"正下方表面 {(hb.distance - 0.05f * s) / s:F2}m {hb.collider.name}" : "正下方 1.5m 內沒有表面";
        if (handMode) return $"{hand.name}(手) 追蹤={hand.tracked} 拳={grip} 抓住={hand.isGrabbing} 爬牆={hand.onClimbable} 手掌高={trackingSpace.InverseTransformPoint(hand.position).y:F2}m 地面={GroundHeight:F2}m";
        return $"{hand.name} grip={grip} 抓住={hand.isGrabbing} 爬牆={hand.onClimbable} 掌心離正下方={hand.palmAngle:F0}° 手高={(hand.position.y - transform.position.y) / s:F2}m(真實,離腳底) {below} {nearest}";
    }

    private void UpdateHaptics(Hand hand, OVRInput.Controller controller)
    {
        if (UseSimulatedHands) return;
        if (hand.hapticOn && Time.time > hand.hapticUntil)
        {
            OVRInput.SetControllerVibration(0f, 0f, controller);
            hand.hapticOn = false;
        }
    }

    private void Buzz(Hand hand, float seconds, float amplitude)
    {
        if (!hapticOnGrab || UseSimulatedHands) return;
        OVRInput.SetControllerVibration(0.5f, amplitude, hand == leftHand ? OVRInput.Controller.LTouch : OVRInput.Controller.RTouch);
        hand.hapticUntil = Time.time + seconds;
        hand.hapticOn = true;
    }

    // 玩家大小(OVRCameraRig 的縮放,含膨脹)。抓取半徑、手速上限、模擬手的距離都跟著縮放
    private float SizeScale => trackingSpace != null ? trackingSpace.lossyScale.x : 1f;

    private void Tick(float deltaTime, bool leftGrip, bool rightGrip)
    {
        InSwamp = DetectSwamp();
        controllersLikeHands = !handMode && zoneControllersLikeHands && ZoneClimbOn
            && (InGrabAnythingZone(transform.position) || InGrabAnythingZone(leftHand.position) || InGrabAnythingZone(rightHand.position));
        UpdateGrab(leftHand, leftGrip);
        UpdateGrab(rightHand, rightGrip);
        LogHandHeights(deltaTime);

        Vector3 leftMove = CalculateBodyMove(leftHand, deltaTime);
        Vector3 rightMove = CalculateBodyMove(rightHand, deltaTime);
        UpdateSnapTurn(leftHand);
        UpdateSnapTurn(rightHand);

        // 兩手都抓住時採用移動較多的那隻，這樣放著不動的手不會讓另一隻手的拉動減半
        Vector3 bodyMove = leftMove.sqrMagnitude >= rightMove.sqrMagnitude ? leftMove : rightMove;
        // 拿手把爬牆:有一隻手正在往下拉(身體往上)就用那隻,往上伸的另一隻手動得再快也不會搶走
        if (controllersLikeHands && leftHand.onClimbable && rightHand.onClimbable && (leftMove.y > 0f) != (rightMove.y > 0f))
            bodyMove = leftMove.y > 0f ? leftMove : rightMove;
        bodyMove = SmoothClimb(bodyMove, deltaTime);
        // 用手往牆面快速推 → 彈開(這一幀不照手的拉動移動)
        if (TryPushOff(leftHand) || TryPushOff(rightHand)) bodyMove = Vector3.zero;
        bodyMove = StickToWall(bodyMove, deltaTime);

        bodyMove += Glide(bodyMove, deltaTime);
        bodyMove += Swamp(deltaTime);
        // 被別的系統定住(天敵關:天敵停下要啄 = 嚇呆了):手的拉動、滑翔、跳躍都不算;重力、沼澤下沉照常
        if (MoveBlockedBy != null)
        {
            bodyMove = Vector3.zero;
            airVelocity = Vector3.zero;
        }
        // 被定住時不往下掉(貼在牆上被啄,膨脹手勢會把手推離牆面;定住結束後沒抓著才照常掉)
        bool hangWhileBlocked = MoveBlockedBy != null && !characterController.isGrounded;

        UpdateWallHold();
        if (IsClimbing) climbGraceLeft = controllersLikeHands ? controllerReleaseGrace : 0f;
        else climbGraceLeft = controllersLikeHands && !airborne && !characterController.isGrounded ? climbGraceLeft - deltaTime : 0f;
        bool intentHold = UpdateClimbIntent();
        bool supported = IsClimbing || wallHold || climbGraceLeft > 0f || intentHold;
        if (wasSupported && !supported && !characterController.isGrounded)
            Debug.Log($"[Loco] 從牆上放開,會往下掉:{(climbIntentEndReason.Length > 0 ? climbIntentEndReason : lastClimbRelease)}(左手 追蹤={leftHand.tracked} 抓牆={leftHand.onClimbable},右手 追蹤={rightHand.tracked} 抓牆={rightHand.onClimbable})");
        wasSupported = supported;

        if (supported)
        {
            verticalVelocity = 0f;
            airborne = false;               // 跳到一半抓住石頭側面 → 停住,改成攀爬
            airVelocity = Vector3.zero;
        }
        else if (airborne)
        {
            bodyMove = airVelocity * deltaTime;   // 空中:照起跳速度飛,手抓地面不算
            verticalVelocity += gravity * deltaTime;
            if (characterController.isGrounded && verticalVelocity < 0f && Time.time > lastJumpTime + 0.1f)
            {
                airborne = false;
                airVelocity = Vector3.zero;
            }
        }
        else if (characterController.isGrounded)
            verticalVelocity = -1f;
        else
            verticalVelocity += gravity * deltaTime;
        if (hangWhileBlocked)
        {
            verticalVelocity = 0f;
            airborne = false;
        }

        if (IsBouncing)
        {
            // 彈回來的時候:手的拉動、跳躍的水平速度都先不算,照彈的方向退回去
            float step = Mathf.Min(bounceRemaining, bounceSpeed * deltaTime);
            bounceRemaining -= step;
            if (bounceRemaining <= 0f) bounceEndTime = Time.time;
            bodyMove = bounceDirection * step;
            airVelocity = Vector3.zero;
        }

        if (MoveBlockedBy == null) bodyMove += Slide(deltaTime);
        else bodyMove = Vector3.zero;   // 被定住:反彈、下滑也不算

        if (MoveBlockedBy == null) TryJump();

        characterController.Move(bodyMove + Vector3.up * (verticalVelocity * deltaTime));
    }

    // 掛在牆上(舌頭拉到 Climbable 牆面放開時,TonguePull 呼叫 TryHoldOnNearbyWall):
    // 不受重力、停在原地,等手碰到牆接成一般的爬牆。手抓住牆、手貼地站在地上、重設動作 → 結束。
    // wallHoldMaxSeconds > 0:超過這麼久手還沒碰到牆就放開(會往下掉)。
    [Header("用手爬牆:手往牆面快速推 → 反作用力把身體推離牆面(之後受重力往下掉)")]
    [Tooltip("打勾 = 用手爬牆時,手往牆面方向快速推就放開牆、身體往反方向彈開。拿手把時不影響")]
    [SerializeField] private bool pushOffWithHands = true;
    [Tooltip("手往牆面的速度超過這個值(真實公尺/秒)才算用力推(要比 Hand Climb Max Speed 小,否則那一幀會被當成追蹤跳動)")]
    [SerializeField] private float pushOffHandSpeed = 1.2f;
    [Tooltip("手的移動方向和「垂直牆面往內」的夾角小於這個值(度)才算往牆推;沿著牆滑不算")]
    [SerializeField] private float pushOffMaxAngle = 50f;
    [Tooltip("彈開的速度 = 手推的速度 × 這個倍數(真實公尺/秒)")]
    [SerializeField] private float pushOffGain = 1f;
    [Tooltip("彈開的速度上限(真實公尺/秒)")]
    [SerializeField] private float pushOffMaxSpeed = 2f;
    [Tooltip("彈開後這麼久(秒)內手碰到牆不會又抓住")]
    [SerializeField] private float pushOffNoGrabSeconds = 0.4f;
    [Tooltip("手要先抓著牆這麼久(秒)之後,往牆推才算數。伸手去摸牆那一下手本來就是快速往牆移動,不能當成推牆")]
    [SerializeField] private float pushOffMinHoldSeconds = 0.3f;
    [Tooltip("手要連續往牆推這麼遠(真實公尺)才算;追蹤跳一下(一兩幀)不會觸發")]
    [SerializeField] private float pushOffMinDistance = 0.06f;
    [Tooltip("打勾 = 正面看著近處的 Climbable 牆面時,往牆推不會彈開(面對牆不會把自己推下去);往下俯瞰、轉頭看別處時照常可以彈開")]
    [SerializeField] private bool pushOffBlockWhenFacingWall = true;
    [Tooltip("視線範圍:以頭的正前方為中心往外張開幾度(錐形的半角)")]
    [SerializeField] private float pushOffGazeConeAngle = 35f;
    [Tooltip("視線範圍:多遠以內(真實公尺)的牆才算")]
    [SerializeField] private float pushOffGazeDistance = 1.2f;
    [Tooltip("視線和牆面的垂直方向相差這麼多度以內才算「正面看著牆」;往下俯瞰時視線貼著牆面往下,角度很斜,不算")]
    [SerializeField] private float pushOffGazeFacingAngle = 60f;
    private bool wasSupported;          // 上一幀有抓著牆或掛在牆上(印「從牆上放開」用)
    private string lastClimbRelease = "";
    private float noClimbUntil = -10f;

    [Header("舌頭拉到牆面:掛在牆上等手接手")]
    [Tooltip("掛在牆上最多幾秒,手還沒碰到牆就放開(往下掉)。0 = 一直掛著,直到手碰到牆")]
    [SerializeField] private float wallHoldMaxSeconds = 0f;
    [Tooltip("手抓著牆超過這麼久(秒)才算接手成功、結束掛在牆上;只碰一下就滑開不會掉")]
    [SerializeField] private float wallHoldHandoverSeconds = 0.3f;
    private bool wallHold;
    private float wallHoldStart;
    public bool IsWallHolding => wallHold;

    /// 身體(碰撞膠囊)附近 extraReal(真實公尺)內有 Climbable 表面 → 掛在牆上,回傳 true。
    public bool TryHoldOnNearbyWall(float extraReal)
    {
        if (characterController == null) return false;
        float s = SizeScale;
        Vector3 scale = transform.lossyScale;
        float radius = characterController.radius * Mathf.Max(scale.x, scale.z) + extraReal * s;
        float half = Mathf.Max(0f, characterController.height * scale.y * 0.5f - characterController.radius * Mathf.Max(scale.x, scale.z));
        Vector3 center = transform.TransformPoint(characterController.center);
        int count = Physics.OverlapCapsuleNonAlloc(center + Vector3.up * half, center - Vector3.up * half, radius, overlapResults, surfaceMask, QueryTriggerInteraction.Ignore);
        for (int i = 0; i < count; i++)
        {
            Collider c = overlapResults[i];
            if (c == null || c.transform.IsChildOf(transform) || !c.CompareTag(ClimbableTag) || IsNeverClimbable(c)) continue;
            if (SlipperySlope.Instance != null && SlipperySlope.Instance.IsSlippery(c, center)) continue;
            return HoldOnWall(c);
        }
        return false;
    }

    // 用手爬牆:這隻手抓著牆、往牆面快速推 → 放開牆,身體往推的反方向彈開(airborne,之後受重力往下掉)
    private bool TryPushOff(Hand hand)
    {
        if (!handMode || !pushOffWithHands || !hand.onClimbable || !hand.tracked || trackingSpace == null) { hand.pushAccum = 0f; return false; }
        // 被定住或正在做膨脹手勢:張開手臂往旁邊甩不算推牆(2026-12-22 紀錄:天敵要啄時張開雙手,被當成往牆推彈開兩次)
        if (MoveBlockedBy != null || PushOffSuppressedBy != null) { hand.pushAccum = 0f; return false; }
        if (Time.time - hand.climbSince < pushOffMinHoldSeconds) { hand.pushAccum = 0f; return false; }   // 剛摸到牆:伸手的速度不算推
        float speed = hand.localVelocity.magnitude;   // 真實公尺/秒
        if (speed < pushOffHandSpeed) { hand.pushAccum = 0f; return false; }
        Vector3 dir = trackingSpace.TransformDirection(hand.localVelocity / speed).normalized;   // 世界方向
        float s = SizeScale;
        int count = Physics.RaycastNonAlloc(hand.position - dir * (0.15f * s), dir, rayResults, 0.35f * s, surfaceMask, QueryTriggerInteraction.Ignore);
        float nearest = float.MaxValue;
        Vector3 normal = Vector3.zero;
        string wall = null;
        for (int i = 0; i < count; i++)
        {
            Collider c = rayResults[i].collider;
            if (c == null || c.transform.IsChildOf(transform) || !c.CompareTag(ClimbableTag) || rayResults[i].distance >= nearest) continue;
            // 牆面要朝向玩家(頭):手往外拉時射線從牆裡面打出去,會打到模型內側的面,不能算
            if (cameraTransform != null && Vector3.Dot(rayResults[i].normal, cameraTransform.position - rayResults[i].point) <= 0f) continue;
            nearest = rayResults[i].distance;
            normal = rayResults[i].normal;
            wall = c.name;
        }
        if (wall == null || Vector3.Angle(dir, -normal) > pushOffMaxAngle) { hand.pushAccum = 0f; return false; }
        // 要連續往牆推一段距離才算(追蹤跳一下不算)
        hand.pushAccum += speed * Time.deltaTime;
        if (hand.pushAccum < pushOffMinDistance) return false;
        hand.pushAccum = 0f;
        // 正面看著近處的牆:不彈開
        if (pushOffBlockWhenFacingWall && FacingClimbableWall(out string seen))
        {
            Debug.Log($"[Loco] {hand.name} 往牆推 {speed:F2} m/s,但正面看著牆 {seen},不彈開");
            return false;
        }
        if (pushOffBlockWhenFacingWall) Debug.Log($"[Loco] {hand.name} 往牆推:視線 {pushOffGazeDistance:F2} m、{pushOffGazeConeAngle:F0}° 內沒有牆,彈開");

        Vector3 away = -dir;
        float pushSpeed = Mathf.Min(speed * pushOffGain, pushOffMaxSpeed) * s;
        airVelocity = new Vector3(away.x, 0f, away.z) * pushSpeed;
        verticalVelocity = Mathf.Min(0f, away.y * pushSpeed);   // 手往下推不會把身體往上彈;手往上推會讓身體往下
        airborne = true;
        lastJumpTime = Time.time;
        wallHold = false;
        noClimbUntil = Time.time + pushOffNoGrabSeconds;
        foreach (var h in new[] { leftHand, rightHand }) { h.onClimbable = false; h.isGrabbing = false; h.dragStarted = false; h.dragAccum = 0f; }
        climbVelocity = Vector3.zero;
        ResetGlide();
        Buzz(hand, 0.08f, 0.8f);
        lastClimbRelease = $"{hand.name} 往牆推 {speed:F2} m/s,彈開";
        Debug.Log($"[Loco] {hand.name} 往牆推 {speed:F2} m/s(夾角 {Vector3.Angle(dir, -normal):F0}°)→ 彈開 {pushSpeed / s:F2} m/s(真實)");
        return true;
    }

    /// 掛在牆上(不受重力),等手碰到牆接成爬牆。TonguePull 到達 Climbable 抓點時直接呼叫
    public bool HoldOnWall(Collider wall)
    {
        wallHold = true;
        wallHoldStart = Time.time;
        verticalVelocity = 0f;
        airborne = false;
        airVelocity = Vector3.zero;
        ResetGlide();
        Debug.Log($"[Loco] 掛在牆上等手接手:{(wall != null ? (wall.transform.parent != null ? wall.transform.parent.name + "/" : "") + wall.name : "-")}");
        return true;
    }

    // 頭的正前方錐形範圍(半角 pushOffGazeConeAngle、距離 pushOffGazeDistance)內,有沒有正面看著的可抓牆面(Climbable 或實驗室範圍裡的牆)
    private bool FacingClimbableWall(out string what)
    {
        what = null;
        if (cameraTransform == null) return false;
        float s = SizeScale;
        Vector3 origin = cameraTransform.position;
        Vector3 f = cameraTransform.forward;
        Vector3 up = cameraTransform.up, right = cameraTransform.right;
        float dist = pushOffGazeDistance * s;
        for (int ring = 0; ring <= 2; ring++)   // 正中央 1 條 + 半角一半 8 條 + 半角 8 條
        {
            int n = ring == 0 ? 1 : 8;
            float angle = pushOffGazeConeAngle * ring * 0.5f;
            for (int i = 0; i < n; i++)
            {
                float phi = i * Mathf.PI * 2f / n;
                Vector3 tilt = right * Mathf.Cos(phi) + up * Mathf.Sin(phi);
                Vector3 d = ring == 0 ? f : Quaternion.AngleAxis(angle, Vector3.Cross(f, tilt)) * f;
                int count = Physics.RaycastNonAlloc(origin, d, rayResults, dist, surfaceMask, QueryTriggerInteraction.Ignore);
                float nearest = float.MaxValue;
                RaycastHit best = default;
                bool found = false;
                for (int k = 0; k < count; k++)
                {
                    Collider c = rayResults[k].collider;
                    if (c == null || c.transform.IsChildOf(transform) || rayResults[k].distance >= nearest) continue;
                    nearest = rayResults[k].distance;
                    best = rayResults[k];
                    found = true;
                }
                if (!found || !IsClimbableSurface(best.collider, best.point, best.normal)) continue;
                if (Vector3.Angle(d, -best.normal) > pushOffGazeFacingAngle) continue;   // 斜斜貼著牆看(往下俯瞰)不算
                what = (best.collider.transform.parent != null ? best.collider.transform.parent.name + "/" : "") + best.collider.name;
                return true;
            }
        }
        return false;
    }

    private void UpdateWallHold()
    {
        if (!wallHold) return;
        string end = null;
        bool handedOver = (leftHand.onClimbable && Time.time - leftHand.climbSince >= wallHoldHandoverSeconds)
                       || (rightHand.onClimbable && Time.time - rightHand.climbSince >= wallHoldHandoverSeconds);
        if (handedOver) end = "手抓住牆,接成爬牆";
        else if (characterController.isGrounded && ((leftHand.isGrabbing && !leftHand.onClimbable) || (rightHand.isGrabbing && !rightHand.onClimbable))) end = "站在地上";
        else if (wallHoldMaxSeconds > 0f && Time.time - wallHoldStart >= wallHoldMaxSeconds) end = $"{wallHoldMaxSeconds:F1} 秒手沒碰到牆,放開";
        if (end == null) return;
        wallHold = false;
        lastClimbRelease = "結束掛在牆上:" + end;
        Debug.Log($"[Loco] 結束掛在牆上:{end}");
    }

    // 用手爬牆:身體速度做指數平滑,停著時的小跳動不動身體。不是爬牆、拿手把時直接回傳原本的移動
    [Header("爬牆貼緊:抓著牆時身體貼住牆面,手往牆裡/往外的移動不會把身體推出去拉回來")]
    [Tooltip("打勾 = 抓著牆時去掉身體往牆裡/往外的移動,只沿著牆面爬,並把身體慢慢貼到牆上")]
    [SerializeField] private bool climbStickToWall = true;
    [Tooltip("打勾 = 用手爬牆時,手往上伸不會把身體往下拉(像棘輪,只會往上爬;要下去就放手)。左右照舊")]
    [SerializeField] private bool climbReachUpNoPull = true;
    [Tooltip("從身體往外找牆面的距離(真實公尺,從身體表面算)。只有勾選 Climb Stick Pull 時才用")]
    [SerializeField] private float climbStickSearch = 0.6f;
    [Tooltip("打勾 = 舊行為:往外找 Climb Stick Search 內的牆,把身體自動拉過去貼著。" +
             "不勾 = 不自動拉;只有身體已經碰著牆(Climb Stick Touch 內)時,才去掉往牆裡/往外的移動。" +
             "2026-12-21 實測:手碰到家具時身體離牆 0.4~0.6 m 也被拉過去,爬起來一頓一頓的,改成不勾")]
    [SerializeField] private bool climbStickPull = false;
    [Tooltip("不自動拉時:身體表面離牆這麼近(真實公尺)才算貼著牆")]
    [SerializeField] private float climbStickTouch = 0.05f;
    [Tooltip("2026-12-22:打勾 = 身體一旦貼到牆,這次爬牆期間被手的動作帶離牆(橫著爬最常發生)也會拉回來貼著,不會浮在牆外。" +
             "只拉回已經貼過的牆,手碰到遠處家具不會把身體拉過去")]
    [SerializeField] private bool climbStickKeep = true;
    [Tooltip("貼過牆之後,離牆多遠(真實公尺,從身體表面算)以內還會拉回來")]
    [SerializeField] private float climbStickKeepSearch = 0.3f;
    private bool stickLatched;
    [Tooltip("往牆面貼過去的速度(真實公尺/秒)")]
    [SerializeField] private float climbStickSpeed = 0.6f;
    [Tooltip("貼好之後身體表面離牆多遠(真實公尺)")]
    [SerializeField] private float climbStickGap = 0.01f;
    [Tooltip("打勾 = 抓著牆往上爬、頭頂被往外凸的東西擋住時,身體往牆外滑出來繞過去(不再貼牆卡在凸出物下面)")]
    [SerializeField] private bool climbSlideOutUnderOverhang = true;
    [Tooltip("頭頂往上多找多遠的凸出物(真實公尺)")]
    [SerializeField] private float climbOverhangProbe = 0.1f;
    [Tooltip("偵測到凸出物後,沒有再往上爬這麼多秒就恢復貼牆")]
    [SerializeField] private float climbOverhangHoldSeconds = 1f;
    private float overhangLatchUntil, overhangClearY;
    private string loggedStick;

    // 身體膠囊往上掃:碰到朝下的面(凸出物下緣)= 頭頂被擋住
    private bool OverhangAbove(Vector3 center, float radius, float distance, out RaycastHit hit)
    {
        hit = default;
        float half = Mathf.Max(0f, characterController.height * transform.lossyScale.y * 0.5f - radius);
        Vector3 p1 = center + Vector3.up * half, p2 = center - Vector3.up * half;
        var hits = Physics.CapsuleCastAll(p1, p2, radius * 0.95f, Vector3.up, distance, surfaceMask, QueryTriggerInteraction.Ignore);
        bool found = false;
        foreach (var h in hits)
        {
            if (h.collider == null || h.collider.transform.IsChildOf(transform)) continue;
            if (h.distance <= 0f && h.point == Vector3.zero) continue;   // 一開始就重疊(貼著的牆):不算
            if (h.normal.y > -0.1f) continue;   // 不是朝下的面
            if (!found || h.distance < hit.distance) { hit = h; found = true; }
        }
        return found;
    }

    // 抓著牆:找身體旁邊最近的可抓牆面(朝抓著的手的方向優先),去掉往牆裡/往外的移動,再往牆貼近
    private Vector3 StickToWall(Vector3 bodyMove, float deltaTime)
    {
        if (!climbStickToWall || !IsClimbing || IsBouncing || characterController == null)
        {
            stickLatched = false;
            if (loggedStick != null) { loggedStick = null; if (logGrabEvents) Debug.Log("[Loco] 爬牆貼緊:結束"); }
            return bodyMove;
        }
        float s = SizeScale;
        Vector3 scale = transform.lossyScale;
        float radius = characterController.radius * Mathf.Max(scale.x, scale.z);
        Vector3 center = transform.TransformPoint(characterController.center);
        bool keep = climbStickKeep && stickLatched;
        float maxDist = radius + (climbStickPull ? climbStickSearch : keep ? Mathf.Max(climbStickTouch, climbStickKeepSearch) : climbStickTouch) * s;
        bool found = false;
        RaycastHit best = default;
        foreach (var h in new[] { leftHand, rightHand })
        {
            if (!h.onClimbable) continue;
            Vector3 toHand = h.position - center;
            if (toHand.sqrMagnitude < 1e-8f) continue;
            // 往手的方向、手的水平方向各打一條
            foreach (Vector3 dir in new[] { toHand.normalized, Vector3.ProjectOnPlane(toHand, Vector3.up).normalized })
            {
                if (dir.sqrMagnitude < 0.5f) continue;
                int count = Physics.RaycastNonAlloc(center, dir, rayResults, maxDist, surfaceMask, QueryTriggerInteraction.Ignore);
                for (int i = 0; i < count; i++)
                {
                    RaycastHit hit = rayResults[i];
                    if (hit.collider == null || hit.collider.transform.IsChildOf(transform)) continue;
                    // 只貼直立的面。手往斜上方伸時射線會打到窗台底面(法線朝正下方),拿它當牆會把往上的移動整個去掉:
                    // 2026-12-16 實測,在南窗下 16.73 怎麼拉都上不去,卡了 10 秒
                    if (Mathf.Abs(hit.normal.y) > 0.7f) continue;
                    if (!IsClimbableSurface(hit.collider, hit.point, hit.normal)) continue;
                    if (!found || hit.distance < best.distance) { best = hit; found = true; }
                }
            }
        }
        if (!found)
        {
            stickLatched = false;
            if (loggedStick != null) { loggedStick = null; if (logGrabEvents) Debug.Log("[Loco] 爬牆貼緊:身體旁邊找不到牆面"); }
            return bodyMove;
        }
        Vector3 n = best.normal;
        bodyMove -= n * Vector3.Dot(bodyMove, n);   // 不往牆裡/往外動
        // 往上爬時頭頂被往外凸的東西(窗台下緣等)擋住:不往牆貼,改往牆外滑出來繞過去。
        // 不然貼牆一直把身體拉回凸出物正下方,往上的移動全被擋掉(南窗下 16.87 的窗台凸出約 5 公分,卡在 16.71)
        // 凸出物下緣常是斜的:往外滑一點就暫時掃不到,所以偵測到一次就記住,直到腳高過凸出物(或一段時間沒再往上爬)才恢復貼牆
        bool blockedNow = false;
        if (climbSlideOutUnderOverhang && bodyMove.y > 0f && OverhangAbove(center, radius, bodyMove.y + climbOverhangProbe * s, out RaycastHit over))
        {
            blockedNow = true;
            if (Time.time >= overhangLatchUntil && logGrabEvents)
                Debug.Log($"[Loco] 爬牆:頭頂被 {over.collider.name} 擋住(高 {over.point.y:F2}),往牆外滑出來繞過去");
            overhangClearY = Mathf.Max(Time.time < overhangLatchUntil ? overhangClearY : float.MinValue, over.point.y);
            overhangLatchUntil = Time.time + climbOverhangHoldSeconds;
        }
        if (climbSlideOutUnderOverhang && Time.time < overhangLatchUntil)
        {
            if (transform.position.y >= overhangClearY) overhangLatchUntil = 0f;   // 腳已經高過凸出物:恢復貼牆(貼到凸出物上面)
            else
            {
                Vector3 outDir = Vector3.ProjectOnPlane(n, Vector3.up);
                // 真的被擋住的那幾幀才往外推(推夠繞過去就好,不然離牆太遠手會放開);其他幀只是不往牆貼
                if (blockedNow && outDir.sqrMagnitude > 1e-6f)
                    bodyMove += outDir.normalized * Mathf.Max(bodyMove.y, climbStickSpeed * s * deltaTime);
                if (bodyMove.y > 0f) overhangLatchUntil = Time.time + climbOverhangHoldSeconds;
                return bodyMove;   // 不往牆貼
            }
        }
        float gap = best.distance - radius - climbStickGap * s;
        if ((climbStickPull || keep) && gap > 0f) bodyMove -= n * Mathf.Min(gap, climbStickSpeed * s * deltaTime);
        if (climbStickKeep && !stickLatched)
        {
            stickLatched = true;
            if (logGrabEvents) Debug.Log($"[Loco] 爬牆貼緊:貼上 {best.collider.name},這次爬牆離牆 {climbStickKeepSearch:F2} m 內會拉回來");
        }
        if (loggedStick != best.collider.name)
        {
            loggedStick = best.collider.name;
            if (logGrabEvents) Debug.Log($"[Loco] 爬牆貼緊:{best.collider.name},身體離牆 {(best.distance - radius) / s:F2} m(真實)");
        }
        return bodyMove;
    }

    private Vector3 climbVelocity;
    private Vector3 SmoothClimb(Vector3 move, float deltaTime)
    {
        if (!(handMode || controllersLikeHands) || !IsClimbing || (handClimbSmoothing <= 0f && handClimbStillSpeed <= 0f))
        {
            climbVelocity = Vector3.zero;
            return move;
        }
        float k = handClimbSmoothing <= 0f ? 1f : 1f - Mathf.Exp(-deltaTime / handClimbSmoothing);
        climbVelocity = Vector3.Lerp(climbVelocity, move / deltaTime, k);
        if (climbVelocity.magnitude < handClimbStillSpeed * SizeScale) return Vector3.zero;
        return climbVelocity * deltaTime;
    }

    // 用手時:放開地面後照放手前的速度再滑一小段,速度在 Glide Seconds 內線性減到 0
    private Vector3 Glide(Vector3 handMove, float deltaTime)
    {
        if (!(handMode || controllersLikeHands) || glideSeconds <= 0f || airborne || IsClimbing || InSwamp || IsSliding) { ResetGlide(); return Vector3.zero; }
        bool groundGrab = (leftHand.isGrabbing && !leftHand.onClimbable) || (rightHand.isGrabbing && !rightHand.onClimbable);
        if (groundGrab)
        {
            Vector3 v = handMove / deltaTime;
            v.y = 0f;
            float k = glideVelocitySmoothing <= 0f ? 1f : 1f - Mathf.Exp(-deltaTime / glideVelocitySmoothing);
            glideVelocity = Vector3.Lerp(glideVelocity, v, k);
            gliding = false;
            return Vector3.zero;
        }
        if (!gliding)
        {
            gliding = true;
            glideStartSpeed = Mathf.Min(glideVelocity.magnitude, maxGlideSpeed * SizeScale);
            glideSpeed = glideStartSpeed;
            glideDirection = glideVelocity.sqrMagnitude > 1e-10f ? glideVelocity.normalized : Vector3.zero;
            glideVelocity = Vector3.zero;
        }
        if (glideSpeed <= 0f) return Vector3.zero;
        glideSpeed = Mathf.MoveTowards(glideSpeed, 0f, glideStartSpeed / glideSeconds * deltaTime);
        return glideDirection * (glideSpeed * deltaTime);
    }

    private void ResetGlide()
    {
        glideVelocity = Vector3.zero;
        glideSpeed = glideStartSpeed = 0f;
        gliding = false;
    }

    // 重來 / 傳送之後:清掉跳躍、下滑、反彈和手的狀態
    public void ResetMotion()
    {
        ResetGlide();
        verticalVelocity = 0f;
        airborne = false;
        airVelocity = Vector3.zero;
        wallHold = false;
        wasSupported = false;
        climbGraceLeft = 0f;
        slideSpeed = 0f;
        IsSliding = false;
        bounceRemaining = 0f;
        swampDepth = 0f;
        swampWave = 0f;
        InSwamp = false;
        ApplySwampDepth();
        ResetHand(leftHand);
        ResetHand(rightHand);
    }

    // 腳底正下方是沼澤標記的物件 → 在沼澤裡(跳起來往上的時候不算)
    private bool DetectSwamp()
    {
        var swamp = SwampZone.Instance;
        if (swamp == null || characterController == null) return false;
        if (airborne && verticalVelocity > 0f) return false;
        float s = SizeScale;
        Vector3 origin = transform.TransformPoint(characterController.center);
        float reach = characterController.center.y + 2f * characterController.skinWidth + 0.04f * s;
        int count = Physics.RaycastNonAlloc(origin, Vector3.down, rayResults, reach, surfaceMask, QueryTriggerInteraction.Ignore);
        float nearest = float.MaxValue;
        bool isSwamp = false;
        for (int i = 0; i < count; i++)
        {
            var hit = rayResults[i];
            if (hit.collider.transform.IsChildOf(transform) || hit.distance >= nearest) continue;
            nearest = hit.distance;
            isSwamp = swamp.IsSwamp(hit.collider);
        }
        return isSwamp;
    }

    // 沼澤:不揮手就往下沉,快速揮手 → 浮上來、往看的方向前進。回傳這一幀身體的水平移動
    private Vector3 Swamp(float deltaTime)
    {
        var swamp = SwampZone.Instance;
        if (swamp == null)
        {
            if (swampDepth > 0f) { swampDepth = 0f; ApplySwampDepth(); }
            return Vector3.zero;
        }

        Vector3 move = Vector3.zero;
        if (InSwamp && !IsClimbing)
        {
            // 揮手力道:兩手速度(真實公尺/秒)的平均
            float handSpeed = (leftHand.localVelocity.magnitude + rightHand.localVelocity.magnitude) * 0.5f;
            float target = Mathf.Max(swamp.WaveStrength(handSpeed), DebugInput.SwampWave ? 1f : 0f);   // 沒頭盔:按住 K = 揮手
            swampWave = Mathf.MoveTowards(swampWave, target, deltaTime / Mathf.Max(0.01f, swamp.waveSmoothing));

            swampDepth += (swamp.sinkSpeed - swampWave * swamp.riseSpeed) * deltaTime;
            Vector3 forward = Vector3.ProjectOnPlane(cameraTransform.forward, Vector3.up).normalized;
            move = forward * (swampWave * swamp.forwardSpeed * SizeScale * deltaTime);
        }
        else
        {
            swampWave = 0f;
            swampDepth -= swamp.recoverSpeed * deltaTime;   // 爬出沼澤:慢慢浮回正常高度
        }
        swampDepth = Mathf.Clamp(swampDepth, 0f, swamp.maxSinkDepth);   // 沉到最底就停住
        ApplySwampDepth();
        return move;
    }

    // 下沉 = 把 OVRCameraRig 往下移(碰撞身體不動,還是站在泥巴表面)
    private void ApplySwampDepth()
    {
        if (trackingSpace == null) return;
        Transform rig = trackingSpace.parent;
        if (rig == null || rig.parent != transform) return;
        float y = -swampDepth * SizeScale;
        Vector3 lp = rig.localPosition;
        if (!Mathf.Approximately(lp.y, y)) rig.localPosition = new Vector3(lp.x, y, lp.z);
    }

    // CharacterController.Move 撞到東西時呼叫。撞到 BounceSurface 的側面 → 往回彈一小段
    private void OnControllerColliderHit(ControllerColliderHit hit)
    {
        if (!bounceOffSurfaces || IsBouncing || Time.time < bounceEndTime + bounceCooldown) return;
        var surface = hit.collider.GetComponent<BounceSurface>();
        if (surface == null) return;
        Vector3 n = hit.normal;
        if (Mathf.Abs(n.y) > 0.7f) return;   // 站在葉子上面、頭頂碰到:不彈

        Vector3 away = new Vector3(n.x, 0f, n.z);
        Vector3 moved = new Vector3(hit.moveDirection.x, 0f, hit.moveDirection.z);
        // 雙面薄片的法線可能朝錯邊:法線跟前進方向同向時,改成往來的方向退回去
        if (moved.sqrMagnitude > 1e-6f && Vector3.Dot(away, moved) > 0f) away = -moved;
        if (away.sqrMagnitude < 1e-6f) return;
        away.Normalize();

        float dist = bounceDistance * SizeScale * Mathf.Max(0f, surface.strength);
        bounceDirection = away;
        bounceRemaining = dist;
        bounceSpeed = dist / Mathf.Max(0.01f, bounceDuration);
        if (logGrabEvents) Debug.Log($"[Loco] 撞到 {hit.collider.transform.parent?.name}/{hit.collider.name},彈回 {dist / Mathf.Max(0.0001f, SizeScale):F2} m(真實)");
        if (leftHand != null && rightHand != null) { Buzz(leftHand, 0.08f, 0.5f); Buzz(rightHand, 0.08f, 0.5f); }
    }

    // 腳下是會滑的坑壁 → 沿著坡往下滑,越滑越快;離開坑壁(或抓住石頭)就停。
    // 不看 isGrounded:接近 Slope Limit 的陡坡上 CharacterController 常常判定沒著地,人會卡在坡上
    private Vector3 Slide(float deltaTime)
    {
        var slope = SlipperySlope.Instance;
        bool sliding = false;
        Vector3 downhill = Vector3.zero;
        float sin = 0f;
        if (slope != null && !IsClimbing)
        {
            float s = SizeScale;
            Vector3 origin = transform.position + Vector3.up * (0.1f * s);
            // 斜坡上膠囊是側邊碰到坡面,正下方的坡面會比腳底低大約一個半徑,所以往下多找一點
            float reach = 0.1f * s + 1.5f * characterController.radius + 2f * characterController.skinWidth;
            bool landing = !airborne || (verticalVelocity < 0f && Time.time > lastJumpTime + 0.1f);   // 跳起來往上的時候不算
            if (landing
                && Physics.Raycast(origin, Vector3.down, out RaycastHit hit, reach, surfaceMask, QueryTriggerInteraction.Ignore)
                && !hit.collider.transform.IsChildOf(transform)
                && slope.IsSlippery(hit.collider, transform.position))
            {
                downhill = Vector3.ProjectOnPlane(Vector3.down, hit.normal);
                sin = downhill.magnitude;                       // = sin(坡度)
                if (sin > 0.05f) { downhill /= sin; sliding = true; }
            }
        }
        if (!sliding) { slideSpeed = 0f; IsSliding = false; return Vector3.zero; }
        if (!IsSliding && logGrabEvents) Debug.Log("[Loco] 踩到濕滑的坑壁,往下滑");
        IsSliding = true;
        airborne = false;               // 跳歪落在坑壁上 → 改成往下滑
        airVelocity = Vector3.zero;
        verticalVelocity = -1f;
        slideSpeed = Mathf.Min(slope.maxSlideSpeed, slideSpeed + slope.slideAccel * sin * deltaTime);
        return downhill * (slideSpeed * deltaTime);
    }

    // 兩手剛碰過地面、一起快速往下推 → 起跳。鍵盤測試:DebugInput 的 J 鍵 = 最用力的一跳
    private void TryJump()
    {
        if (!enableJump || airborne || IsClimbing || Time.time < lastJumpTime + jumpCooldown) return;
        if (!characterController.isGrounded) return;

        float push;
        if (UseSimulatedHands) push = DebugInput.JumpDown ? jumpFullPushSpeed : 0f;
        else
        {
            bool bothOnGround = Time.time - leftHand.lastGroundTime < jumpGroundMemory
                             && Time.time - rightHand.lastGroundTime < jumpGroundMemory;
            if (!bothOnGround) return;
            if (jumpBySlidingBack)
            {
                // 兩手都要抓著地面(掌心朝下),同時往視線後方滑;取比較慢的那隻手
                if (!leftHand.isGrabbing || !rightHand.isGrabbing || leftHand.onClimbable || rightHand.onClimbable) return;
                Vector3 back = -Vector3.ProjectOnPlane(trackingSpace.InverseTransformDirection(cameraTransform.forward), Vector3.up).normalized;
                push = Mathf.Min(Vector3.Dot(leftHand.localVelocity, back), Vector3.Dot(rightHand.localVelocity, back));
            }
            else push = Mathf.Min(-leftHand.localVelocity.y, -rightHand.localVelocity.y);   // 比較慢的那隻手
        }
        float minPush = jumpBySlidingBack && !UseSimulatedHands ? jumpSlideSpeed : jumpPushSpeed;
        float fullPush = jumpBySlidingBack && !UseSimulatedHands ? jumpFullSlideSpeed : jumpFullPushSpeed;
        if (push < minPush) return;

        float t = Mathf.InverseLerp(minPush, fullPush, push);
        Vector3 forward = Vector3.ProjectOnPlane(cameraTransform.forward, Vector3.up).normalized;
        airVelocity = forward * Mathf.Lerp(jumpForwardSpeed.x, jumpForwardSpeed.y, t);
        verticalVelocity = Mathf.Lerp(jumpUpSpeed.x, jumpUpSpeed.y, t);
        airborne = true;
        lastJumpTime = Time.time;
        if (logGrabEvents) Debug.Log($"跳!{(jumpBySlidingBack ? "兩手往後滑" : "手往下推")} {push:F2} m/s → 往前 {airVelocity.magnitude:F2}、往上 {verticalVelocity:F2} m/s");
        Jumped?.Invoke();
    }

    private void UpdateGrab(Hand hand, bool gripHeld)
    {
        // 用手、這隻手追蹤不到:抓著牆的話維持一小段時間(不突然掉下去),其他情況放開
        if (handMode && !hand.tracked)
        {
            if (hand.onClimbable && Time.time - hand.lostSince < lostTrackingHoldSeconds) return;
            if (logGrabEvents && hand.isGrabbing) Debug.Log($"{hand.name} 追蹤不到,放開");
            if (hand.onClimbable) lastClimbRelease = $"{hand.name} 追蹤不到超過 {lostTrackingHoldSeconds:F1} 秒,放開牆";
            hand.isGrabbing = false;
            hand.onClimbable = false;
            return;
        }

        // 範圍內任何物件都可以抓:手在校準地面高度(爬行)時不算,照樣當地面
        bool inZone = ZoneClimbOn && InGrabAnythingZone(hand.position);
        // 已經抓著牆的手:往下拉到校準地面高度也不改成抓地(2026-12-22 實測:南窗外牆一往下拉就變抓地,爬不上去)
        bool anyClimbable = inZone && (hand.onClimbable || !(handMode ? TouchingVirtualGround(hand) : ControllerNearGround(hand)));
        float radius = (hand.isGrabbing ? releaseRadius : grabRadius) * SizeScale;
        FindSurfaces(hand.position, radius, out bool touchingGround, out bool touchingClimbable);
        // 實驗室範圍:掌心離任何牆面(不是地板)zoneGrabRadius 內就吸上去
        if (anyClimbable && !touchingClimbable)
            touchingClimbable = ZoneWallTouch(hand.position, (handMode
                ? (hand.isGrabbing ? zoneReleaseRadius : zoneGrabRadius)
                : (hand.onClimbable ? controllerZoneReleaseRadius : controllerZoneGrabRadius)) * SizeScale);
        // 手指(指尖 + 中段)碰到牆也算抓住
        if (handMode && grabWithFingers && !touchingClimbable && hand.fingerCount > 0)
        {
            float fr = fingerGrabRadius * (hand.isGrabbing && grabRadius > 0f ? releaseRadius / grabRadius : 1f) * SizeScale;
            for (int i = 0; i < hand.fingerCount && !touchingClimbable; i++)
            {
                FindSurfaces(hand.fingerPoints[i], fr, out _, out bool fingerClimb);
                if (!fingerClimb && anyClimbable) fingerClimb = ZoneWallTouch(hand.fingerPoints[i], fr);
                if (fingerClimb) touchingClimbable = true;
            }
        }
        // 剛往牆推、彈開:一小段時間內手碰到牆不抓
        if (Time.time < noClimbUntil) touchingClimbable = false;
        // 2026-12-22:趴在電腦桌上(腳在不吸牆範圍裡、貼著桌面)、手放在校準地面高度 → 碰到鍵盤/螢幕座這些小凸起(自動產生的 Climbable 碰撞)也不抓,
        // 不然一碰就變成爬牆(不受重力),左右移動身體一直浮起來、手也不貼桌面。手舉高去抓牆/窗戶照樣可以
        if (touchingClimbable && (handMode || controllersLikeHands) && TouchingVirtualGround(hand) && FeetOnNoClimbZoneGround())
        {
            touchingClimbable = false;
            if (logGrabEvents && hand.onClimbable) Debug.Log($"[Loco] {hand.name} 在電腦桌(不吸牆範圍)上、手在地面高度:不抓桌上的小凸起,改成趴在桌面");
        }
        // 用手:地面改看校準的虛擬平面,不看模型表面
        if (handMode || controllersLikeHands) touchingGround = TouchingVirtualGround(hand);
        // 拿手把、在這個範圍裡站著時:手放到校準的地面高度也算摸到地。
        // 站在岩石平台邊緣時手下面是空的,只看模型表面會摸不到地、爬不過去(2026-12-16 卡在南窗下的平台約 60 秒)
        else if (inZone && !touchingClimbable && characterController.isGrounded && TouchingVirtualGround(hand)) touchingGround = true;

        // 沼澤裡手抓不住地面(泥巴),只能揮手;旁邊的岩壁(Climbable)還是可以抓著爬出去
        if (InSwamp) touchingGround = false;

        bool touchingGroundAnyPalm = touchingGround;   // 掌心過濾前:跳躍用

        // 掌心沒朝下(手側著、手背朝下)碰到地面不算:不會拖地前進(跳躍不看掌心,用上面的 touchingGroundAnyPalm)
        if (touchingGround && !IsPalmDown(hand, hand.isGrabbing && !hand.onClimbable)) touchingGround = false;

        // 不用 Grip:手碰到牆就抓住、離開就放開(放開的距離用 releaseRadius,比抓住的距離大一點,不會一直閃)
        // 用 Grip:抓住牆後只要 Grip 還按著就不會放手，即使手暫時離開牆面
        // 不用 Grip 時,手穿進牆裡(頭到手的線穿過牆面)也算抓著,手要拉回牆面外才放開
        // 用手時由 Climb Grip With Fist 決定(不受 Climb Without Grip 影響);拿手把時照 Climb Without Grip
        bool noGrip = handMode ? !climbGripWithFist : climbWithoutGrip;
        bool onClimbable = noGrip
            ? touchingClimbable || (hand.onClimbable && HandInsideClimbable(hand))
            : gripHeld && (touchingClimbable || hand.onClimbable);
        bool isGrabbing = onClimbable || touchingGround;

        if (isGrabbing && (!hand.isGrabbing || onClimbable != hand.onClimbable)) Buzz(hand, 0.06f, onClimbable ? 0.8f : 0.4f);
        if (logGrabEvents && (isGrabbing != hand.isGrabbing || onClimbable != hand.onClimbable))
            Debug.Log((isGrabbing ? $"{hand.name} 抓住（{(onClimbable ? "牆面" : "地面")}）" : $"{hand.name} 放開") + $" 縮放={SizeScale:F2}");

        if (onClimbable && !hand.onClimbable) hand.climbSince = Time.time;
        if (!onClimbable && hand.onClimbable) lastClimbRelease = $"{hand.name} 離開牆面(手離牆超過放開距離)";
        hand.isGrabbing = isGrabbing;
        hand.onClimbable = onClimbable;
        if (touchingGroundAnyPalm || touchingClimbable) hand.lastGroundTime = Time.time;   // 跳躍不看掌心朝向
    }

    [Tooltip("除錯:用手在地面上(不是爬牆)時,每隔幾秒記錄兩手手掌最低離校準地面多高、抓地的時間比例。0 = 不記錄")]
    [SerializeField] private float logHandHeightEverySeconds = 5f;
    float hhTimer, hhGrabL, hhGrabR, hhTotal;
    float hhMinL = float.MaxValue, hhMinR = float.MaxValue;
    int hhHoverL, hhHoverR;   // 手掌在地面上方 Grab Margin ~ 15 公分之間(懸空、差一點就抓到)的幀數
    int hhFrames;

    // 2026-12-21 使用者回報:往前爬時手抓不夠深、常常懸空。記下實際手掌高度,調 Ground Grab Margin 用
    void LogHandHeights(float dt)
    {
        if (logHandHeightEverySeconds <= 0f || !handMode || trackingSpace == null || IsClimbing) return;
        float g = GroundHeight;
        float yl = trackingSpace.InverseTransformPoint(leftHand.position).y - g;
        float yr = trackingSpace.InverseTransformPoint(rightHand.position).y - g;
        if (leftHand.tracked) { hhMinL = Mathf.Min(hhMinL, yl); if (yl > groundGrabMargin && yl < 0.15f && !leftHand.isGrabbing) hhHoverL++; }
        if (rightHand.tracked) { hhMinR = Mathf.Min(hhMinR, yr); if (yr > groundGrabMargin && yr < 0.15f && !rightHand.isGrabbing) hhHoverR++; }
        if (leftHand.isGrabbing) hhGrabL += dt;
        if (rightHand.isGrabbing) hhGrabR += dt;
        hhTotal += dt;
        hhFrames++;
        hhTimer += dt;
        if (hhTimer < logHandHeightEverySeconds) return;
        string M(float v) => v == float.MaxValue ? "沒追蹤到" : $"{v * 100f:F0} cm";
        Debug.Log($"[Loco] 手掌高度(離校準地面,{hhTimer:F0} 秒):最低 左 {M(hhMinL)} 右 {M(hhMinR)} | 抓地時間 左 {hhGrabL / hhTotal:P0} 右 {hhGrabR / hhTotal:P0}" +
                  $" | 懸空差一點({groundGrabMargin * 100f:F0}~15 cm) 左 {(float)hhHoverL / hhFrames:P0} 右 {(float)hhHoverR / hhFrames:P0} | 抓住門檻 {groundGrabMargin * 100f:F0} cm、放開 {groundReleaseMargin * 100f:F0} cm");
        hhTimer = hhTotal = hhGrabL = hhGrabR = 0f;
        hhMinL = hhMinR = float.MaxValue;
        hhHoverL = hhHoverR = hhFrames = 0;
    }

    [Header("還在往上爬就不掉(用手)")]
    [Tooltip("2026-12-21 使用者要求:手往下拉時常常超過放開距離、兩手都離開牆就掉下去。\n" +
             "兩手都放開牆後,只要有一隻手還舉著(不在校準地面高度)、而且離牆在 Climb Intent Wall Meters 內,就當作還在往上爬,身體先停在牆上不掉。0 = 關掉")]
    [SerializeField] private float climbIntentHoldSeconds = 2f;
    [Tooltip("手離牆多近(真實公尺)算還在爬")]
    [SerializeField] private float climbIntentWallMeters = 0.8f;
    private float lastClimbTime = -99f;
    private bool climbIntentActive;
    private string climbIntentEndReason = "";

    // 剛放開牆、手還舉著靠近牆 = 玩家在換手往上抓,先不要掉
    private bool UpdateClimbIntent()
    {
        if (IsClimbing) { lastClimbTime = Time.time; climbIntentEndReason = ""; climbIntentActive = false; return false; }
        bool hold = false;
        string why = "";
        if (climbIntentHoldSeconds <= 0f || !handMode) why = "";
        else if (characterController.isGrounded) why = "已經著地";
        else if (airborne) why = "跳躍中";
        else if (Time.time - lastClimbTime > climbIntentHoldSeconds) why = $"兩手離開牆超過 {climbIntentHoldSeconds:F1} 秒";
        else
        {
            hold = HandReachingWall(leftHand) || HandReachingWall(rightHand);
            if (!hold) why = $"兩手都放下了或離牆超過 {climbIntentWallMeters:F2} m";
        }
        if (hold && !climbIntentActive && logGrabEvents) Debug.Log("[Loco] 兩手放開牆,但手還舉著靠近牆 → 當作還在往上爬,先不掉");
        if (!hold && climbIntentActive) climbIntentEndReason = "放開牆後沒有再抓住(" + why + ")";
        climbIntentActive = hold;
        return hold;
    }

    private bool HandReachingWall(Hand hand)
    {
        if (hand == null || !hand.tracked || TouchingVirtualGround(hand)) return false;
        float r = climbIntentWallMeters * SizeScale;
        FindSurfaces(hand.position, r, out _, out bool climb);
        if (climb) return true;
        return ZoneClimbOn && InGrabAnythingZone(hand.position) && ZoneWallTouch(hand.position, r);
    }

    // 用手:手掌在 TrackingSpace 的高度(真實公尺,從真實地板算)低於地面 + 餘裕 = 抓地。
    // 踩在會滑的坑壁上不算(和原本「坑壁抓不住」一樣)
    private bool TouchingVirtualGround(Hand hand)
    {
        if (trackingSpace == null || IsSliding) return false;
        float y = trackingSpace.InverseTransformPoint(hand.position).y;
        float margin = hand.isGrabbing && !hand.onClimbable ? groundReleaseMargin : groundGrabMargin;
        return y <= GroundHeight + margin;
    }

    // 「任何牆面都能抓」的範圍現在有沒有作用(徒手一定有;拿手把看 Zone Climb With Controllers)
    private bool ZoneClimbOn => grabAnythingZones.Length > 0 && (handMode || (zoneClimbWithControllers && !UseSimulatedHands));

    // 拿手把:手放低(接近校準的地面高度)= 在地上爬,不吸牆。已經抓著牆、人懸空時不算,手往下拉到底才不會突然鬆開
    private bool ControllerNearGround(Hand hand)
    {
        if (trackingSpace == null) return false;
        if (hand.onClimbable && !characterController.isGrounded) return false;
        float y = trackingSpace.InverseTransformPoint(hand.position).y;
        return y <= GroundHeight + (hand.onClimbable ? groundGrabMargin : controllerZoneGroundMargin);
    }

    // 頭(攝影機)到手的線有穿過 Climbable 表面 = 手在牆裡面
    private bool HandInsideClimbable(Hand hand)
    {
        if (cameraTransform == null) return false;
        Vector3 from = cameraTransform.position;
        Vector3 delta = hand.position - from;
        float dist = delta.magnitude;
        if (dist < 1e-4f) return false;
        int count = Physics.RaycastNonAlloc(from, delta / dist, rayResults, dist, surfaceMask, QueryTriggerInteraction.Ignore);
        for (int i = 0; i < count; i++)
        {
            Collider c = rayResults[i].collider;
            if (c == null || c.transform.IsChildOf(transform)) continue;
            if (SlipperySlope.Instance != null && SlipperySlope.Instance.IsSlippery(c, rayResults[i].point)) continue;
            if (IsClimbableSurface(c, rayResults[i].point, rayResults[i].normal)) return true;
        }
        return false;
    }

    private bool IsPalmDown(Hand hand, bool alreadyOnGround)
    {
        if (handMode)
        {
            if (!requirePalmDownWithHands || hand.palmNormal.sqrMagnitude < 1e-6f) return true;
            hand.palmAngle = Vector3.Angle(hand.palmNormal, Vector3.down);
            return hand.palmAngle <= palmDownMaxAngle + (alreadyOnGround ? palmDownHysteresis : 0f);
        }
        if (controllersLikeHands) return true;   // 和徒手一樣不看掌心方向
        if (!requirePalmDown || UseSimulatedHands || hand.anchor == null) return true;
        Vector3 local = leftPalmLocalNormal;
        if (hand.side > 0f) local.x = -local.x;   // 右手
        hand.palmAngle = Vector3.Angle(hand.anchor.TransformDirection(local), Vector3.down);
        return hand.palmAngle <= palmDownMaxAngle + (alreadyOnGround ? palmDownHysteresis : 0f);
    }

    private bool InGrabAnythingZone(Vector3 p)
    {
        if (InGroundedNoClimbZone(p)) return false;
        foreach (var z in grabAnythingZones) if (z != null && z.isActiveAndEnabled && z.Contains(p)) return true;
        return false;
    }

    // 腳在「不吸牆」範圍裡,而且貼著(或幾乎貼著)下面的平面。從地上爬桌子前緣時腳在範圍下方,不算
    private bool FeetOnNoClimbZoneGround()
    {
        if (groundedNoClimbZones.Length == 0 || characterController == null) return false;
        float s = SizeScale;
        Vector3 feet = transform.position + Vector3.up * (0.03f * s);
        bool inZone = false;
        foreach (var z in groundedNoClimbZones) if (z != null && z.isActiveAndEnabled && z.Contains(feet)) { inZone = true; break; }
        if (!inZone) return false;
        if (characterController.isGrounded) return true;
        Vector3 from = transform.position + Vector3.up * (0.05f * s);
        int count = Physics.RaycastNonAlloc(from, Vector3.down, rayResults, 0.17f * s, surfaceMask, QueryTriggerInteraction.Ignore);
        for (int i = 0; i < count; i++)
        {
            var h = rayResults[i];
            if (h.collider == null || h.collider.transform.IsChildOf(transform)) continue;
            if (h.normal.y > 0.7f) return true;
        }
        return false;
    }

    // 站著(在地上、兩手都沒抓著牆)而且在「不吸牆」範圍裡
    private bool InGroundedNoClimbZone(Vector3 p)
    {
        if (groundedNoClimbZones.Length == 0 || !characterController.isGrounded) return false;
        if (leftHand.onClimbable || rightHand.onClimbable) return false;
        foreach (var z in groundedNoClimbZones) if (z != null && z.isActiveAndEnabled && z.Contains(p)) return true;
        return false;
    }

    private bool IsNeverClimbable(Collider c)
    {
        if (c == null) return false;
        if (neverClimbCache.TryGetValue(c, out bool cached)) return cached;
        bool never = false;
        foreach (var n in neverClimbable) if (n == c) { never = true; break; }
        if (!never) foreach (var r in neverClimbableRoots) if (r != null && c.transform.IsChildOf(r)) { never = true; break; }
        if (!never && edibleNotClimbable && c.GetComponentInParent<TongueFood>() != null) never = true;
        neverClimbCache[c] = never;
        return never;
    }

    // 可以抓的表面:Climbable 標籤,或在「任何物件都可以抓」的範圍裡的牆面(法線不朝上;排除 Never Climbable)
    private bool IsClimbableSurface(Collider c, Vector3 at, Vector3 normal)
    {
        if (IsNeverClimbable(c)) return false;
        if (c.CompareTag(ClimbableTag)) return true;
        return ZoneClimbOn && normal.y < zoneWallMaxNormalY && InGrabAnythingZone(at);
    }

    static Vector3[] zoneDirs;

    // 實驗室範圍:從這個點往 18 個方向打射線(長度 radius),打到牆面(法線 y < zoneWallMaxNormalY)或 Climbable 就算碰到
    private bool ZoneWallTouch(Vector3 p, float radius)
    {
        if (zoneDirs == null)
        {
            var list = new System.Collections.Generic.List<Vector3>();
            for (int a = 0; a < 360; a += 45) list.Add(Quaternion.Euler(0f, a, 0f) * Vector3.forward);
            for (int a = 0; a < 360; a += 90) { list.Add(Quaternion.Euler(-40f, a, 0f) * Vector3.forward); list.Add(Quaternion.Euler(40f, a, 0f) * Vector3.forward); }
            list.Add(Vector3.up);
            list.Add(Vector3.down);
            zoneDirs = list.ToArray();
        }
        foreach (var dir in zoneDirs)
        {
            int count = Physics.RaycastNonAlloc(p, dir, rayResults, radius, surfaceMask, QueryTriggerInteraction.Ignore);
            for (int i = 0; i < count; i++)
            {
                Collider c = rayResults[i].collider;
                if (c == null || c.transform.IsChildOf(transform) || IsNeverClimbable(c)) continue;
                if (SlipperySlope.Instance != null && SlipperySlope.Instance.IsSlippery(c, rayResults[i].point)) continue;
                if (c.CompareTag(ClimbableTag) || rayResults[i].normal.y < zoneWallMaxNormalY) return true;
            }
        }
        return false;
    }

    private void FindSurfaces(Vector3 position, float radius, out bool touchingGround, out bool touchingClimbable, bool anyClimbable = false)
    {
        touchingGround = false;
        touchingClimbable = false;
        int count = Physics.OverlapSphereNonAlloc(position, radius, overlapResults, surfaceMask, QueryTriggerInteraction.Ignore);

        for (int i = 0; i < count; i++)
        {
            Collider surface = overlapResults[i];
            if (surface.transform.IsChildOf(transform)) continue;
            // 石頭階梯旁、比石頭低的坑壁抓不住
            if (SlipperySlope.Instance != null && SlipperySlope.Instance.IsSlippery(surface, position)) continue;

            if (IsNeverClimbable(surface)) continue;
            if (surface.CompareTag(ClimbableTag) || anyClimbable)
                touchingClimbable = true;
            else
                touchingGround = true;
        }
    }

    private Vector3 CalculateBodyMove(Hand hand, float deltaTime)
    {
        // 用 TrackingSpace 的本地座標，身體移動才不會被算成手的移動
        Vector3 localPosition = trackingSpace.InverseTransformPoint(hand.position);
        Vector3 localDelta = localPosition - hand.previousLocalPosition;
        bool hadPreviousPosition = hand.hasPreviousPosition;
        if (hadPreviousPosition) hand.localVelocity = Vector3.Lerp(hand.localVelocity, localDelta / deltaTime, 0.5f);

        hand.previousLocalPosition = localPosition;
        hand.hasPreviousPosition = true;

        if (!hadPreviousPosition || !hand.isGrabbing) { hand.dragAccum = 0f; hand.dragStarted = false; return Vector3.zero; }

        Vector3 handDelta = trackingSpace.TransformVector(localDelta);
        if (handDelta.magnitude / deltaTime > maxHandSpeed * SizeScale) return Vector3.zero;

        Vector3 move = -handDelta * pullGain;
        if (hand.onClimbable)
        {
            if (handMode && handClimbMaxSpeed > 0f && handDelta.magnitude / deltaTime > handClimbMaxSpeed * SizeScale) return Vector3.zero;
            Vector3 climbMove = -handDelta * climbPullGain;
            // 手往上伸(換位置)不把身體往下拉,只有往下拉手才把身體往上;要下去就放手
            // 拿手把時只在「任何牆面都能抓」的範圍裡這樣(吸附距離大,往上伸時手一直算抓著);其他牆照舊可以往下爬
            if (climbReachUpNoPull && climbMove.y < 0f && (handMode || (ZoneClimbOn && InGrabAnythingZone(hand.position)))) climbMove.y = 0f;
            // 拿手把:手主要在往上伸時,順帶的左右、前後晃動也不帶動身體
            if (controllersLikeHands && handDelta.y > 0f && handDelta.y > 0.5f * new Vector2(handDelta.x, handDelta.z).magnitude) return Vector3.zero;
            return climbMove;
        }

        // 地面:手主要在上下動(抬手、放手的弧線)時不算拖地
        Vector3 horizontal = new Vector3(handDelta.x, 0f, handDelta.z);
        if (Mathf.Abs(handDelta.y) > horizontal.magnitude * verticalMoveRatio) return Vector3.zero;
        // 地面:抓住後要先往後拖超過一小段距離,才開始移動身體
        if (!hand.dragStarted)
        {
            Vector3 viewForward = Vector3.ProjectOnPlane(cameraTransform.forward, Vector3.up).normalized;
            hand.dragAccum = Mathf.Max(0f, hand.dragAccum - Vector3.Dot(horizontal, viewForward) / SizeScale);
            if (hand.dragAccum < dragStartDistance) return Vector3.zero;
            hand.dragStarted = true;
        }

        move.y = 0f;
        // 用手轉向:正在轉向的這一撥、或這一幀主要是左右撥 → 不移動身體,也不算往前爬
        if (handMode && enableHandSnapTurn)
        {
            if (hand.turnState == TurnState.Turning) return Vector3.zero;
            // 握拳模式:握著拳的手是在轉向,不拖地爬行;張開手橫撥照常不轉、也不算爬行
            if (handTurnMode == HandTurnMode.Fist && hand.fist) return Vector3.zero;
            Vector3 f = Vector3.ProjectOnPlane(cameraTransform.forward, Vector3.up).normalized;
            Vector3 r = Vector3.Cross(Vector3.up, f);
            if (Mathf.Abs(Vector3.Dot(horizontal, r)) > Mathf.Abs(Vector3.Dot(horizontal, f)) * snapTurnSideRatio) return Vector3.zero;
        }
        // 用手:只往頭的前方走,走多少 = 手往後拖的量(左右的手部移動不算,轉向靠真的轉身)
        if ((handMode || controllersLikeHands) && steerByHead)
        {
            Vector3 headForward = Vector3.ProjectOnPlane(cameraTransform.forward, Vector3.up).normalized;
            return headForward * Mathf.Max(0f, Vector3.Dot(move, headForward));
        }
        if (!allowBackwardOnGround)
        {
            Vector3 forward = Vector3.ProjectOnPlane(cameraTransform.forward, Vector3.up).normalized;
            float forwardAmount = Vector3.Dot(move, forward);
            if (forwardAmount < 0f)
                move -= forward * forwardAmount;
        }

        return move;
    }

    // 用手轉向(手抓著地面往左右撥):
    //   Idle:這一撥以左右為主、橫向手速 > snapTurnSpeed → 開始。
    //         Continuous:進入 Turning;Snap:一次轉 snapTurnAngle 度後直接 Locked。
    //   Turning:手橫向移多少就轉多少(turnDegreesPerMeter);橫向速度低於 turnEndSpeed 0.1 秒、或手離開地面 → Locked。
    //   Locked:這隻手停用轉向,直到手往回移到離起點 turnReturnMargin 內(或超過 turnLockTimeout)→ Idle;
    //           回到 Idle 後還要先慢下來一次才能再轉(還在往回擺時不會反向轉)。
    // 手的位置用 TrackingSpace 本地(真實公尺):旋轉 TrackingSpace 不會改變它,轉完不會被當成手在動。
    // 舌頭黏住(Holding/Locked)、暫停選單時不開始轉。繞頭的位置轉,頭和身體都不會偏移。
    private float lastTurnStartTime = -10f;

    /// 外部暫時關掉用手轉向(例如天敵要啄之前,畫面已經對準天敵)。設回 null = 恢復。
    public string TurnBlockedBy { get; set; }
    /// 不是 null = 暫時不能移動(手的拉動、跳躍、舌頭拉動),內容是原因(印紀錄用)。視角(頭)不受影響
    public string MoveBlockedBy { get; set; }
    /// 不是 null = 暫時不會「往牆推彈開」(天敵關:天敵預告要啄、玩家要張開雙手膨脹的時候)
    public string PushOffSuppressedBy { get; set; }
    private string loggedTurnBlock;

    private void UpdateSnapTurn(Hand hand)
    {
        if (TurnBlockedBy != loggedTurnBlock)
        {
            if (logFistTurn || logGrabEvents) Debug.Log(TurnBlockedBy != null ? $"[Loco] 用手轉向暫停:{TurnBlockedBy}" : "[Loco] 用手轉向恢復");
            loggedTurnBlock = TurnBlockedBy;
        }
        if (!handMode || !enableHandSnapTurn || TurnBlockedBy != null)
        {
            if (TurnBlockedBy != null && handTurnMode == HandTurnMode.Fist) EndFistTurn(hand, "轉向暫停");
            hand.turnState = TurnState.Idle;
            hand.hasTurnPrev = false;
            return;
        }
        // 追蹤不到:轉到一半就結束這一撥;已經 Locked 的維持(手回來時還在旁邊,不能算回到起點以外的新一撥)
        if (!hand.tracked || !hand.hasPreviousPosition)
        {
            hand.hasTurnPrev = false;
            if (handTurnMode == HandTurnMode.Fist) EndFistTurn(hand, "追蹤不到");
            else if (hand.turnState == TurnState.Turning) LockTurn(hand, "追蹤不到");
            return;
        }

        Vector3 p = hand.previousLocalPosition;   // CalculateBodyMove 剛算好的這一幀手的位置(TrackingSpace 本地)
        if (!hand.hasTurnPrev)
        {
            hand.turnPrevLocal = p;
            hand.hasTurnPrev = true;
            return;
        }
        Vector3 delta = p - hand.turnPrevLocal;
        hand.turnPrevLocal = p;
        float dt = Time.deltaTime;
        if (dt <= 0f) return;

        Vector3 f = cameraTransform.localRotation * Vector3.forward;
        f.y = 0f;
        if (f.sqrMagnitude < 1e-6f) return;
        f.Normalize();
        Vector3 r = new Vector3(f.z, 0f, -f.x);   // 頭的右方
        float latStep = Vector3.Dot(delta, r);
        float lateral = latStep / dt;
        float forward = Vector3.Dot(delta, f) / dt;
        bool groundGrab = hand.isGrabbing && !hand.onClimbable;

        if (handTurnMode == HandTurnMode.Fist)
        {
            UpdateFistTurn(hand, latStep);
            return;
        }

        switch (hand.turnState)
        {
            case TurnState.Locked:
            {
                float fromStart = Vector3.Dot(p - hand.turnStart, hand.turnRight) * hand.turnSign;
                bool back = fromStart <= turnReturnMargin;
                bool timeout = turnLockTimeout > 0f && Time.time - hand.lockedAt >= turnLockTimeout;
                if (back || timeout)
                {
                    hand.turnState = TurnState.Idle;
                    hand.turnArmed = false;
                    if (logGrabEvents) Debug.Log($"[Loco] {hand.name} 轉向解鎖({(back ? "手回到起點" : "超過時間")})");
                }
                return;
            }
            case TurnState.Turning:
                if (!groundGrab) { LockTurn(hand, "手離開地面"); return; }
                RotateView(TurnAngle(latStep * turnDegreesPerMeter));
                hand.turnSlowTime = Mathf.Abs(lateral) < turnEndSpeed ? hand.turnSlowTime + dt : 0f;
                if (hand.turnSlowTime >= 0.1f) LockTurn(hand, "手停下");
                return;
        }

        // Idle
        if (Mathf.Abs(lateral) < snapTurnSpeed) hand.turnArmed = true;
        if (!groundGrab || !hand.turnArmed) return;
        if (Mathf.Abs(lateral) < snapTurnSpeed || Mathf.Abs(lateral) <= Mathf.Abs(forward) * snapTurnSideRatio) return;
        if (Time.time - lastTurnStartTime < snapTurnCooldown || GamePauseMenu.IsPaused) return;
        Hand other = hand == leftHand ? rightHand : leftHand;
        if (other != null && other.turnState == TurnState.Turning) return;
        if (tonguePull == null) tonguePull = FindFirstObjectByType<TonguePull>();
        if (tonguePull != null && tonguePull.isActiveAndEnabled &&
            (tonguePull.CurrentState == TonguePull.State.Holding || tonguePull.CurrentState == TonguePull.State.Locked)) return;

        lastTurnStartTime = Time.time;
        hand.turnSign = Mathf.Sign(lateral);
        hand.turnRight = r;
        hand.turnStart = p - delta;   // 這一撥的起點 = 開始轉之前那一幀的位置
        if (handTurnMode == HandTurnMode.Snap)
        {
            RotateView(TurnAngle(hand.turnSign * snapTurnAngle));
            LockTurn(hand, "一次轉 " + snapTurnAngle.ToString("F0") + "°");
        }
        else
        {
            hand.turnState = TurnState.Turning;
            hand.turnSlowTime = 0f;
            RotateView(TurnAngle(latStep * turnDegreesPerMeter));
            if (logGrabEvents) Debug.Log($"[Loco] {hand.name} 開始轉向 {(TurnAngle(hand.turnSign) < 0f ? "←" : "→")}(橫向 {lateral:F2} m/s 前後 {forward:F2})");
        }
    }

    // 握拳轉向:單手握拳(任何高度)往旁邊拉,手移多少轉多少(拖動空間:右手往右拉 → 身體往左轉),放開拳頭就停。
    // 兩手同時握拳不轉(留給膨脹的握拳選項);手抓著牆時不轉;舌頭黏住、暫停時不轉。不需要回起點解鎖。
    private void UpdateFistTurn(Hand hand, float latStep)
    {
        Hand other = hand == leftHand ? rightHand : leftHand;
        // 另一隻手「還握得很緊」才擋(兩手一起握拳不轉);用原始握拳程度,不用 HandInput 的放開判定(要 < 0.3 持續 0.15 秒),
        // 右手拉完半張開、換左手接著拉的時候,左手才不會一直被擋住
        bool otherGripping = other != null && other.fist && other.fist01 >= fistTurnReleaseAt;
        bool blocked = GamePauseMenu.IsPaused || hand.onClimbable || otherGripping;
        if (!blocked)
        {
            if (tonguePull == null) tonguePull = FindFirstObjectByType<TonguePull>();
            blocked = tonguePull != null && tonguePull.isActiveAndEnabled &&
                      (tonguePull.CurrentState == TonguePull.State.Holding || tonguePull.CurrentState == TonguePull.State.Locked);
        }
        if (!hand.fist)
        {
            hand.fistTurnSpent = false;   // 真的放開了,下次握拳可以再轉
            EndFistTurn(hand, "放開拳頭");
            return;
        }
        if (blocked)
        {
            string why = GamePauseMenu.IsPaused ? "暫停中" : hand.onClimbable ? "這隻手碰到可爬的牆" : otherGripping ? $"另一隻手也握著(握拳 {other.fist01:F2} ≥ {fistTurnReleaseAt:F2})" : "舌頭黏著東西";
            EndFistTurn(hand, why);
            NoteFistTurnMiss(hand, latStep, why);
            return;
        }
        if (hand.fistTurnSpent)
        {
            NoteFistTurnMiss(hand, latStep, $"這次握拳中途斷過,要整隻手張開(握拳 < {0.3f:F1})再握才能再轉(現在握拳 {hand.fist01:F2})");
            return;
        }
        // 手指一開始張開就停(HandInput 的放開判定比較慢),這次握拳不能再轉
        if (hand.fist01 < fistTurnReleaseAt)
        {
            if (hand.turnState == TurnState.Turning || hand.turnAccum != 0f) hand.fistTurnSpent = true;
            EndFistTurn(hand, $"手指張開(握拳 {hand.fist01:F2} < {fistTurnReleaseAt:F2})");
            NoteFistTurnMiss(hand, latStep, $"握拳太鬆({hand.fist01:F2} < {fistTurnReleaseAt:F2})");
            return;
        }
        // 只能往外拉:右手往右(+)、左手往左(-)
        if (fistTurnOutwardOnly && latStep * hand.side < 0f) latStep = 0f;
        // 一次握拳只往開始的方向轉,往回拉不算
        if (fistTurnOneWay && hand.turnState == TurnState.Turning && latStep * hand.turnSign < 0f) latStep = 0f;

        if (hand.turnState != TurnState.Turning)
        {
            if (other != null && other.turnState == TurnState.Turning) return;
            // 開始轉的條件:這隻手握得夠緊,而且比另一隻手緊很多(只在開始時檢查)
            float otherFist = other != null ? other.fist01 : 0f;
            if (hand.fist01 < fistTurnMinFist || hand.fist01 - otherFist < fistTurnMinDifference)
            {
                hand.turnAccum = 0f;
                NoteFistTurnMiss(hand, latStep, hand.fist01 < fistTurnMinFist
                    ? $"開始轉要握拳 ≥ {fistTurnMinFist:F2}(現在 {hand.fist01:F2})"
                    : $"兩手握拳要相差 ≥ {fistTurnMinDifference:F2}(這手 {hand.fist01:F2} 另一手 {otherFist:F2})");
                return;
            }
            hand.turnAccum += latStep;
            if (Mathf.Abs(hand.turnAccum) < fistTurnStartDistance) return;
            hand.turnState = TurnState.Turning;
            hand.turnSign = Mathf.Sign(hand.turnAccum);
            if (logGrabEvents || logFistTurn) Debug.Log($"[Loco] {hand.name} 握拳轉向開始 {(TurnAngle(hand.turnAccum) < 0f ? "←" : "→")}(握拳 {hand.fist01:F2})");
            RotateView(TurnAngle(hand.turnAccum * turnDegreesPerMeter));
            return;
        }
        RotateView(TurnAngle(latStep * turnDegreesPerMeter));
    }

    // 握著拳、手往旁邊移得夠快(> 0.15 m/s 真實)卻沒有轉:記原因(每隻手每 0.5 秒最多一行)
    private void NoteFistTurnMiss(Hand hand, float latStep, string why)
    {
        if (!logFistTurn) return;
        float dt = Time.deltaTime;
        if (dt <= 0f || Mathf.Abs(latStep) / dt < 0.15f) return;
        if (Time.time - hand.lastFistTurnMissLog < 0.5f) return;
        hand.lastFistTurnMissLog = Time.time;
        Debug.Log($"[Loco] {hand.name} 握拳往{(latStep > 0f ? "右" : "左")}移 {Mathf.Abs(latStep) / dt:F2} m/s 但沒轉:{why}");
    }

    private void EndFistTurn(Hand hand, string why)
    {
        if (hand.turnState == TurnState.Turning && (logGrabEvents || logFistTurn)) Debug.Log($"[Loco] {hand.name} 握拳轉向結束({why})");
        hand.turnState = TurnState.Idle;
        hand.turnAccum = 0f;
    }

    // 手往右(正)→ 身體往左轉(負角度);invertSnapTurn 反過來
    private float TurnAngle(float handRightAmount) => invertSnapTurn ? handRightAmount : -handRightAmount;

    private void LockTurn(Hand hand, string why)
    {
        hand.turnState = TurnState.Locked;
        hand.lockedAt = Time.time;
        hand.turnSlowTime = 0f;
        if (logGrabEvents) Debug.Log($"[Loco] {hand.name} 轉向結束({why}),手回到起點才能再轉");
    }

    // 繞頭的位置轉 TrackingSpace(等於真的轉身):頭的位置、身體(CharacterController)都不動
    // ---- 強制轉向(天敵關:天敵停下來時讓玩家面向天敵) ----
    // 轉 TrackingSpace(繞頭的位置),不改頭部追蹤;頭本身朝哪裡由玩家決定,這裡只把「身體/視角的基準」轉過去。
    bool faceTurning;
    float faceTurnTotal, faceTurnDone, faceTurnStart, faceTurnSeconds;
    public bool IsFaceTurning => faceTurning;

    /// 讓頭的水平方向轉向 worldPoint。差不到 minAngle 度就不轉(回傳 false)。seconds = 0 → 一次轉到。
    // 視線(水平)要轉幾度才正對 worldPoint(正 = 往右)
    public float AngleToFace(Vector3 worldPoint)
    {
        if (cameraTransform == null) return 0f;
        Vector3 f = cameraTransform.forward; f.y = 0f;
        Vector3 to = worldPoint - cameraTransform.position; to.y = 0f;
        if (f.sqrMagnitude < 1e-6f || to.sqrMagnitude < 1e-6f) return 0f;
        return Vector3.SignedAngle(f, to, Vector3.up);
    }

    // 直接把視角轉一點(繞頭,度);正在做的自動轉向會先停掉
    public void NudgeView(float angle)
    {
        if (trackingSpace == null || cameraTransform == null) return;
        faceTurning = false;
        RotateView(angle);
    }

    public bool TurnToFace(Vector3 worldPoint, float seconds, float minAngle)
    {
        if (cameraTransform == null || trackingSpace == null) return false;
        Vector3 f = cameraTransform.forward; f.y = 0f;
        Vector3 to = worldPoint - cameraTransform.position; to.y = 0f;
        if (f.sqrMagnitude < 1e-6f || to.sqrMagnitude < 1e-6f) return false;
        float a = Vector3.SignedAngle(f, to, Vector3.up);
        if (Mathf.Abs(a) < minAngle) return false;
        if (seconds <= 0f) { RotateView(a); faceTurning = false; return true; }
        faceTurning = true;
        faceTurnTotal = a;
        faceTurnDone = 0f;
        faceTurnStart = Time.time;
        faceTurnSeconds = seconds;
        return true;
    }

    private void TickFaceTurn()
    {
        if (!faceTurning) return;
        float u = Mathf.Clamp01((Time.time - faceTurnStart) / faceTurnSeconds);
        float target = faceTurnTotal * Mathf.SmoothStep(0f, 1f, u);
        RotateView(target - faceTurnDone);
        faceTurnDone = target;
        if (u >= 1f) faceTurning = false;
    }

    private void RotateView(float angle)
    {
        if (Mathf.Abs(angle) < 1e-4f) return;
        trackingSpace.RotateAround(cameraTransform.position, Vector3.up, angle);
        Physics.SyncTransforms();
        ResetGlide();
        LastSnapTurnDirection = angle < 0f ? -1 : 1;
        LastSnapTurnTime = Time.time;
    }

    private void ResetHand(Hand hand)
    {
        if (hand == null) return;

        hand.turnState = TurnState.Idle;
        hand.turnArmed = false;
        hand.hasTurnPrev = false;
        hand.hasPreviousPosition = false;
        hand.isGrabbing = false;
        hand.onClimbable = false;
        hand.dragAccum = 0f;
        hand.dragStarted = false;
    }
}
