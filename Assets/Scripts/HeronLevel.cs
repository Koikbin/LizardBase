using System.Collections.Generic;
using TMPro;
using UnityEngine;

// 天敵關(場景1)。掛在一個空物件上,所有秒數、距離、數量都在 Inspector。
//
// 觸發前:天敵站在原位(實驗室旁)看得到、不動。
// 玩家走進觸發範圍(或靠近實驗室)→ 天敵關開始:
//   A 遠距干擾
//     A1 天敵用追人速度走過來(正常速度,沒有標靶,緩衝)
//     A2 走到「射程內距離」→ 只有天敵慢動作、自動切噴射模式、說台詞、標靶倒數開始;
//        慢動作中天敵仍慢慢靠近,到「最近距離」停下;A 段天敵不攻擊。打中天敵身體一隻 = 一格
//     填滿 → 天敵吃痛退開(Recoil),慢動作結束,說台詞,窗戶倒數開始;倒數內到任一窗戶 = 過關
//     標靶時間到沒填滿,或窗戶倒數到了 → B
//   B 天敵追上來
//     天敵用追人速度走向玩家;天敵預告要戳時進慢動作、允許膨脹、說台詞(預告長度用真實秒數)
//     結果出來(擋下/戳中/咬空)才再擋住膨脹;戳中扣一格血;這一口做完恢復正常速度,天敵原地吃痛甩頭
//     玩家和天敵的水平距離 > 追人速度 × 逃開秒數 → 逃開 → 回到 A(天敵不移位,標靶時間用之後的秒數)
//     血量歸零 → 重新載入場景,從「第三關起點」開始
// 關卡結束(過關或死掉重來)後,膨脹、噴射恢復平常規則。
// 每換一個狀態在 Console 印一行「[HeronLevel] 天敵關:…」。
public class HeronLevel : MonoBehaviour
{
    // ABuffer = 觸發後天敵停在原地盯著玩家(緩衝)
    public enum Phase { Idle, ABuffer, AApproach, ATarget, AWindow, BChase, Passed, Dead, ARecoil }   // ARecoil 加在最後:成功防禦但還沒到開窗戶的次數,天敵退開一下再回來

    [Header("連結(留空 = 自動找)")]
    public HeronThreat heron;
    public AntHitVolume hitVolume;
    public HeronSuppressor suppressor;
    public ExpansionInput expansion;
    public AntShootMode shootMode;
    public AntLauncher launcher;
    [Tooltip("噴射按鈕。天敵關進行時藏起來,結束後恢復")]
    public GuideShootToggle shootToggle;
    [Tooltip("玩家腳底(LizardLocomotion 所在的 Player)")]
    public Transform playerFeet;
    [Tooltip("天敵台詞用的 GuideRunner(物件「天敵引導」)")]
    public GuideRunner lineRunner;
    [Tooltip("天敵關進行時要藏起來的字幕(主引導)")]
    public GuideSubtitle[] hideSubtitles;
    [Tooltip("台詞字型(預先載入字元用)。留空時在編輯器會自動填 Assets/Fonts/NotoSansTC SDF.asset")]
    public TMP_FontAsset font;

    [Header("觸發")]
    [Tooltip("玩家(頭或腳底)走進這個範圍 = 天敵關開始")]
    public GameZone triggerZone;
    [Tooltip("保險:玩家水平位置離這個點不到 Near Trigger Radius 也觸發(避免繞過觸發範圍)。預設 = 實驗室中心")]
    public Vector3 nearTriggerPoint = new Vector3(-28.39f, 17.12f, -12.155f);
    [Tooltip("公尺(世界,水平)。0 = 不用這個保險")]
    [Min(0f)] public float nearTriggerRadius = 3.5f;

    [Header("天敵起始位置與緩衝")]
    [Tooltip("天敵一開始站的位置和方向(場景裡可以拖的物件)。留空 = HeronRoot 在場景裡的位置")]
    public Transform heronStart;
    [Tooltip("觸發後天敵先停在原地、轉頭盯著玩家幾秒,再用追人速度走過來(只有第一次觸發)")]
    [Min(0f)] public float bufferSeconds = 3f;

    [Header("A 遠距干擾")]
    [Tooltip("天敵走到離玩家這個距離(公尺,世界,水平)才進慢動作、出現標靶、開始倒數")]
    public float aRangeDistance = 6f;
    [Tooltip("慢動作中天敵最近走到離玩家這個距離就停下(公尺,世界,水平)")]
    public float aMinDistance = 4f;
    [Tooltip("A 段慢動作倍率(只影響天敵)。Slow Ramp 勾選時 = 最後「幾乎靜止」的倍率")]
    [Range(0.001f, 1f)] public float aSlowScale = 0.02f;
    [Tooltip("A 段:從正常速度越來越慢、到幾乎靜止要幾秒(真實)。Slow Ramp 勾選才用")]
    [Min(0f)] public float aRampSeconds = 1.5f;
    [Tooltip("標靶段打中幾格之後,天敵的慢動作開始逐漸加快(0 = 不加快,一直維持 A Slow Scale)")]
    [Min(0)] public int aSpeedUpAfterHits = 2;
    [Tooltip("加快到多少倍(只影響天敵)")]
    [Range(0.001f, 1f)] public float aSpeedUpScale = 0.3f;
    [Tooltip("第二次遭遇起(成功防禦過一次以上)的標靶段慢動作倍率(取代 A Slow Scale)。0 = 跟第一次一樣")]
    [Range(0f, 1f)] public float laterSlowScale = 0.1f;
    [Tooltip("第二次遭遇起,打中之後加快到多少倍(取代 A Speed Up Scale)。0 = 跟第一次一樣")]
    [Range(0f, 1f)] public float laterSpeedUpScale = 0.36f;
    [Tooltip("從現在的慢動作加快到 A Speed Up Scale 要幾秒(真實)")]
    [Min(0.01f)] public float aSpeedUpSeconds = 2f;
    [Tooltip("加快之後,天敵往玩家逼近到這個距離才停(公尺,世界,水平;要大於攻擊距離)。0 = 不逼近,停在 A Min Distance")]
    [Min(0f)] public float aPressDistance = 1.2f;
    [Tooltip("加快之後逼近的速度 = 追人速度 × 這個倍數(再乘上慢動作倍率)")]
    [Min(0.1f)] public float aPressSpeedMul = 2f;
    [Header("第二次遭遇起:天敵左右移動(標靶跟著天敵)")]
    [Tooltip("成功防禦過幾次之後,標靶段天敵被打中就開始繞著玩家左右移動(1 = 第二次遭遇起;0 = 第一次就動)")]
    [Min(0)] public int strafeFromDefendCount = 1;
    [Tooltip("左右移動的幅度(公尺,世界,往左右各這麼多)")]
    [Min(0f)] public float strafeAmplitude = 0.5f;
    [Tooltip("左右移動一個來回幾秒(真實)")]
    [Min(0.5f)] public float strafeCycleSeconds = 4f;
    [Tooltip("打中幾隻填滿")]
    [Min(1)] public int hitsToFill = 12;
    [Tooltip("第二次遭遇起(成功防禦過一次以上)填滿標靶要打中幾格。0 = 跟 Hits To Fill 一樣")]
    [Min(0)] public int laterHitsToFill = 20;
    [Tooltip("第一次標靶時間(秒)。Slow Ramp 勾選時 = 幾乎靜止之後的秒數(倒數從靜止開始)")]
    public float firstTargetSeconds = 20f;
    [Tooltip("之後每次標靶時間(秒)。Slow Ramp 勾選時 = 幾乎靜止之後的秒數")]
    public float laterTargetSeconds = 20f;
    [Tooltip("填滿後到窗戶的時間(秒)")]
    public float windowSeconds = 60f;
    [Tooltip("可以進去的窗戶範圍(到了 = 過關)")]
    public GameZone[] windowZones;
    [Tooltip("勾選 = 要真的進到實驗室室內(Lab Inside Zone)才算過關;不勾 = 舊行為(到窗戶範圍就過關,窗戶範圍大多在牆外)")]
    public bool passOnlyWhenInside = true;
    [Tooltip("實驗室室內範圍(腳進到這裡 = 過關)。盒子要比牆往內縮一點,站在窗台上不算")]
    public GameZone labInsideZone;
    [Tooltip("填滿後天敵退開到哪裡(往遠離窗戶的方向)")]
    public Transform recoilTarget;

    [Header("B 天敵追上來")]
    [Tooltip("追人速度(公尺/秒,世界)。A 段靠近和 B 段追人都用這個(寫進 HeronThreat.chaseSpeed)")]
    public float chaseSpeed = 0.6f;
    [Tooltip("戳之前的慢動作倍率(只影響天敵)。Slow Ramp 勾選時 = 最後「幾乎靜止」的倍率")]
    [Range(0.001f, 1f)] public float bSlowScale = 0.02f;
    [Tooltip("慢動作時預告的長度(真實秒數)。Slow Ramp 勾選時不用(改成 B Ramp Seconds + B Still Seconds)")]
    public float bWindupRealSeconds = 3f;
    [Tooltip("B 段預告:從正常速度越來越慢、到幾乎靜止要幾秒(真實)。天敵往後縮脖子大部分在這段")]
    [Min(0f)] public float bRampSeconds = 0.8f;
    [Tooltip("B 段預告:幾乎靜止撐幾秒(真實),玩家在這段膨脹;結束時判定")]
    [Min(0.1f)] public float bStillSeconds = 5f;
    [Tooltip("B 段撲咬(或被擋下撞開)時的速度倍率。1 = 正常速度")]
    [Range(0.001f, 1f)] public float bStrikeScale = 1f;

    [Header("慢動作越來越慢")]
    [Tooltip("勾選 = A 段標靶、B 段預告時,天敵從正常速度越來越慢、到幾乎靜止(倍率 A/B Slow Scale),靜止時才顯示提示。不勾 = 舊行為(直接切到慢動作倍率,B 段預告 B Windup Real Seconds)")]
    public bool slowRamp = true;

    [Header("被啄之後往後彈開")]
    [Tooltip("勾選 = 膨脹擋下(天敵啄在身上)後,玩家往後(遠離天敵)彈開一小段")]
    public bool knockbackOnBlock = true;
    [Tooltip("勾選 = 沒擋下被戳中時也彈開")]
    public bool knockbackOnHit = false;
    [Tooltip("往後彈多遠(真實公尺,會乘上玩家大小)")]
    [Min(0f)] public float knockbackMeters = 0.6f;
    [Tooltip("彈開時跳起來多高(真實公尺)")]
    [Min(0f)] public float knockbackHopMeters = 0.15f;
    [Tooltip("彈開花幾秒(真實)")]
    [Min(0.05f)] public float knockbackSeconds = 0.3f;

    [Header("強制面向天敵")]
    [Tooltip("勾選 = 天敵停下來時(A 段到幾乎靜止、B 段停下準備咬),玩家的視角轉向天敵")]
    public bool faceHeronWhenStopped = true;
    [Tooltip("轉過去要幾秒(真實)。0 = 一次轉到")]
    [Min(0f)] public float faceTurnSeconds = 0.4f;
    [Tooltip("已經差不到這麼多度就不轉")]
    [Range(0f, 90f)] public float faceMinAngle = 20f;
    [Tooltip("勾選 = 天敵關一開始(天敵出現、緩衝「小心,天敵來了!」)時,玩家的視角也轉向天敵")]
    public bool faceHeronOnAppear = true;
    [Tooltip("戳完之後天敵原地吃痛甩頭幾秒(戳完時已恢復正常速度,所以等於真實秒數)")]
    public float painSeconds = 3f;
    [Tooltip("逃開:玩家和天敵的距離 > 「天敵要花這麼多秒才追得上」的距離(= 追人速度 × 這個秒數)")]
    public float escapeSeconds = 6f;
    [Tooltip("血量格數")]
    [Min(1)] public int maxHp = 3;

    [Header("血量歸零")]
    [Tooltip("重新開始的關卡起點(LevelCheckpoints 裡的名稱)")]
    public string restartCheckpoint = "第三關起點";
    [Tooltip("血量歸零後等幾秒才重新載入")]
    public float restartDelay = 2f;

    [Header("成功防禦(標靶填滿 或 膨脹擋下)")]
    [Tooltip("勾選 = 膨脹擋下一口之後,跟標靶填滿一樣:天敵吃痛跑到退開目標,玩家有 Window Seconds 秒可以進實驗室;不勾 = 舊行為(擋下後天敵原地吃痛,馬上再咬)")]
    public bool blockDefendsLikeFill = true;
    [Tooltip("勾選 = 噴射在天敵關一直可以用:標靶時間過了、天敵追人時照樣可以噴,打中的數量累積到填滿就成功防禦;不勾 = 舊行為(只有標靶倒數時能噴)")]
    public bool shootThroughChase = true;
    [Tooltip("要成功防禦幾次才開放爬進實驗室(窗戶倒數)。還沒到次數時,天敵退開 Return After Seconds 秒後馬上回來,再跑一次標靶流程")]
    [Min(1)] public int defendsToOpenWindow = 2;
    [Tooltip("還沒到開窗戶的次數時:成功防禦後天敵吃痛退開幾秒(真實)就回來")]
    [Min(0f)] public float returnAfterSeconds = 4f;
    [Tooltip("還沒到開窗戶次數時:成功防禦後至少等幾秒(真實)天敵才回來")]
    [Min(0f)] public float returnMinSeconds = 3f;
    [Tooltip("還沒到開窗戶次數時:玩家走到離實驗室室內範圍這麼近(公尺,世界,水平)天敵就回來;沒走近就等 Return After Seconds。0 = 只看秒數")]
    [Min(0f)] public float returnNearLabDistance = 1.5f;
    [Tooltip("勾選 = 還沒到開窗戶次數的成功防禦,天敵不跑去「退開目標」,而是在原地附近往旁邊閃開:繞著玩家轉 Near Recoil Side Degrees 度,離玩家保持 A Min Distance")]
    public bool nearRecoilBeforeWindow = true;
    [Tooltip("往旁邊閃開的角度(繞著玩家,度)")]
    [Range(0f, 90f)] public float nearRecoilSideDegrees = 35f;
    [Tooltip("往旁邊閃開時離玩家多遠(公尺,世界,水平);要比噴射射程遠一點,第二次遭遇才會重新走近。0 = 用 A Min Distance")]
    [Min(0f)] public float nearRecoilDistance = 3.5f;
    [Tooltip("勾選 = 還沒到開窗戶次數的成功防禦後,天敵退開到位了也一直擺動身體吃痛,直到回來")]
    public bool painWhileWaitingReturn = true;
    [Tooltip("天敵要回來時,離玩家不到這個距離(公尺,世界,水平)就先吃痛退到這個距離再走過來;要比噴射殘骸最遠能飛到的距離遠。0 = 不退,直接走過來")]
    [Min(0f)] public float returnFromDistance = 2.6f;
    [Tooltip("空曠的地方(場景裡放好的點)。天敵吃痛閃開、第二次遭遇前退開時,從這些點挑離玩家夠遠、方向最接近的,不會躲進葉子裡。留空 = 照距離算位置")]
    public Transform[] openSpots = new Transform[0];
    [Tooltip("挑空曠點時,離玩家最多比需要的距離再遠多少(公尺,世界)")]
    [Min(0f)] public float openSpotExtraRange = 2f;
    [Tooltip("退到 Return From Distance 最多花幾秒(真實),超過就從現在的位置走過來")]
    [Min(0f)] public float returnRepositionMaxSeconds = 6f;
    [Tooltip("勾選 = 天敵停下準備啄到啄完這段時間(畫面已經對準天敵)關掉用手轉向,膨脹的手勢不會被當成握拳轉向")]
    public bool blockTurnWhileAttacked = true;
    [Tooltip("標靶段天敵離玩家這麼近(公尺,世界,水平)就不等倒數,直接進膨脹防禦(B 段)。0 = 不提早")]
    [Min(0f)] public float tooCloseDistance = 1.3f;
    [Tooltip("勾選 = 膨脹防禦(B 段)時收起噴射、標靶消失(取代 Shoot Through Chase)")]
    public bool noShootInDefense = true;
    [Tooltip("勾選 = 膨脹防禦(B 段)整段強制面向天敵:天敵偏離視線正前方超過 Face Lock Deadzone 就自動把視角轉回來,用手轉向也關掉")]
    public bool faceLockInDefense = true;
    [Tooltip("偏離幾度以內不轉(度)")]
    [Range(0f, 60f)] public float faceLockDeadzone = 15f;
    [Tooltip("自動轉回來的最快速度(度/秒)")]
    [Min(1f)] public float faceLockDegPerSecond = 120f;
    [Tooltip("瞄準提示(第一次標靶的教學提示顯示時,不蓋掉它的字幕)。留空 = 自動找")]
    public HeronAimHint aimHint;

    [Header("台詞")]
    [TextArea(1, 3)] public string warningLine = "小心，天敵來了！";
    [Tooltip("第二次(之後)遭遇天敵走過來時的字幕")]
    [TextArea(1, 3)] public string againLine = "小心，天敵又來了！";
    [Tooltip("第一次成功防禦後(兩次攻擊中間),「成功防禦」說完接著說的字幕;路線箭頭也在這時出現")]
    [TextArea(1, 3)] public string betweenLine = "趁現在爬進實驗室！";
    [Tooltip("成功防禦字幕說幾秒後接著說 Between Line")]
    [Min(0f)] public float betweenLineDelay = 3f;
    [Tooltip("Between Line 顯示幾秒")]
    [Min(0.5f)] public float betweenLineSeconds = 6f;
    [TextArea(1, 3)] public string targetLine = "把螞蟻殘骸吹到天敵頭上的標靶！";
    [TextArea(1, 3)] public string filledLine = "成功防禦！天敵暫時失去攻擊能力";
    [TextArea(1, 3)] public string windupLine = "雙手握拳，張開雙臂，讓身體膨脹！";
    [Tooltip("標靶段天敵逼近到 Too Close Distance,直接進膨脹防禦時的字幕")]
    [TextArea(1, 3)] public string tooCloseLine = "來不及了，準備膨脹防禦！";
    [TextArea(1, 3)] public string blockedLine = "成功防禦！天敵暫時失去攻擊能力";
    [Tooltip("說話者(空的 = 不顯示)")]
    public string speaker = "";
    [Tooltip("每句顯示幾秒")]
    [Min(0.5f)] public float lineSeconds = 4f;

    [Header("除錯紀錄")]
    [Tooltip("B 段預告(允許膨脹)期間,每隔一段時間印一行膨脹狀態:膨脹值、手勢量、被哪些條件壓住(沒雙手握拳、頭在動、衰退、手抓著牆…)、擋下後還沒收手")]
    public bool logWindupExpansion = true;
    [Min(0.05f)] public float windupLogInterval = 0.25f;

    [Header("檢查(唯讀)")]
    [Tooltip("= 追人速度 × 逃開秒數。要小於全力噴射打得到標靶的距離,不然回到 A 段打不到")]
    [SerializeField] float escapeDistanceInfo;
    [Tooltip("全力噴射打得到標靶中心時,天敵離玩家最遠多遠(水平,世界)。用 AntLauncher 的噴射公式算,含舌頭長度")]
    [SerializeField] float pieReachInfo;
    [SerializeField] string rangeCheckInfo;
    [Tooltip("算射程時假設頭比腳高多少(世界;頭盔實測爬行約 0.1~0.13)")]
    public float rangeCheckHeadHeight = 0.12f;

    // ---- 給標靶、面板、箭頭看 ----
    public Phase CurrentPhase { get; private set; } = Phase.Idle;
    public int Hp { get; private set; }
    public int MaxHp => maxHp;
    public int Hits { get; private set; }
    public int HitsToFill => DefendCount >= 1 && laterHitsToFill > 0 ? laterHitsToFill : hitsToFill;
    public float TargetSecondsLeft => CurrentPhase == Phase.ATarget ? Mathf.Max(0f, phaseEndTime - Time.time) : 0f;
    public float TargetSecondsTotal { get; private set; }
    public float WindowSecondsLeft => CurrentPhase == Phase.AWindow ? Mathf.Max(0f, phaseEndTime - Time.time) : 0f;
    // 噴射打中算不算數、標靶圓餅要不要顯示:標靶倒數中,或(Shoot Through Chase)天敵追人時
    public bool TargetActive => CurrentPhase == Phase.ATarget || (ShootInChase && CurrentPhase == Phase.BChase);
    bool ShootInChase => shootThroughChase && !noShootInDefense;
    public int DefendCount { get; private set; }   // 這次天敵關成功防禦了幾次
    public int TargetRound => targetRounds;         // 第幾次標靶(進標靶段時 +1)
    public bool DefendedPhase => CurrentPhase == Phase.AWindow || CurrentPhase == Phase.ARecoil;
    public bool InLevel => CurrentPhase != Phase.Idle && CurrentPhase != Phase.Passed && CurrentPhase != Phase.Dead;
    public bool ShowThreatArrow => CurrentPhase == Phase.BChase;
    public float EscapeDistance => chaseSpeed * escapeSeconds;

    const string FontPath = "Assets/Fonts/NotoSansTC SDF.asset";

    float phaseEndTime;
    int targetRounds;          // 已經開始過幾次標靶(第一次用 firstTargetSeconds)
    bool biteSlow;             // B 段這一口正在慢動作
    bool escapeArmed;          // B 段天敵已經追進逃開距離內(之後拉開才算逃開)
    bool shootButtonWasActive;
    bool savedShootState;
    LizardLocomotion loco;

    // 慢動作越來越慢:從 1 降到 rampMin,到了(幾乎靜止)才顯示提示
    enum RampKind { None, A, B }
    RampKind ramp;
    float rampStart, rampLen, rampMin;
    bool rampDone;
    readonly List<GuideScript> createdScripts = new List<GuideScript>();

    void Reset()
    {
#if UNITY_EDITOR
        if (font == null) font = UnityEditor.AssetDatabase.LoadAssetAtPath<TMP_FontAsset>(FontPath);
#endif
    }

    void OnValidate()
    {
        escapeDistanceInfo = EscapeDistance;
        if (launcher == null) launcher = FindFirstObjectByType<AntLauncher>();
        float reach = PieReach();
        pieReachInfo = reach;
        if (float.IsNaN(reach)) { rangeCheckInfo = "找不到 AntLauncher 或標靶,沒辦法算"; return; }
        var warn = new System.Collections.Generic.List<string>();
        if (EscapeDistance >= reach) warn.Add($"逃開距離 {EscapeDistance:F2} ≥ 打得到 {reach:F2},回到 A 段可能打不到");
        if (aRangeDistance > reach) warn.Add($"標靶出現距離 {aRangeDistance:F2} > 打得到 {reach:F2},標靶出現時還打不到");
        if (aMinDistance > reach) warn.Add($"天敵停下距離 {aMinDistance:F2} > 打得到 {reach:F2}");
        rangeCheckInfo = warn.Count == 0
            ? $"OK:全力打得到標靶 {reach:F2}(逃開 {EscapeDistance:F2}、標靶出現 {aRangeDistance:F2}、停下 {aMinDistance:F2})"
            : "⚠ " + string.Join(";", warn);
    }

    // 全力噴射(力道 1、舌頭全長)時,打得到標靶中心的天敵最遠距離(水平,世界)。
    // 用 AntLauncher.PredictLaunch(含舌頭長度與補速度),掃頭的仰角 -30°~60°;頭比腳高 rangeCheckHeadHeight,標靶在天敵腳上 heightAboveFeet、往玩家移 towardViewer
    float PieReach()
    {
        var pie = FindFirstObjectByType<HeronTargetPie>();
        if (launcher == null || pie == null || launcher.aimHead == null) return float.NaN;
        Transform head = launcher.aimHead;
        Vector3 flat = Vector3.ProjectOnPlane(head.forward, Vector3.up);
        if (flat.sqrMagnitude < 1e-6f) flat = Vector3.forward;
        flat.Normalize();
        Vector3 side = Vector3.Cross(Vector3.up, flat);
        float g = launcher.gravity, best = float.NaN;
        for (float pitch = -30f; pitch <= 60f; pitch += 1f)
        {
            Vector3 f = Quaternion.AngleAxis(-pitch, side) * flat;
            if (!launcher.PredictLaunch(f, 1f, out Vector3 o, out Vector3 v, out _, out _, out _)) return float.NaN;
            float oy = o.y - head.position.y + rangeCheckHeadHeight;   // 噴出點離腳的高度
            Vector3 oh = o - head.position; oh.y = 0f;
            float d0 = Vector3.Dot(oh, flat);
            float vh = new Vector3(v.x, 0f, v.z).magnitude;
            float disc = v.y * v.y + 2f * g * (oy - pie.heightAboveFeet);
            if (disc < 0f) continue;
            float d = d0 + vh * (v.y + Mathf.Sqrt(disc)) / g + pie.towardViewer;
            if (float.IsNaN(best) || d > best) best = d;
        }
        return best;
    }

    void Awake()
    {
#if UNITY_EDITOR
        if (font == null) font = UnityEditor.AssetDatabase.LoadAssetAtPath<TMP_FontAsset>(FontPath);
#endif
        if (heron == null) heron = FindFirstObjectByType<HeronThreat>();
        if (aimHint == null) aimHint = FindFirstObjectByType<HeronAimHint>();
        if (heron != null)
        {
            if (hitVolume == null) hitVolume = heron.GetComponent<AntHitVolume>();
            if (suppressor == null) suppressor = heron.GetComponent<HeronSuppressor>();
        }
        if (expansion == null) expansion = FindFirstObjectByType<ExpansionInput>();
        if (shootMode == null) shootMode = FindFirstObjectByType<AntShootMode>();
        if (launcher == null) launcher = FindFirstObjectByType<AntLauncher>();
        if (shootToggle == null) shootToggle = FindFirstObjectByType<GuideShootToggle>();
        loco = playerFeet != null ? playerFeet.GetComponent<LizardLocomotion>() : null;
        if (loco == null) loco = FindFirstObjectByType<LizardLocomotion>();
        if (playerFeet == null && loco != null) playerFeet = loco.transform;
    }

    void OnEnable()
    {
        HeronThreat.OnBiteWindup += OnBiteWindup;
        HeronThreat.OnBiteBlocked += OnBiteBlocked;
        HeronThreat.OnBeakHit += OnBeakHit;
        HeronThreat.OnBiteMissed += OnBiteMissed;
        HeronThreat.OnBiteFinished += OnBiteFinished;
        HeronThreat.OnStopToBite += OnStopToBite;
        if (hitVolume != null) hitVolume.AntHit += OnAntHit;
    }

    void OnDisable()
    {
        HeronThreat.OnBiteWindup -= OnBiteWindup;
        HeronThreat.OnBiteBlocked -= OnBiteBlocked;
        HeronThreat.OnBeakHit -= OnBeakHit;
        HeronThreat.OnBiteMissed -= OnBiteMissed;
        HeronThreat.OnBiteFinished -= OnBiteFinished;
        HeronThreat.OnStopToBite -= OnStopToBite;
        if (hitVolume != null) hitVolume.AntHit -= OnAntHit;
    }

    void OnDestroy()
    {
        foreach (var s in createdScripts) if (s != null) Destroy(s);
    }

    void Start()
    {
        if (heron == null) { Debug.LogError("[HeronLevel] 找不到 HeronThreat,天敵關不會開始。", this); enabled = false; return; }
        if (triggerZone == null && nearTriggerRadius <= 0f) Debug.LogWarning("[HeronLevel] 沒有觸發範圍,也沒有靠近實驗室的保險,天敵關不會開始。", this);
        if (windowZones == null || windowZones.Length == 0) Debug.LogWarning("[HeronLevel] 沒有指定窗戶範圍,永遠不會過關。", this);
        if (heronStart != null) heron.SetHome(heronStart.position, heronStart.rotation);
        if (font != null) font.TryAddCharacters(speaker + warningLine + targetLine + filledLine + windupLine + blockedLine + tooCloseLine, out _);
        OnValidate();
        if (rangeCheckInfo != null && rangeCheckInfo.StartsWith("⚠")) Debug.LogWarning("[HeronLevel] " + rangeCheckInfo, this);

        // 天敵:一開始就打開、站在原位看得到、不自己出發;天敵關的規則交給這裡
        heron.heronEnabled = true;
        heron.useTimer = false;
        heron.requireZone = false;
        heron.retreatWhenPlayerLeaves = false;
        heron.hideWhenIdle = false;
        heron.fleeOnStun = false;
        heron.bitesToGiveUp = int.MaxValue;
        heron.caughtEndsRound = false;
        heron.chaseSpeed = chaseSpeed;
        heron.useChaseSpeed = true;
        heron.heronTimeScale = 1f;
        // 螞蟻黏滿停住、減速:天敵關裡不用(只關不刪)
        if (suppressor != null) suppressor.enabled = false;
        if (hitVolume != null) hitVolume.maxStuck = int.MaxValue;
        // 膨脹衰退只在天敵關裡開
        if (expansion != null) expansion.useDecay = false;

        Hp = maxHp;
        Log($"待命:天敵站在 {heron.transform.position:F2},等玩家進觸發範圍(逃開距離 {EscapeDistance:F2} m)");
    }

    void Update()
    {
        if (loco != null)
        {
            bool lockFace = faceLockInDefense && CurrentPhase == Phase.BChase;
            loco.TurnBlockedBy = lockFace ? "膨脹防禦中,強制面向天敵"
                : blockTurnWhileAttacked && InLevel && heron != null && heron.CurrentState == HeronThreat.State.Attack ? "天敵準備啄/正在啄" : null;
            if (lockFace) TickFaceLock();
        }
        TickRamp();
        switch (CurrentPhase)
        {
            case Phase.Idle:
                if (PlayerTriggered()) BeginLevel();
                break;

            case Phase.ABuffer:
                if (Time.time >= phaseEndTime) EnterA();
                break;

            case Phase.AApproach:
                if (FlatDistance() <= aRangeDistance) EnterATarget();
                break;

            case Phase.ATarget:
                TickTargetSpeedUp();
                TickStrafe();
                if (tooCloseDistance > 0f && FlatDistance() <= tooCloseDistance)
                {
                    Log($"天敵逼近到 {FlatDistance():F2}(≤ {tooCloseDistance:F2}),標靶 {Hits}/{HitsToFill} 沒填滿,直接進膨脹防禦");
                    EnterB();
                    Say(tooCloseLine);
                    break;
                }
                if (Time.time >= phaseEndTime)
                {
                    Log($"標靶時間到,沒填滿({Hits}/{HitsToFill})");
                    EnterB();
                    if (noShootInDefense) Say(tooCloseLine);
                }
                break;

            case Phase.ARecoil:
            {
                if (betweenLineAt > 0f && Time.time >= betweenLineAt)
                {
                    betweenLineAt = 0f;
                    Say(betweenLine, betweenLineSeconds);
                    Log($"兩次攻擊中間:字幕「{betweenLine}」,路線箭頭指向實驗室窗戶");
                }
                if (repositioning)
                {
                    // 先退到噴射打不到的距離,到了才開始第二次遭遇
                    if (heron.RecoilArrived || Time.time - repositionStart >= returnRepositionMaxSeconds)
                    {
                        repositioning = false;
                        Log($"天敵{(heron.RecoilArrived ? "退到" : "退不到,停在")}離玩家 {FlatDistance():F2},開始走過來(第 {DefendCount + 1} 次遭遇)");
                        // 真的要走過來了才轉向、說「天敵來了」(退開途中說會對不上)
                        if (faceHeronOnAppear) FaceHeronAlways("天敵回來");
                        Say(againLine);
                        EnterA();
                    }
                    break;
                }
                float waited = Time.time - recoilStartTime;
                float nearLab = LabDistance();
                bool byLab = returnNearLabDistance > 0f && waited >= returnMinSeconds && nearLab <= returnNearLabDistance;
                if (byLab || Time.time >= phaseEndTime)
                {
                    Log(byLab ? $"玩家走到實驗室附近(離室內範圍 {nearLab:F2} ≤ {returnNearLabDistance:F2}),等了 {waited:F1} 秒,天敵回來(第 {DefendCount + 1} 次遭遇)"
                              : $"等了 {waited:F1} 秒(玩家離實驗室 {nearLab:F2}),天敵回來(第 {DefendCount + 1} 次遭遇)");
                    if (returnFromDistance > 0f && FlatDistance() < returnFromDistance)
                    {
                        Vector3 to = ReturnFromTarget();
                        repositioning = true;
                        repositionStart = Time.time;
                        heron.painAfterRecoilArrived = true;
                        heron.BeginRecoil(to);   // 還在吃痛,邊退邊甩
                        Log($"天敵離玩家只有 {FlatDistance():F2},吃痛退到 {returnFromDistance:F2}(噴射打不到)→ {to:F2},再走過來");
                    }
                    else
                    {
                        if (faceHeronOnAppear) FaceHeronAlways("天敵回來");
                        Say(againLine);
                        EnterA();
                    }
                }
                break;
            }

            case Phase.AWindow:
                if (PlayerAtWindow(out string which)) { Pass(which); break; }
                if (Time.time >= phaseEndTime)
                {
                    Log("窗戶倒數到了,沒到窗戶");
                    EnterB();
                }
                break;

            case Phase.BChase:
                LogWindupExpansion();
                // 撲出去(或被擋下撞開)了:不再慢動作,用撲咬速度
                if (biteSlow && slowRamp && heron.CurrentBitePhase != HeronThreat.BitePhase.Windup && heron.CurrentBitePhase != HeronThreat.BitePhase.Waiting)
                {
                    if (ramp == RampKind.B) CancelRamp();
                    heron.heronTimeScale = bStrikeScale;
                }
                float d = FlatDistance();
                // 先等天敵追進逃開距離內(追上了),之後再拉開才算逃開。
                // 否則 A 段最近停在 aMinDistance(4 m)> 逃開距離(3.6 m)時,B 段一開始就算逃開,天敵永遠不會攻擊
                if (!escapeArmed)
                {
                    if (d <= EscapeDistance)
                    {
                        escapeArmed = true;
                        Log($"天敵追上來(距離 {d:F2} ≤ {EscapeDistance:F2}),之後拉開到 > {EscapeDistance:F2} 才算逃開");
                    }
                    break;
                }
                if (d > EscapeDistance)
                {
                    Log($"逃開(距離 {d:F2} > {EscapeDistance:F2})");
                    EndBiteSlow();
                    SetExpansionBlocked(true);
                    EnterA();
                }
                break;
        }
    }

    // ================= 流程 =================

    void BeginLevel()
    {
        Log("觸發,天敵關開始");
        GuideEvents.Raise("heron_level_start");
        foreach (var s in hideSubtitles) if (s != null) s.SetSuppressed(true);
        if (expansion != null) expansion.useDecay = true;
        SetExpansionBlocked(true);
        HideShootButton(true);
        Hp = maxHp;
        targetRounds = 0;
        DefendCount = 0;
        EnterBuffer();
    }

    // 緩衝:天敵停在原地、轉頭盯著玩家(只走近不咬 + 停下距離無限大 = 原地轉身)
    void EnterBuffer()
    {
        SetPhase(Phase.ABuffer);
        CancelRamp();
        heron.heronTimeScale = 1f;
        heron.approachOnly = true;
        heron.holdDistance = float.MaxValue;
        heron.windupRealSeconds = 0f;
        heron.painSecondsAfterBite = 0f;
        if (heron.CurrentState != HeronThreat.State.Approach) heron.BeginApproach();
        phaseEndTime = Time.time + bufferSeconds;
        Say(warningLine);
        if (faceHeronOnAppear) FaceHeronAlways("天敵出現");
        Log($"緩衝:天敵停在原地盯著玩家 {bufferSeconds:F1} 秒(距離 {FlatDistance():F2} m)");
    }

    void EnterA()
    {
        SetPhase(Phase.AApproach);
        CancelRamp();
        heron.heronTimeScale = 1f;
        heron.approachOnly = true;
        heron.painAfterRecoilArrived = false;
        heron.holdDistance = aMinDistance;
        heron.windupRealSeconds = 0f;
        heron.painSecondsAfterBite = 0f;
        if (heron.CurrentState == HeronThreat.State.Attack) heron.CancelAttackToApproach();
        else if (heron.CurrentState != HeronThreat.State.Approach) heron.BeginApproach();
        Log($"A 段開始:天敵用追人速度 {chaseSpeed:F2} m/s 走過來,到 {aRangeDistance:F1} m 進慢動作(現在 {FlatDistance():F2} m)");
        if (FlatDistance() <= aRangeDistance) EnterATarget();
    }

    void EnterATarget()
    {
        SetPhase(Phase.ATarget);
        speedingUp = false;
        strafing = false;
        heron.chaseSpeed = chaseSpeed;
        float still = targetRounds == 0 ? firstTargetSeconds : laterTargetSeconds;
        targetRounds++;
        if (!ShootInChase) Hits = 0;   // 一直可以噴時,追人時打中的數量保留下來
        SetShoot(true);
        if (slowRamp)
        {
            // 越來越慢,aRampSeconds 後幾乎靜止,靜止後再倒數 still 秒;提示在靜止時才出現
            TargetSecondsTotal = aRampSeconds + still;
            phaseEndTime = Time.time + TargetSecondsTotal;
            StartRamp(RampKind.A, aRampSeconds, CurSlowScale);
            Log($"A 段:標靶出現、噴射模式,{aRampSeconds:F1} 秒內慢到 x{CurSlowScale:F3},之後幾乎靜止 {still:F0} 秒(距離 {FlatDistance():F2} m)");
        }
        else
        {
            heron.heronTimeScale = CurSlowScale;
            TargetSecondsTotal = still;
            phaseEndTime = Time.time + TargetSecondsTotal;
            Say(targetLine);
            Log($"A 段:慢動作 x{CurSlowScale:F2}、標靶出現、噴射模式,倒數 {TargetSecondsTotal:F0} 秒(距離 {FlatDistance():F2} m)");
        }
    }

    void OnAntHit(Vector3 point)
    {
        if (!TargetActive) return;
        Hits++;
        if (CurrentPhase == Phase.ATarget && !strafing && DefendCount >= strafeFromDefendCount && strafeAmplitude > 0f)
        {
            strafing = true;
            strafePhase = 0f;
            strafeLastAngle = 0f;
            Log($"第 {DefendCount + 1} 次遭遇,天敵被打中,開始繞著玩家左右移動(±{strafeAmplitude:F2},{strafeCycleSeconds:F1} 秒一個來回)");
        }
        Log($"標靶 {Hits}/{HitsToFill}");
        if (Hits >= HitsToFill) Filled();
    }

    void Filled()
    {
        Defended("標靶填滿", filledLine);
    }

    // 成功防禦(標靶填滿 / 膨脹擋下):天敵吃痛跑到退開目標、暫時不攻擊,玩家 windowSeconds 秒內進實驗室就過關,沒進去天敵再追過來(B)
    public bool LastDefendWasFill { get; private set; }

    bool speedingUp;
    float speedUpFrom, speedUpStart;
    float recoilStartTime;
    float betweenLineAt;   // > 0 = 這個時間點說 betweenLine(ARecoil 中)

    /// 天敵正在(或準備)走過來攻擊:緩衝、走近、標靶、追人。畫面上的天敵方向箭頭只在這時出現
    public bool HeronComing => CurrentPhase == Phase.ABuffer || CurrentPhase == Phase.AApproach
        || CurrentPhase == Phase.ATarget || CurrentPhase == Phase.BChase;

    /// 天敵退開、該爬進實驗室的時候(兩次攻擊中間、開窗戶倒數):路線箭頭只在這時出現
    public bool ClimbTime => CurrentPhase == Phase.ARecoil || CurrentPhase == Phase.AWindow;
    bool repositioning;
    float repositionStart;
    bool strafing;
    float strafePhase, strafeLastAngle;   // strafeLastAngle:上一幀的側移量(世界)

    // 第二次遭遇起:天敵繞著玩家左右移動(真實時間),標靶跟著天敵。只改水平位置,高度交給天敵自己貼地
    void TickStrafe()
    {
        if (!strafing) return;
        Vector3 center = HeadPos;
        Vector3 hp = heron.transform.position;
        Vector3 d = hp - center; d.y = 0f;
        float dist = d.magnitude;
        if (dist < 0.3f) return;
        strafePhase += Time.unscaledDeltaTime * Mathf.PI * 2f / strafeCycleSeconds;
        // 往側邊直線位移(不用角度:距離變近時角度會暴衝);離玩家距離由天敵自己的走近控制
        float offset = strafeAmplitude * Mathf.Sin(strafePhase);
        float delta = offset - strafeLastAngle;
        Vector3 tangent = Vector3.Cross(Vector3.up, d / dist);
        Vector3 moved = hp + tangent * delta;
        Vector3 nd = moved - center; nd.y = 0f;
        nd = nd.normalized * dist;   // 繞著玩家走,保持原本距離
        Vector3 target = new Vector3(center.x + nd.x, hp.y, center.z + nd.z);
        strafeLastAngle = offset;
        // 前面有牆/高坎就不移(不穿牆)
        if (GroundAt(target, hp.y, out Vector3 g, out float ny) && ny >= 0.6f && Mathf.Abs(g.y - hp.y) <= 0.15f)
            heron.transform.position = new Vector3(target.x, g.y, target.z);
    }

    // 玩家離實驗室室內範圍多遠(水平,世界);沒設定 = 無限遠
    float LabDistance()
    {
        if (labInsideZone == null || playerFeet == null) return float.MaxValue;
        var box = labInsideZone.GetComponent<BoxCollider>();
        Vector3 p = playerFeet.position;
        if (box == null) { Vector3 d0 = labInsideZone.transform.position - p; d0.y = 0f; return d0.magnitude; }
        Vector3 c = box.ClosestPoint(new Vector3(p.x, box.bounds.center.y, p.z));
        c.y = p.y;
        return Vector3.Distance(c, p);
    }

    // 第二次遭遇起用另一組慢動作倍率
    float CurSlowScale => DefendCount >= 1 && laterSlowScale > 0f ? laterSlowScale : aSlowScale;
    float CurSpeedUpScale => DefendCount >= 1 && laterSpeedUpScale > 0f ? laterSpeedUpScale : aSpeedUpScale;

    // 標靶段:打中 aSpeedUpAfterHits 格之後,天敵從幾乎靜止逐漸加快到 aSpeedUpScale(看得出在動)
    void TickTargetSpeedUp()
    {
        if (aSpeedUpAfterHits <= 0 || Hits < aSpeedUpAfterHits) return;
        if (!speedingUp)
        {
            speedingUp = true;
            CancelRamp();
            speedUpFrom = heron.heronTimeScale;
            speedUpStart = Time.time;
            if (aPressDistance > 0f)
            {
                heron.holdDistance = aPressDistance;
                heron.chaseSpeed = chaseSpeed * aPressSpeedMul;
            }
            Log($"標靶打中 {Hits} 格,天敵從 x{speedUpFrom:F3} 在 {aSpeedUpSeconds:F1} 秒內加快到 x{CurSpeedUpScale:F2}"
                + (aPressDistance > 0f ? $",用 {aPressSpeedMul:F1} 倍追人速度逼近到 {aPressDistance:F2}" : ""));
        }
        float u = Mathf.Clamp01((Time.time - speedUpStart) / aSpeedUpSeconds);
        heron.heronTimeScale = Mathf.Lerp(speedUpFrom, CurSpeedUpScale, Mathf.SmoothStep(0f, 1f, u));
    }

    void Defended(string why, string line)
    {
        LastDefendWasFill = why == "標靶填滿";
        bool fromChase = CurrentPhase == Phase.BChase;
        DefendCount++;
        bool openWindow = DefendCount >= defendsToOpenWindow;
        SetPhase(openWindow ? Phase.AWindow : Phase.ARecoil);
        if (!ShootInChase) SetShoot(false);
        CancelRamp();
        biteSlow = false;
        heron.heronTimeScale = 1f;
        SetExpansionBlocked(true);
        Hits = 0;
        Vector3 target = !openWindow && nearRecoilBeforeWindow ? NearRecoilTarget()
            : (recoilTarget != null ? recoilTarget.position : heron.transform.position);
        heron.BeginRecoil(target);
        heron.painAfterRecoilArrived = !openWindow && painWhileWaitingReturn;
        phaseEndTime = Time.time + (openWindow ? windowSeconds : returnAfterSeconds);
        recoilStartTime = Time.time;
        repositioning = false;
        strafing = false;
        heron.chaseSpeed = chaseSpeed;
        if (!string.IsNullOrEmpty(line)) Say(line);
        betweenLineAt = !openWindow && !string.IsNullOrWhiteSpace(betweenLine) ? Time.time + betweenLineDelay : 0f;
        if (openWindow) Log($"成功防禦({why}{(fromChase ? ",追人中" : "")},第 {DefendCount} 次)!天敵吃痛退開到 {target:F2},暫時不攻擊,窗戶倒數 {windowSeconds:F0} 秒");
        else Log($"成功防禦({why}{(fromChase ? ",追人中" : "")},第 {DefendCount}/{defendsToOpenWindow} 次)!天敵吃痛退開到 {target:F2},玩家走到實驗室附近(≤ {returnNearLabDistance:F2})或 {returnAfterSeconds:F1} 秒後回來(至少 {returnMinSeconds:F1} 秒)");
    }

    void EnterB()
    {
        SetPhase(Phase.BChase);
        escapeArmed = false;
        strafing = false;
        heron.chaseSpeed = chaseSpeed;
        SetShoot(ShootInChase);
        CancelRamp();
        heron.heronTimeScale = 1f;
        heron.approachOnly = false;
        heron.windupRealSeconds = slowRamp ? bRampSeconds + bStillSeconds : bWindupRealSeconds;
        // 往後縮的姿勢跟著天敵時間:越來越慢那段縮大部分,幾乎靜止那段慢慢縮到底,撲出去前剛好縮滿
        heron.windupPoseHeronSeconds = slowRamp ? RampHeronSeconds(bRampSeconds, bSlowScale) + bStillSeconds * bSlowScale : 0f;
        heron.painSecondsAfterBite = painSeconds;
        if (heron.CurrentState != HeronThreat.State.Approach && heron.CurrentState != HeronThreat.State.Attack) heron.BeginApproach();
        SetExpansionBlocked(true);
        Log($"B 段開始:天敵從 {heron.transform.position:F2} 用追人速度追過來(距離 {FlatDistance():F2} m,逃開要 > {EscapeDistance:F2} m)");
    }

    void OnBiteWindup()
    {
        if (CurrentPhase != Phase.BChase) return;
        biteSlow = true;
        SetExpansionBlocked(false);
        if (slowRamp)
        {
            StartRamp(RampKind.B, bRampSeconds, bSlowScale);
            Log($"B 段:預告開始,{bRampSeconds:F1} 秒內慢到 x{bSlowScale:F3},之後幾乎靜止 {bStillSeconds:F1} 秒,允許膨脹 {bRampSeconds + bStillSeconds:F1} 秒");
        }
        else
        {
            heron.heronTimeScale = bSlowScale;
            Say(windupLine);
            Log($"B 段:預告開始,慢動作 x{bSlowScale:F2},允許膨脹 {bWindupRealSeconds:F1} 秒");
        }
    }

    void OnBiteBlocked()
    {
        if (CurrentPhase != Phase.BChase) return;
        SetExpansionBlocked(true);
        Say(blockedLine);
        Log("膨脹成功,天敵咬不下去");
        blockedThisBite = true;
        if (knockbackOnBlock) StartKnockback(heron.staggerSeconds);
    }

    void OnBeakHit()
    {
        if (CurrentPhase != Phase.BChase) return;
        SetExpansionBlocked(true);
        Hp = Mathf.Max(0, Hp - 1);
        Log($"膨脹失敗,被戳,扣血,剩 {Hp}");
        if (knockbackOnHit) StartKnockback(0f);
        if (Hp <= 0) Die();
    }

    // 往後彈開:等天敵的嘴撲到最前面(撞開動作的前 StaggerLungePart)那一刻,沿天敵面向的水平方向用 CharacterController 推開(會被牆擋住),加一點小跳
    Coroutine knockback;
    void StartKnockback(float lungeHeronSeconds)
    {
        if (playerFeet == null || knockbackMeters <= 0f) return;
        var cc = playerFeet.GetComponent<CharacterController>();
        if (cc == null) return;
        if (knockback != null) StopCoroutine(knockback);
        // 擋下後天敵恢復撲咬速度(B Strike Scale),不是預告時的慢動作
        float delay = lungeHeronSeconds * HeronThreat.StaggerLungePart / Mathf.Max(0.001f, slowRamp ? bStrikeScale : heron.heronTimeScale);
        knockback = StartCoroutine(KnockbackRoutine(cc, delay));
    }

    System.Collections.IEnumerator KnockbackRoutine(CharacterController cc, float delay)
    {
        if (delay > 0f) yield return new WaitForSeconds(delay);
        // 方向 = 天敵面向的方向(天敵正對玩家啄下來 → 玩家往天敵前方被推開)。
        // 不用「天敵位置 → 玩家位置」:撲咬時天敵身體離玩家只有十幾公分,位置前後一顛倒就會被推向天敵
        Vector3 dir = heron.FacingDirection; dir.y = 0f;
        if (dir.sqrMagnitude < 1e-8f) { dir = playerFeet.position - heron.transform.position; dir.y = 0f; }
        dir.Normalize();
        float scale = heron.player != null ? heron.player.lossyScale.x : playerFeet.lossyScale.x;   // 真實公尺 → 世界
        float dist = knockbackMeters * scale, hop = knockbackHopMeters * scale;
        Log($"被啄,往後彈開 {knockbackMeters:F2} m(真實)");
        float u = 0f, lastEase = 0f, lastHop = 0f;
        while (u < 1f)
        {
            u = Mathf.Min(1f, u + Time.deltaTime / knockbackSeconds);
            float ease = 1f - (1f - u) * (1f - u);           // 一開始快、後面慢
            float h = hop * Mathf.Sin(u * Mathf.PI);
            if (cc != null && cc.enabled) cc.Move(dir * (dist * (ease - lastEase)) + Vector3.up * (h - lastHop));
            lastEase = ease; lastHop = h;
            yield return null;
        }
        knockback = null;
    }

    void OnBiteMissed()
    {
        if (CurrentPhase != Phase.BChase) return;
        SetExpansionBlocked(true);
        Log("膨脹不夠,但天敵咬空,不扣血");
    }

    bool blockedThisBite;

    void OnBiteFinished()
    {
        if (CurrentPhase != Phase.BChase) return;
        if (blockedThisBite && blockDefendsLikeFill)
        {
            blockedThisBite = false;
            Defended("膨脹擋下", null);   // 擋下那一刻已經說過 blockedLine
            return;
        }
        blockedThisBite = false;
        EndBiteSlow();
        Log($"這一口做完,恢復正常速度,天敵原地吃痛 {painSeconds:F1} 秒(距離 {FlatDistance():F2} m)");
    }

    void EndBiteSlow()
    {
        if (!biteSlow) return;
        biteSlow = false;
        if (ramp == RampKind.B) CancelRamp();
        heron.heronTimeScale = 1f;
    }

    void Pass(string which)
    {
        SetPhase(Phase.Passed);
        Log($"過關(到了{which})");
        GuideEvents.Raise("heron_level_passed");
        EndLevel();
    }

    void Die()
    {
        SetPhase(Phase.Dead);
        Log($"血量歸零重來:{restartDelay:F1} 秒後重新載入,從「{restartCheckpoint}」開始");
        GuideEvents.Raise("heron_level_dead");
        EndLevel();
        heron.approachOnly = true;   // 不再咬
        Invoke(nameof(Restart), restartDelay);
    }

    void Restart()
    {
        string path = UnityEngine.SceneManagement.SceneManager.GetActiveScene().path;
        if (!GuideSceneTransition.CanLoad(path)) { Debug.LogWarning($"[HeronLevel] {path} 不在 App 裡,無法重新載入", this); return; }
        GameProgress.PendingCheckpoint = restartCheckpoint;
        StartCoroutine(GuideSceneTransition.FadeOutAndLoad(path));
    }

    // 膨脹、噴射恢復平常規則,字幕恢復
    void EndLevel()
    {
        EndBiteSlow();
        CancelRamp();
        heron.heronTimeScale = 1f;
        heron.windupRealSeconds = 0f;
        heron.windupPoseHeronSeconds = 0f;
        SetShoot(false);
        HideShootButton(false);
        SetExpansionBlocked(false);
        if (expansion != null) expansion.useDecay = false;
        foreach (var s in hideSubtitles) if (s != null) s.SetSuppressed(false);
        if (lineRunner != null) lineRunner.Stop();
    }

    // ================= 慢動作越來越慢 =================

    void StartRamp(RampKind kind, float seconds, float min)
    {
        ramp = kind;
        rampStart = Time.time;
        rampLen = seconds;
        rampMin = min;
        rampDone = false;
        if (seconds <= 0f) TickRamp();
    }

    void CancelRamp()
    {
        ramp = RampKind.None;
        rampDone = false;
    }

    // 倍率 = min + (1 - min) × (1 - u)²:一開始降得快、越接近靜止降得越慢
    static float RampScale(float u, float min) => min + (1f - min) * (1f - u) * (1f - u);
    // 這段 ramp 期間天敵時間總共走多少秒(上面那條曲線的積分)
    static float RampHeronSeconds(float seconds, float min) => seconds * (min + (1f - min) / 3f);

    void TickRamp()
    {
        if (ramp == RampKind.None || rampDone) return;
        float u = rampLen > 0f ? Mathf.Clamp01((Time.time - rampStart) / rampLen) : 1f;
        heron.heronTimeScale = RampScale(u, rampMin);
        if (u < 1f) return;
        rampDone = true;
        if (ramp == RampKind.A)
        {
            bool intro = aimHint != null && aimHint.IntroShowing;
            if (!intro) Say(targetLine, Mathf.Max(lineSeconds, phaseEndTime - Time.time));
            Log($"A 段:幾乎靜止(x{rampMin:F3}),{(intro ? "教學提示顯示中,不換字幕" : $"提示「{targetLine}」")},剩 {phaseEndTime - Time.time:F1} 秒");
            FaceHeron("A 段幾乎靜止");
        }
        else if (ramp == RampKind.B)
        {
            Say(windupLine, bStillSeconds);
            Log($"B 段:幾乎靜止(x{rampMin:F3}),提示「{windupLine}」,撐 {bStillSeconds:F1} 秒後判定");
        }
    }

    void OnStopToBite()
    {
        if (CurrentPhase != Phase.BChase) return;
        FaceHeron("B 段天敵停下準備咬");
    }

    void FaceHeron(string why)
    {
        if (!faceHeronWhenStopped) return;
        FaceHeronAlways(why);
    }

    // 膨脹防禦中:天敵偏離視線正前方超過 deadzone 就把視角轉回來(最快 faceLockDegPerSecond)
    void TickFaceLock()
    {
        if (loco == null || heron == null) return;
        float a = loco.AngleToFace(heron.transform.position);
        float over = Mathf.Abs(a) - faceLockDeadzone;
        if (over <= 0f) return;
        loco.NudgeView(Mathf.Sign(a) * Mathf.Min(over, faceLockDegPerSecond * Time.unscaledDeltaTime));
    }

    void FaceHeronAlways(string why)
    {
        if (loco == null) return;
        if (loco.TurnToFace(heron.transform.position, faceTurnSeconds, faceMinAngle))
            Log($"{why}:玩家轉向天敵({faceTurnSeconds:F1} 秒)");
    }

    float nextWindupLog;

    // 預告期間每 windupLogInterval 秒一行:膨脹到底被什麼壓住(只是紀錄,不影響行為)
    void LogWindupExpansion()
    {
        if (!logWindupExpansion || expansion == null) return;
        if (heron.CurrentState != HeronThreat.State.Attack || heron.CurrentBitePhase != HeronThreat.BitePhase.Windup) return;
        if (Time.time < nextWindupLog) return;
        nextWindupLog = Time.time + windupLogInterval;
        float ex = Mathf.Clamp01(Mathf.InverseLerp(1f, expansion.maxScale, expansion.scale));
        string why = expansion.BlockReason;
        Log($"預告膨脹紀錄:進度 {heron.WindupProgress01:F2} 膨脹 {ex:F2} 手勢 {expansion.gestureT:F2}(距離 {expansion.distanceT:F2} 手肘 {expansion.elbowT:F2})"
            + (heron.ExpandLocked ? " | 上一口擋下後還沒收手(不算)" : "")
            + (string.IsNullOrEmpty(why) ? "" : " | 壓住:" + why));
    }

    // ================= 小工具 =================

    void SetPhase(Phase p)
    {
        CurrentPhase = p;
    }

    void SetExpansionBlocked(bool on)
    {
        if (expansion != null) expansion.expansionBlocked = on;
    }

    void SetShoot(bool on)
    {
        if (shootMode != null) shootMode.editorHoldShoot = on;
    }

    void HideShootButton(bool hide)
    {
        if (shootToggle == null) return;
        if (hide)
        {
            shootButtonWasActive = shootToggle.button != null && shootToggle.button.gameObject.activeSelf;
            savedShootState = shootMode != null && shootMode.editorHoldShoot;
            shootToggle.enabled = false;   // OnDisable 會把噴射關掉
            if (shootToggle.button != null) shootToggle.button.gameObject.SetActive(false);
        }
        else
        {
            shootToggle.enabled = true;
            if (shootToggle.button != null) shootToggle.button.gameObject.SetActive(shootButtonWasActive);
            if (shootMode != null) shootMode.editorHoldShoot = false;   // 結束後一律回到吃螞蟻
        }
    }

    Vector3 HeadPos => heron.player != null ? heron.player.position : (playerFeet != null ? playerFeet.position : Vector3.zero);

    // 第二次遭遇前退開的位置:從玩家往天敵現在的方向、離玩家 returnFromDistance;那邊不好走就左右各試 30°、60°
    // 空曠點:離玩家 [minDist, minDist + openSpotExtraRange] 之間,方向最接近天敵現在所在方向的那個;都沒有就回傳 false
    bool PickOpenSpot(float minDist, out Vector3 spot)
    {
        spot = Vector3.zero;
        if (openSpots == null || openSpots.Length == 0) return false;
        Vector3 center = HeadPos;
        Vector3 dir = heron.transform.position - center; dir.y = 0f;
        float best = float.MaxValue;
        bool found = false;
        foreach (var t in openSpots)
        {
            if (t == null) continue;
            Vector3 d = t.position - center; d.y = 0f;
            float dist = d.magnitude;
            if (dist < minDist || dist > minDist + openSpotExtraRange) continue;
            float ang = dir.sqrMagnitude > 1e-6f ? Vector3.Angle(dir, d) : 0f;
            float score = ang + (dist - minDist) * 20f;   // 方向接近優先,其次不要太遠
            if (score < best) { best = score; spot = t.position; found = true; }
        }
        return found;
    }

    Vector3 ReturnFromTarget()
    {
        if (PickOpenSpot(returnFromDistance, out Vector3 open)) { Log($"退到空曠點 {open:F2}"); return open; }
        Vector3 center = HeadPos; center.y = heron.transform.position.y;
        Vector3 dir = heron.transform.position - center; dir.y = 0f;
        if (dir.sqrMagnitude < 1e-6f) dir = -heron.FacingDirection;
        dir.Normalize();
        float y0 = heron.transform.position.y;
        foreach (float a in new[] { 0f, 30f, -30f, 60f, -60f })
        {
            Vector3 p = center + Quaternion.Euler(0f, a, 0f) * dir * returnFromDistance;
            if (!GroundAt(p, y0, out Vector3 g, out float ny)) continue;
            if (ny < 0.6f || Mathf.Abs(g.y - y0) > 0.3f) continue;
            return g;
        }
        return center + dir * returnFromDistance;
    }

    // 原地附近往旁邊閃開:繞著玩家轉 ±nearRecoilSideDegrees 度、離玩家 aMinDistance。
    // 兩邊都試,選地面高度跟天敵差不多、坡度可以走的那邊;都不行就直接往後退到 aMinDistance。
    Vector3 NearRecoilTarget()
    {
        float r = nearRecoilDistance > 0f ? nearRecoilDistance : aMinDistance;
        if (PickOpenSpot(r, out Vector3 open)) { Log($"往旁邊閃開:空曠點 {open:F2}(離玩家 ≥ {r:F2})"); return open; }
        Vector3 center = HeadPos; center.y = heron.transform.position.y;
        Vector3 dir = heron.transform.position - center; dir.y = 0f;
        if (dir.sqrMagnitude < 1e-6f) dir = -heron.FacingDirection;
        dir.Normalize();
        float y0 = heron.transform.position.y;
        Vector3 best = center + dir * r;
        float bestScore = float.MaxValue;
        foreach (float sign in new[] { 1f, -1f, 0f })
        {
            Vector3 p = center + Quaternion.Euler(0f, sign * nearRecoilSideDegrees, 0f) * dir * r;
            if (!GroundAt(p, y0, out Vector3 g, out float ny)) continue;
            float dy = Mathf.Abs(g.y - y0);
            if (ny < 0.6f || dy > 0.3f) continue;
            float score = dy + (sign == 0f ? 1f : 0f);   // 優先往旁邊閃
            if (score < bestScore) { bestScore = score; best = g; }
        }
        Log($"往旁邊閃開:離玩家 {r:F2}、{(bestScore == float.MaxValue ? "兩邊都不好走,直接往後退" : "選地面高度最接近的那邊")} → {best:F2}");
        return best;
    }

    bool GroundAt(Vector3 p, float y0, out Vector3 ground, out float normalY)
    {
        ground = p; normalY = 0f;
        var hits = Physics.RaycastAll(new Vector3(p.x, y0 + 1f, p.z), Vector3.down, 3f, ~0, QueryTriggerInteraction.Ignore);
        float bestD = float.MaxValue;
        foreach (var h in hits)
        {
            if (h.collider.transform.IsChildOf(heron.transform)) continue;
            if (playerFeet != null && h.collider.transform.IsChildOf(playerFeet.root)) continue;
            if (h.distance < bestD) { bestD = h.distance; ground = h.point; normalY = h.normal.y; }
        }
        return bestD < float.MaxValue;
    }

    float FlatDistance()
    {
        Vector3 d = heron.transform.position - HeadPos;
        d.y = 0f;
        return d.magnitude;
    }

    bool PlayerTriggered()
    {
        if (triggerZone != null && (triggerZone.Contains(HeadPos) || (playerFeet != null && triggerZone.Contains(playerFeet.position)))) return true;
        if (nearTriggerRadius > 0f)
        {
            Vector3 d = HeadPos - nearTriggerPoint; d.y = 0f;
            if (d.magnitude <= nearTriggerRadius) { Log("玩家靠近實驗室(保險觸發)"); return true; }
        }
        return false;
    }

    bool PlayerAtWindow(out string which)
    {
        which = null;
        if (passOnlyWhenInside && labInsideZone != null)
        {
            if (playerFeet != null && labInsideZone.Contains(playerFeet.position)) { which = labInsideZone.name; return true; }
            return false;
        }
        if (windowZones == null) return false;
        foreach (var z in windowZones)
        {
            if (z == null) continue;
            if (z.Contains(HeadPos) || (playerFeet != null && z.Contains(playerFeet.position))) { which = z.name; return true; }
        }
        return false;
    }

    void Say(string line) => Say(line, lineSeconds);

    // 給瞄準提示等其他元件用:顯示一句台詞(主引導的位置,天敵關進行中才顯示)
    public void SayLine(string line, float seconds)
    {
        if (!InLevel) return;
        Say(line, seconds);
    }

    void Say(string line, float seconds)
    {
        if (lineRunner == null || string.IsNullOrWhiteSpace(line)) return;
        var script = ScriptableObject.CreateInstance<GuideScript>();
        script.name = "天敵關台詞(執行時產生)";
        script.defaultSpeaker = speaker;
        script.steps.Add(new GuideStep { note = "天敵關台詞", line = line, allowContinue = false, autoAdvanceSeconds = Mathf.Max(0.5f, seconds) });
        createdScripts.Add(script);
        lineRunner.script = script;
        lineRunner.startStepNumber = 1;
        lineRunner.Play();   // 新的一句直接蓋掉上一句
    }

    void Log(string msg)
    {
        Debug.Log($"[HeronLevel] t={Time.time:F1}s 天敵關:{msg}", this);
    }

    void OnDrawGizmosSelected()
    {
        if (nearTriggerRadius > 0f)
        {
            Gizmos.color = new Color(1f, 0.3f, 0.2f, 0.8f);
            Gizmos.DrawWireSphere(nearTriggerPoint, nearTriggerRadius);
        }
        if (recoilTarget != null)
        {
            Gizmos.color = new Color(0.3f, 0.7f, 1f, 0.9f);
            Gizmos.DrawWireSphere(recoilTarget.position, 0.15f);
        }
    }
}
