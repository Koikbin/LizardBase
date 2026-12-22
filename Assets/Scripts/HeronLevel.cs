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
    [Tooltip("2026-12-22:遭遇天敵時膨脹最多幾倍(蓋過 ExpansionInput.maxScale)。0 = 不改")]
    [Min(0f)] public float encounterMaxScale = 10f;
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
    [Tooltip("只在任務選單的這一關進行中天敵才會攻擊(MissionHub 的關卡 id,usb = 拿取 USB)。換到別關時天敵回原位待命。空的 = 不管哪一關都會觸發")]
    public string onlyDuringLevel = "usb";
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
    [Tooltip("勾選 = 舊行為:窗戶倒數到了還沒進實驗室,天敵再追過來攻擊(第 3、4 次…)。\n" +
             "2026-12-22 試玩:第二次防禦後玩家在爬牆,60 秒到了天敵又來,紅色箭頭一直出現、天敵出現超過兩次 → 預設關掉,改成定時提醒")]
    public bool attackAfterWindowTimeout = false;
    [Tooltip("天敵退開後,玩家還在實驗室外面:每隔這麼多秒(真實)提醒一次 Outside Lab Line。0 = 不提醒")]
    [Min(0f)] public float outsideLabRepeatSeconds = 15f;
    [TextArea(1, 2)] public string outsideLabLine = "從上面那個窗口爬進實驗室！";
    float nextOutsideLabLineAt;

    [Header("天敵不能進實驗室")]
    [Tooltip("勾選 = 天敵身體(根物件位置)不能進到實驗室室內範圍(往外多留 Lab Keep Out Meters)。2026-12-22 天敵穿過實驗室牆壁")]
    public bool keepHeronOutOfLab = true;
    [Tooltip("室內範圍往外多留幾公尺(世界)")]
    [Min(0f)] public float labKeepOutMeters = 0.35f;

    [Header("膨脹要面向天敵")]
    [Tooltip("膨脹防禦時,天敵要在玩家視線正前方幾度以內,膨脹才擋得住。0 = 不看方向(舊行為)")]
    [Range(0f, 180f)] public float requireFaceDegrees = 50f;
    [TextArea(1, 2)] public string faceHeronLine = "轉過來面向天敵，再膨脹！";
    float nextFaceLineAt;

    [Header("膨脹手勢示範＋倒數暫停(2026-12-22)")]
    [Tooltip("勾選 = 天敵慢到幾乎靜止後,玩家的手或手肘沒張開:眼前顯示示範手臂(沒做好的部位橘色),天敵的倒數暫停,讓玩家熟悉手勢。看時機那幾口(timing)不用")]
    public bool coachGesture = true;
    [Tooltip("幾乎靜止之後(或手勢掉下來之後)這麼多秒(真實)還沒張開,才顯示示範、暫停倒數")]
    [Min(0f)] public float coachDelaySeconds = 1.0f;
    [Tooltip("張開後要維持這麼多秒(真實)示範才收起來(避免一閃一閃)")]
    [Min(0f)] public float coachHideAfterOpenSeconds = 0.25f;
    [Tooltip("一口最多暫停這麼多秒(真實),之後倒數照常走。0 = 不限")]
    [Min(0f)] public float coachMaxPauseSeconds = 20f;
    [TextArea(1, 2)] public string coachLine = "跟著示範：雙手往兩旁抬高張開，手肘抬到肩膀高！";
    [TextArea(1, 2)] public string coachHandLostLine = "手放到眼前看得到的地方，再往兩旁張開！";
    [Tooltip("示範中每隔幾秒再說一次")]
    [Min(1f)] public float coachRepeatSeconds = 8f;
    [Tooltip("留空 = 執行時自動加在這個物件上")]
    public InflateGestureCoach coach;

    [Header("膨脹時不能動、慢慢轉向天敵(2026-12-22)")]
    [Tooltip("勾選 = 天敵預告要啄、玩家在做膨脹手勢時不能移動(手的拉動、跳躍都不算;在牆上也不會掉)")]
    public bool freezeWhileInflating = true;
    [Tooltip("手勢量(0~1)到這個值算「在做膨脹」;掉到一半以下才算停止")]
    [Range(0.05f, 1f)] public float inflatingGestureAt = 0.3f;
    [Tooltip("勾選 = 在做膨脹手勢時,視角慢慢轉向天敵(取代「轉過來面向天敵」的提醒)")]
    public bool turnToHeronWhileInflating = true;
    [Tooltip("轉向的最快速度(度/秒,真實)")]
    [Min(1f)] public float inflateTurnDegPerSecond = 50f;
    [Tooltip("天敵在視線正前方這麼多度以內就不轉")]
    [Range(0f, 30f)] public float inflateTurnDeadzone = 5f;
    [Tooltip("勾選 = 天敵預告要啄的時候,手往牆推不會彈開(張開雙手常被當成推牆)")]
    public bool noPushOffInDefense = true;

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

    [Header("膨脹時機(看準天敵出嘴的瞬間)")]
    [Tooltip("勾選 = 天敵預告「幾乎靜止」的長度每一口隨機(B Still Min~Max 秒),最後 Tell Seconds 秒天敵加速縮脖子 = 要啄了;" +
             "天敵不會因為玩家撐住膨脹就提早咬(關掉 HeronThreat.Strike As Soon As Held)。太早脹會衰退撐不到,太晚來不及。" +
             "不勾 = 舊行為(固定 B Still Seconds)。只在 Slow Ramp 勾選時有作用")]
    public bool timingDefense = true;
    [Tooltip("成功防禦過幾次之後才用看時機的預告(1 = 第二次遭遇起;第一次維持舊的慢動作:靜止 B Still Seconds、撐住 Hold Seconds To Strike 就咬)。0 = 第一次就用")]
    [Min(0)] public int timingFromDefendCount = 1;
    [Tooltip("幾乎靜止最短幾秒(真實)")]
    [Min(0.2f)] public float bStillMinSeconds = 1.5f;
    [Tooltip("幾乎靜止最長幾秒(真實)。膨脹撐住 + 衰退大約 3.5 秒,超過這個太早脹就會撐不到")]
    [Min(0.2f)] public float bStillMaxSeconds = 4f;
    [Tooltip("撲出去前幾秒(真實)天敵開始加速縮脖子(出嘴的預兆)")]
    [Min(0.1f)] public float tellSeconds = 0.7f;
    [Tooltip("預兆時天敵加速到的倍率")]
    [Range(0.01f, 1f)] public float tellScale = 0.25f;
    [Tooltip("撲出去前這麼多秒(真實)內才膨脹到擋得住 = 完美防禦(反擊時間比較多)")]
    [Min(0f)] public float perfectWindowSeconds = 0.8f;
    [TextArea(1, 3)] public string timingWindupLine = "看準天敵啄下來的瞬間，雙手往兩旁張開膨脹！";
    [TextArea(1, 3)] public string perfectLine = "完美防禦！快用舌頭打標靶！";

    [Header("進實驗室前(主控權給玩家)")]
    [Tooltip("勾選 = 進實驗室前也用看時機的預告;不勾 = 舊版:慢到幾乎靜止 B Still Seconds,玩家張開手臂撐住(HeronThreat.Hold Seconds To Strike)天敵就啄下來被擋")]
    public bool timingBeforeLab = false;
    [Tooltip("勾選 = 進實驗室前膨脹擋下後也要用舌頭打小標靶反擊;不勾 = 擋下就算成功防禦")]
    public bool counterBeforeLab = false;

    [Header("出實驗室後:天敵衝過來,舌頭打紅黃標靶")]
    [Tooltip("勾選 = 過關(進到實驗室)之後,玩家的腳離開實驗室室內範圍,天敵再來一次:先噴射打大標靶,沒填滿就衝過來,不用膨脹,直接用舌頭打紅黃小標靶")]
    public bool postLabEncounter = true;
    [Tooltip("腳離開實驗室室內範圍多遠(公尺,世界,水平)才觸發")]
    [Min(0f)] public float postLabLeaveDistance = 0.3f;
    [Tooltip("衝過來的速度 = 追人速度 × 這個倍數")]
    [Min(1f)] public float postLabChargeSpeedMul = 2.5f;
    [Tooltip("出實驗室後,紅黃標靶每個幾秒內要打中(真實)")]
    [Min(0.3f)] public float postLabTargetSeconds = 18f;   // 2026-12-22:6 → 18(加長 3 倍)
    [Tooltip("天敵停到面前後,先讓玩家看字幕幾秒(真實),標靶才出現;這段時間天敵幾乎靜止、不會啄")]
    [Min(0f)] public float postLabReadySeconds = 2.5f;
    [Tooltip("「用舌頭攻擊他」字幕顯示幾秒(真實)")]
    [Min(0.5f)] public float postLabCounterLineSeconds = 8f;
    [TextArea(1, 3)] public string postLabStartLine = "小心，天敵追出來了！";
    [TextArea(1, 3)] public string postLabCounterLine = "我們現在用舌頭攻擊他，讓他失去行動能力！";
    [Tooltip("出實驗室後,噴射段結束、天敵開始衝過來時的字幕(取代「準備膨脹防禦」)")]
    [TextArea(1, 3)] public string postLabChargeLine = "天敵衝過來了！準備用舌頭攻擊他！";
    [TextArea(1, 3)] public string postLabDoneLine = "天敵被打跑了！";

    [Header("出實驗室後:先膨脹擋下,再用舌頭反擊")]
    [Tooltip("勾選 = 最後一次遭遇:天敵衝過來 → 膨脹擋下(不看時機,膨脹到就擋) → 天敵定住 → 舌頭打紅黃標靶 → 天敵逃走;不勾 = 舊版(不用膨脹,直接舌頭)")]
    public bool postLabInflateFirst = true;
    [Tooltip("勾選 = 最後一次遭遇跳過噴射大標靶,天敵出現後直接衝過來(省力氣);只在 Post Lab Inflate First 勾選時有效")]
    public bool postLabSkipShoot = true;
    [TextArea(1, 3)] public string postLabInflateChargeLine = "天敵衝過來了！先膨脹擋住他！";
    [TextArea(1, 3)] public string postLabInflateCounterLine = "擋下了！快用舌頭反擊！";
    [TextArea(1, 2)] public string postLabInflateStunLine = "我們被天敵啄中了！快膨脹保護自己！";
    [Tooltip("最後一次遭遇:天敵衝過來的那一瞬間顯示這塊說明面板(圖片動畫 + 文字),不用按開始、不鎖移動,膨脹擋下或幾秒後自動收起。留空 = 自動找名稱是「面板_USB_膨脹」的面板;找不到就不顯示")]
    public InfoPanel postLabInflatePanel;
    public string postLabInflatePanelName = "面板_USB_膨脹";
    [Tooltip("面板最多顯示幾秒(膨脹擋下會更早收)")]
    [Min(1f)] public float postLabInflatePanelSeconds = 8f;
    [Tooltip("勾選 = 天敵被打跑時天敵關自己也顯示 Post Lab Done Line。任務選單(MissionHub)同時會說「完成任務」,兩個字幕框會疊在一起,所以預設不勾")]
    public bool sayPostLabDoneLine = false;

    [Header("反擊:舌頭打小標靶")]
    [Tooltip("勾選 = 膨脹擋下後,天敵撲到最前面定住,頭附近一個接一個出現小標靶,用舌頭出拳(吹氣把舌頭彈出去)打中全部才成功防禦、天敵吃痛退開")]
    public bool counterEnabled = true;
    [Tooltip("留空 = 執行時自動加在這個物件上")]
    public HeronCounterTargets counterTargets;
    [Min(1)] public int counterTargetCount = 3;
    [Tooltip("每個標靶幾秒內要打中(真實)")]
    [Min(0.3f)] public float counterTargetSeconds = 2.5f;
    [Tooltip("完美防禦時每個標靶多給幾秒")]
    [Min(0f)] public float perfectBonusSeconds = 1f;
    [Tooltip("反擊時天敵定住的倍率(只影響天敵)")]
    [Range(0.001f, 0.2f)] public float counterFreezeScale = 0.01f;
    [Tooltip("勾選 = 反擊沒打完也算成功防禦(只是少了反擊);不勾 = 沒打完天敵恢復過來,不吃痛,隔一下再啄")]
    public bool counterFailStillDefends = false;
    [TextArea(1, 3)] public string counterLine = "擋下了！快用舌頭打標靶！";
    [TextArea(1, 3)] public string counterFailLine = "沒打到，天敵又要啄了！";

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

    [Header("天敵要啄時不能動(強迫互動)")]
    [Tooltip("勾選 = 天敵停下準備啄到這一口結束(含舌頭反擊)玩家不能移動、不能跳、不能用舌頭拉;頭照樣可以轉。被啄中後天敵吃痛那幾秒可以動(可以逃)")]
    public bool freezeWhenAttacked = true;
    [Tooltip("開始不能動時說的字幕(空的 = 不說;6 秒內只說一次)")]
    [TextArea(1, 2)] public string freezeLine = "身體僵住了！";
    [Tooltip("勾選 = 沒擋下就算被啄中扣血,不看嘴尖有沒有真的碰到頭(關掉 HeronThreat.Require Beak Contact)。" +
             "玩家啄的時候本來就不能動,不需要躲;而且天敵縮成 0.8 倍、攻擊距離兩倍後,Editor 裡嘴尖最近還差頭 0.18 m,每口都咬空(2026-12-13)")]
    public bool hitWithoutBeakContact = true;
    float nextFreezeLineAt;

    [Header("被啄中才定住(2026-12-13 改版)")]
    [Tooltip("勾選 = 天敵準備啄時玩家還可以跑(跑出攻擊距離這一口就取消);沒擋下被啄中扣血後,畫面黑一下、字幕說明,玩家才被定住,要膨脹擋下下一口才能動。" +
             "不勾 = 舊行為(天敵停下準備啄就定住)")]
    public bool freezeOnlyAfterHit = true;
    [Tooltip("被啄中後幾秒(真實)才開始變黑,讓玩家先看到天敵撲過來")]
    [Min(0f)] public float stunBlackDelay = 0.25f;
    [Tooltip("變黑、變亮各幾秒(真實);整段黑 = 變黑 + 全黑 + 變亮,預設 0.2 + 0.4 + 0.2 = 0.8 秒")]
    [Min(0.05f)] public float stunFadeSeconds = 0.2f;
    [Tooltip("全黑停幾秒(真實)")]
    [Min(0f)] public float stunBlackSeconds = 0.4f;
    [Tooltip("畫面亮回來時的字幕")]
    [TextArea(1, 2)] public string stunLine = "我們被天敵啄中，失去行動能力了！快膨脹保護自己！";
    [Tooltip("出實驗室後被啄中,畫面亮回來時的字幕(這時不用膨脹,要用舌頭)")]
    [TextArea(1, 2)] public string postLabStunLine = "我們被天敵啄中，失去行動能力了！快用舌頭攻擊他！";
    [Tooltip("勾選 = 每次被啄中,趁畫面全黑時把視角轉向天敵(亮回來就正對天敵)")]
    public bool faceHeronOnStun = true;
    [Tooltip("字幕顯示幾秒(真實)")]
    [Min(0.5f)] public float stunLineSeconds = 4f;
    public bool Stunned { get; private set; }
    Coroutine stunRoutine;

    [Header("天敵卡在牆邊太久就換位置")]
    [Tooltip("天敵走向玩家時被牆擋住(跳不過去)超過這麼多秒(真實),就搬到玩家附近、中間沒有牆的空曠點。0 = 不換")]
    [Min(0f)] public float unstickSeconds = 4f;
    [Tooltip("要等玩家沒在看天敵(天敵偏離視線超過這麼多度)才搬,看起來不會瞬移")]
    [Range(0f, 180f)] public float unstickOutOfViewDegrees = 60f;
    [Tooltip("卡超過這麼多秒(真實)就不管玩家有沒有在看,直接搬")]
    [Min(0f)] public float unstickForceSeconds = 10f;
    [Tooltip("空曠點離玩家最遠多少(公尺,世界,水平)")]
    [Min(0.1f)] public float unstickMaxDistance = 2.5f;
    float wallBlockedFor;
    bool unstickNoSpotLogged;

    [Header("待命時")]
    [Tooltip("勾選 = 玩家進天敵關觸發範圍之前,天敵在原地左右走動(距離、速度、停多久看 HeronThreat 的「待命時左右走動」)")]
    public bool idleWander = true;

    [Header("進實驗室")]
    [Tooltip("勾選 = 第一次成功防禦後(字幕「趁現在爬進實驗室！」)就可以爬窗戶進實驗室、進去就過關;不勾 = 只有第二次防禦後的窗戶倒數才行")]
    public bool enterLabAfterFirstDefend = true;
    [Tooltip("勾選 = 還沒成功防禦也可以爬窗戶進實驗室、進去就過關(2026-12-21 使用者要求:第一次遭遇時玩家已經爬到窗洞卻被擋住)。需要 Enter Lab After First Defend 也勾著")]
    public bool enterLabBeforeDefend = true;
    bool EarlyEntryOk => enterLabBeforeDefend || DefendCount >= 1;
    public bool CanEnterLab => CurrentPhase == Phase.AWindow || (enterLabAfterFirstDefend && InLevel && EarlyEntryOk);

    [Header("攻擊距離")]
    [Tooltip("出實驗室後(紅黃標靶)的攻擊距離(公尺,世界)。進實驗室前用場景裡 HeronThreat 的 Attack Distance。0 = 不改")]
    [Min(0f)] public float postLabAttackDistance = 0.45f;
    float sceneAttackDistance;

    [Header("強制面向天敵")]
    [Tooltip("勾選 = 天敵停下來時(A 段到幾乎靜止、B 段停下準備咬),玩家的視角轉向天敵")]
    public bool faceHeronWhenStopped = true;
    [Tooltip("轉過去要幾秒(真實)。0 = 一次轉到")]
    [Min(0f)] public float faceTurnSeconds = 0.4f;
    [Tooltip("已經差不到這麼多度就不轉")]
    [Range(0f, 90f)] public float faceMinAngle = 20f;
    [Tooltip("勾選 = 天敵關一開始(天敵出現、緩衝「小心,天敵來了!」)時,玩家的視角也轉向天敵")]
    public bool faceHeronOnAppear = true;
    [Tooltip("勾選 = 整個天敵關只在天敵第一次走到旁邊準備啄時轉一次視角,其他時候(出現、回來、標靶段、之後幾口)都不轉,玩家自己轉頭")]
    public bool faceOnlyFirstApproach = true;
    [Tooltip("勾選 = 天敵每次停下準備啄(要膨脹之前),視角都平滑轉向天敵一次(Face Turn Seconds)。只轉那一下,之後玩家轉頭不會被拉回來(持續鎖住會暈)。2026-12-22")]
    public bool faceEveryBite = true;
    bool facedFirstApproach;
    [Tooltip("戳完之後天敵原地吃痛甩頭幾秒(戳完時已恢復正常速度,所以等於真實秒數)")]
    public float painSeconds = 3f;
    [Tooltip("逃開:玩家和天敵的距離 > 「天敵要花這麼多秒才追得上」的距離(= 追人速度 × 這個秒數)")]
    public float escapeSeconds = 6f;
    [Tooltip("血量格數")]
    [Min(1)] public int maxHp = 3;

    [Tooltip("勾選 = 自動掛上 HeronDamageAlarm:被啄中第一下畫面四周閃紅光＋故障警報,第二下更紅更大聲再加高音警報")]
    public bool autoAddDamageAlarm = true;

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
    [Tooltip("勾選 = 膨脹防禦(B 段)整段強制面向天敵:天敵偏離視線正前方超過 Face Lock Deadzone 就自動把視角轉回來,用手轉向也關掉。" +
             "⚠ 看的是頭盔方向:玩家真的轉頭會一直被拉回去、整個世界一直轉(2026-12-13 實測),預設關掉,改用 Freeze When Attacked")]
    public bool faceLockInDefense = false;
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
    [TextArea(1, 3)] public string windupLine = "現在！雙手往兩旁張開，讓身體膨脹！";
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
    public int PerfectSerial { get; private set; }
    /// 天敵出現(第一次觸發、之後每次回來)時 +1,給天敵方向箭頭:出現後幾秒內就算已經轉向天敵也顯示
    public int AppearSerial { get; private set; }
    /// 出實驗室後的那場遭遇進行中
    public bool PostLab => postLab;   // 每次完美防禦 +1(給音效比較)
    public bool CounterRunning => counterTargets != null && counterTargets.Running;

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
        HeronThreat.OnBiteCancelled += OnBiteCancelled;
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
        HeronThreat.OnBiteCancelled -= OnBiteCancelled;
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
        if (font != null) font.TryAddCharacters(speaker + freezeLine + stunLine + postLabStunLine + postLabChargeLine + warningLine + targetLine + filledLine + windupLine + blockedLine + tooCloseLine
            + timingWindupLine + perfectLine + counterLine + counterFailLine + postLabStartLine + postLabCounterLine + postLabDoneLine
            + postLabInflateChargeLine + postLabInflateCounterLine + postLabInflateStunLine, out _);
        if (counterEnabled || postLabEncounter)
        {
            if (counterTargets == null) counterTargets = GetComponent<HeronCounterTargets>();
            if (counterTargets == null) counterTargets = gameObject.AddComponent<HeronCounterTargets>();
            counterTargets.Done += OnCounterDone;
        }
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
        // 看時機:撐住膨脹不會讓天敵提早咬,一定等預告結束
        sceneStrikeAsSoonAsHeld = heron.strikeAsSoonAsHeld;
        sceneAttackDistance = heron.attackDistance;
        heron.idleWander = idleWander;
        heron.blockFacingDegrees = requireFaceDegrees;
        if (hitWithoutBeakContact) heron.requireBeakContact = false;   // 第一次遭遇用場景原本的設定,看時機那幾口才關掉(OnBiteWindup)
        // 螞蟻黏滿停住、減速:天敵關裡不用(只關不刪)
        if (suppressor != null) suppressor.enabled = false;
        if (hitVolume != null) hitVolume.maxStuck = int.MaxValue;
        // 膨脹衰退只在天敵關裡開
        if (expansion != null) expansion.useDecay = false;
        // 膨脹只在天敵關用得到:場景1 一開始就把上限改成遭遇天敵的倍數
        if (expansion != null && encounterMaxScale > 0f) expansion.maxScale = encounterMaxScale;

        if (autoAddDamageAlarm && GetComponent<HeronDamageAlarm>() == null && FindFirstObjectByType<HeronDamageAlarm>() == null)
            gameObject.AddComponent<HeronDamageAlarm>().level = this;

        Hp = maxHp;
        Log($"待命:天敵站在 {heron.transform.position:F2},等玩家進觸發範圍(逃開距離 {EscapeDistance:F2} m)");
    }

    bool MissionActive => string.IsNullOrEmpty(onlyDuringLevel) || MissionHub.IsPlaying(onlyDuringLevel);

    // 玩家換到別關:天敵收手、回原位待命
    void StandDown()
    {
        Log($"不在「{onlyDuringLevel}」任務中,天敵回原位待命");
        // 別的系統設的「不能移動」(例如關卡說明面板)不要被 EndLevel 清掉
        string block = loco != null ? loco.MoveBlockedBy : null;
        bool others = block != null && block != "被天敵攻擊,暫時動不了" && block != "天敵要啄,嚇呆了" && block != InflateFreezeWhy;
        postLab = false;
        postLabDone = false;
        postLabCounterAt = 0f;
        SetPhase(Phase.Idle);   // 要在 EndLevel 前面:膨脹的例外規則看目前階段
        EndLevel();
        if (others) loco.MoveBlockedBy = block;
        heron.approachOnly = false;
        heron.painAfterRecoilArrived = false;
        heron.idleWander = idleWander;
        heron.ResetRound();
    }

    void Update()
    {
        if (!MissionActive && CurrentPhase != Phase.Dead)   // Dead = 正在重新載入,不插手
        {
            if (CurrentPhase != Phase.Idle) StandDown();
            return;
        }
        if (loco != null)
        {
            bool lockFace = faceLockInDefense && CurrentPhase == Phase.BChase;
            loco.TurnBlockedBy = lockFace ? "膨脹防禦中,強制面向天敵"
                : Stunned ? "被啄中,失去行動能力"
                : blockTurnWhileAttacked && InLevel && heron != null && heron.CurrentState == HeronThreat.State.Attack ? "天敵準備啄/正在啄" : null;
            if (lockFace) TickFaceLock();
            // 天敵停下要啄 → 嚇呆了不能動(到這一口結束;被啄中後天敵吃痛那幾秒可以逃);舌頭反擊中也不能動
            // 被啄中才定住:扣血後(Stunned)到擋下下一口之前不能動
            bool attackFreeze = freezeOnlyAfterHit ? Stunned
                : heron != null && heron.CurrentState == HeronThreat.State.Attack && !heron.PainShaking;
            bool freeze = freezeWhenAttacked && InLevel && heron != null && (attackFreeze || CounterRunning || postLabCounterAt > 0f);
            UpdateInflating();
            string why = freeze ? (Stunned ? "被天敵攻擊,暫時動不了" : "天敵要啄,嚇呆了")
                : freezeWhileInflating && inflating ? InflateFreezeWhy : null;
            // 只收自己設的「不能移動」;別的系統設的(例如關卡說明面板顯示中)不要清掉
            bool othersLock = loco.MoveBlockedBy != null && loco.MoveBlockedBy != "被天敵攻擊,暫時動不了" && loco.MoveBlockedBy != "天敵要啄,嚇呆了" && loco.MoveBlockedBy != InflateFreezeWhy;
            if (why != loco.MoveBlockedBy && !(why == null && othersLock))
            {
                if (why != null && why != InflateFreezeWhy && !Stunned && !postLab && freezeLine.Length > 0 && Time.time >= nextFreezeLineAt) { Say(freezeLine, 2f); nextFreezeLineAt = Time.time + 6f; }
                Log(why != null ? $"玩家不能移動({why})" : "玩家可以移動了");
                loco.MoveBlockedBy = why;
            }
        }
        TickUnstick();
        if (enterLabAfterFirstDefend && InLevel && CurrentPhase != Phase.AWindow && EarlyEntryOk && !postLab
            && PlayerAtWindow(out string earlyWhich)) { Pass(earlyWhich); return; }
        TickRamp();
        TickCoach();
        TickInflateTurn();
        TickHitFlinch();   // 每幀都看(最後一個打中時可能同一幀就換階段)
        switch (CurrentPhase)
        {
            case Phase.Idle:
                if (PlayerTriggered()) BeginLevel();
                break;

            case Phase.Passed:
                if (postLabEncounter && !postLab && !postLabDone && LeftLab()) BeginPostLab();
                break;

            case Phase.ABuffer:
                if (Time.time >= phaseEndTime)
                {
                    if (PostLabInflate && postLabSkipShoot)
                    {
                        Log("出實驗室後:跳過噴射,天敵直接衝過來(先膨脹再舌頭)");
                        EnterB();
                        Say(postLabInflateChargeLine);
                        ShowPostLabInflatePanel();
                    }
                    else EnterA();
                }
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
                    Say(PostLabInflate ? postLabInflateChargeLine : postLab ? postLabChargeLine : tooCloseLine);
                    if (PostLabInflate) ShowPostLabInflatePanel();
                    break;
                }
                if (Time.time >= phaseEndTime)
                {
                    Log($"標靶時間到,沒填滿({Hits}/{HitsToFill})");
                    EnterB();
                    if (postLab) Say(PostLabInflate ? postLabInflateChargeLine : postLabChargeLine);
                    else if (noShootInDefense) Say(tooCloseLine);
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
                if (betweenLineAt <= 0f) TickOutsideLabLine();
                if (repositioning)
                {
                    // 先退到噴射打不到的距離,到了才開始第二次遭遇
                    if (heron.RecoilArrived || Time.time - repositionStart >= returnRepositionMaxSeconds)
                    {
                        repositioning = false;
                        Log($"天敵{(heron.RecoilArrived ? "退到" : "退不到,停在")}離玩家 {FlatDistance():F2},開始走過來(第 {DefendCount + 1} 次遭遇)");
                        // 真的要走過來了才轉向、說「天敵來了」(退開途中說會對不上)
                        AppearSerial++;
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
                        AppearSerial++;
                        if (faceHeronOnAppear) FaceHeronAlways("天敵回來");
                        Say(againLine);
                        EnterA();
                    }
                }
                break;
            }

            case Phase.AWindow:
                if (PlayerAtWindow(out string which)) { Pass(which); break; }
                TickOutsideLabLine();
                if (attackAfterWindowTimeout && Time.time >= phaseEndTime)
                {
                    Log("窗戶倒數到了,沒到窗戶");
                    EnterB();
                }
                break;

            case Phase.BChase:
                LogWindupExpansion();
                TickTiming();
                TickCounter();
                TickPostLabCounter();
                // 撲出去(或被擋下撞開)了:不再慢動作,用撲咬速度(反擊中天敵定住,不要蓋掉)
                if (biteSlow && slowRamp && !counterFrozen && heron.CurrentBitePhase != HeronThreat.BitePhase.Windup && heron.CurrentBitePhase != HeronThreat.BitePhase.Waiting)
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
                if (d > EscapeDistance && PostLabInflate && postLabSkipShoot)
                {
                    escapeArmed = false;   // 跳過噴射時,逃開也不回噴射段,天敵繼續追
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
        inflatePanelShownOnce = false;
        Log("觸發,天敵關開始");
        heron.idleWander = false;
        GuideEvents.Raise("heron_level_start");
        foreach (var s in hideSubtitles) if (s != null) s.SetSuppressed(true);
        if (expansion != null) expansion.useDecay = true;
        SetExpansionBlocked(true);
        HideShootButton(true);
        Hp = maxHp;
        targetRounds = 0;
        DefendCount = 0;
        facedFirstApproach = false;
        SetStunned(false, null);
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
        AppearSerial++;
        if (faceHeronOnAppear) FaceHeronAlways("天敵出現");
        Log($"緩衝:天敵停在原地盯著玩家 {bufferSeconds:F1} 秒(距離 {FlatDistance():F2} m)");
    }

    void EnterA()
    {
        StopCounter();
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

    /// 天敵退開、該爬進實驗室的時候(兩次攻擊中間、開窗戶倒數):指向窗戶的視野邊緣箭頭只在這時出現(不和天敵方向箭頭混在一起)
    public bool ClimbTime => !postLab && (CurrentPhase == Phase.ARecoil || CurrentPhase == Phase.AWindow);
    /// 第一次成功防禦後到進實驗室為止(天敵回來攻擊時也算):地上、牆上的路線箭頭一直亮著
    public bool ShowLabRoute => !postLab && (ClimbTime || CanEnterLab);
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

    // 天敵退開、玩家還在實驗室外:每隔 outsideLabRepeatSeconds 提醒從上面的窗口爬進去
    void TickOutsideLabLine()
    {
        if (outsideLabRepeatSeconds <= 0f || string.IsNullOrWhiteSpace(outsideLabLine)) return;
        if (Time.time < nextOutsideLabLineAt) return;
        nextOutsideLabLineAt = Time.time + outsideLabRepeatSeconds;
        if (LabDistance() <= 0.01f) return;   // 已經在室內範圍裡(還沒判定過關的那一下)
        Say(outsideLabLine, 4f);
        Log($"玩家還在實驗室外面(離室內範圍 {LabDistance():F2}),提醒:{outsideLabLine}");
    }

    // 天敵不能進實驗室:根物件位置在室內範圍(旋轉的方盒)往外 labKeepOutMeters 內 → 推到最近的那一面外面
    void KeepHeronOutOfLab()
    {
        if (!keepHeronOutOfLab || heron == null || labInsideZone == null) return;
        var box = labInsideZone.GetComponent<BoxCollider>();
        if (box == null) return;
        Transform bt = box.transform;
        Vector3 p = heron.transform.position;
        Vector3 local = bt.InverseTransformPoint(p) - box.center;
        Vector3 ls = bt.lossyScale;
        float mx = labKeepOutMeters / Mathf.Max(1e-4f, Mathf.Abs(ls.x));
        float mz = labKeepOutMeters / Mathf.Max(1e-4f, Mathf.Abs(ls.z));
        float hx = box.size.x * 0.5f + mx, hz = box.size.z * 0.5f + mz;
        float hy = box.size.y * 0.5f;
        if (Mathf.Abs(local.x) >= hx || Mathf.Abs(local.z) >= hz || Mathf.Abs(local.y) > hy + 1f) return;
        // 推出去:看哪一面最近(用世界距離比)
        float dx = (hx - Mathf.Abs(local.x)) * Mathf.Abs(ls.x);
        float dz = (hz - Mathf.Abs(local.z)) * Mathf.Abs(ls.z);
        if (dx < dz) local.x = Mathf.Sign(local.x == 0f ? 1f : local.x) * (hx + 0.01f);
        else local.z = Mathf.Sign(local.z == 0f ? 1f : local.z) * (hz + 0.01f);
        Vector3 outP = bt.TransformPoint(local + box.center);
        outP.y = p.y;
        heron.transform.position = outP;
        if (Time.time >= nextKeepOutLogAt)
        {
            nextKeepOutLogAt = Time.time + 2f;
            Log($"天敵要進到實驗室裡({p:F2}),推回牆外 {outP:F2}");
        }
    }
    float nextKeepOutLogAt;

    void LateUpdate()
    {
        if (InLevel || CurrentPhase == Phase.Passed) KeepHeronOutOfLab();
        TickFaceHint();
    }

    // 膨脹防禦:天敵在預告要啄、玩家在膨脹但沒面向天敵 → 提醒轉過來
    void TickFaceHint()
    {
        if (heron == null || requireFaceDegrees <= 0f || CurrentPhase != Phase.BChase) return;
        if (turnToHeronWhileInflating) return;   // 在膨脹就會自動慢慢轉過去,不用提醒
        if (heron.CurrentState != HeronThreat.State.Attack || heron.CurrentBitePhase != HeronThreat.BitePhase.Windup) return;
        if (heron.FacingOk) return;
        if (expansion == null || expansion.scale < 1.05f) return;
        if (Time.time < nextFaceLineAt) return;
        nextFaceLineAt = Time.time + 4f;
        Say(faceHeronLine, 3f);
        Log($"玩家在膨脹,但沒面向天敵(偏 {heron.FacingAngle:F0}° > {requireFaceDegrees:F0}°),膨脹不算,提醒轉過來");
    }

    /// 每次成功防禦 +1(HeronDamageAlarm 用:防禦成功就停警報)
    public int DefendSerial { get; private set; }

    void Defended(string why, string line)
    {
        DefendSerial++;
        nextOutsideLabLineAt = Time.time + Mathf.Max(outsideLabRepeatSeconds, betweenLineDelay + 6f);
        LastDefendWasFill = why == "標靶填滿";
        bool fromChase = CurrentPhase == Phase.BChase;
        StopCounter();
        SetStunned(false, "成功防禦");
        if (postLab) { PostLabDefended(why); return; }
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
        heron.chaseSpeed = postLab ? chaseSpeed * postLabChargeSpeedMul : chaseSpeed;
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
        // 2026-12-22:第一次要膨脹防禦(這一關第一次進 B 段)就給玩家看膨脹說明面板,不是等到最後一次
        if (!postLab && showInflatePanelFirstTime && !inflatePanelShownOnce) ShowInflatePanel("第一次膨脹防禦");
        Log($"B 段開始:天敵從 {heron.transform.position:F2} 用追人速度追過來(距離 {FlatDistance():F2} m,逃開要 > {EscapeDistance:F2} m)");
    }

    void OnBiteWindup()
    {
        if (CurrentPhase != Phase.BChase) return;
        biteSlow = true;
        reachedAt = -1f;
        curStill = bStillSeconds;
        if (postLab && !postLabInflateFirst)
        {
            // 出實驗室後(舊版):不用膨脹,天敵慢下來後直接出紅黃標靶;預告拉長到標靶打得完,打完(成功)天敵就吃痛退開,時間到才啄下來
            timingThisBite = false;
            heron.strikeAsSoonAsHeld = false;
            SetExpansionBlocked(true);
            float total = bRampSeconds + postLabReadySeconds + counterTargetCount * postLabTargetSeconds + 1f;
            heron.SetWindupLength(total, RampHeronSeconds(bRampSeconds, bSlowScale) + (total - bRampSeconds) * bSlowScale);
            StartRamp(RampKind.B, bRampSeconds, bSlowScale);
            Log($"出實驗室後:天敵衝到面前準備啄,{bRampSeconds:F1} 秒內慢到 x{bSlowScale:F3},接著出 {counterTargetCount} 個紅黃標靶(不用膨脹)");
            return;
        }
        SetExpansionBlocked(false);
        // 出實驗室後先膨脹:不看時機,膨脹到就擋
        timingThisBite = !postLab && timingDefense && timingBeforeLab && slowRamp && DefendCount >= timingFromDefendCount;
        heron.strikeAsSoonAsHeld = timingThisBite ? false : sceneStrikeAsSoonAsHeld;
        if (timingThisBite)
        {
            // 這一口幾乎靜止的長度隨機;縮脖子姿勢:越來越慢那段 + 靜止那段(tell 之前)+ 預兆加速那段,撲出去前剛好縮滿
            float lo = Mathf.Max(tellSeconds + 0.2f, Mathf.Min(bStillMinSeconds, bStillMaxSeconds));
            curStill = Random.Range(lo, Mathf.Max(lo, bStillMaxSeconds));
            float pose = RampHeronSeconds(bRampSeconds, bSlowScale) + (curStill - tellSeconds) * bSlowScale + tellSeconds * (bSlowScale + tellScale) * 0.5f;
            heron.SetWindupLength(bRampSeconds + curStill, pose);
        }
        if (slowRamp)
        {
            StartRamp(RampKind.B, bRampSeconds, bSlowScale);
            Log($"B 段:預告開始,{bRampSeconds:F1} 秒內慢到 x{bSlowScale:F3},之後幾乎靜止 {curStill:F1} 秒{(timingThisBite ? $"(隨機 {bStillMinSeconds:F1}~{bStillMaxSeconds:F1},最後 {tellSeconds:F1} 秒預兆加速到 x{tellScale:F2})" : "")},允許膨脹 {bRampSeconds + curStill:F1} 秒");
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
        SetStunned(false, "膨脹擋下");
        SetExpansionBlocked(true);
        bool perfect = timingThisBite && reachedAt >= 0f && Time.time - reachedAt <= perfectWindowSeconds;
        lastBlockPerfect = perfect;
        HidePostLabInflatePanel();   // 膨脹擋下了:說明面板收起來(第一次和最後一次都是)
        if (perfect) PerfectSerial++;
        string timing = timingThisBite
            ? (reachedAt >= 0f ? $",撲出去前 {Time.time - reachedAt:F2} 秒膨脹到擋得住{(perfect ? $"(≤ {perfectWindowSeconds:F2},完美)" : "")}" : ",時機不明")
            : "";
        if (PostLabInflate && counterTargets != null)
        {
            counterPending = true;
            counterResult = 0;
            Say(postLabInflateCounterLine, postLabCounterLineSeconds);
            HidePostLabInflatePanel();
            Log("出實驗室後:膨脹擋下,天敵撲到最前面就定住,用舌頭打紅黃標靶反擊");
        }
        else if (counterEnabled && counterBeforeLab && counterTargets != null)
        {
            counterPending = true;
            counterResult = 0;
            Say(perfect ? perfectLine : counterLine, lineSeconds);
            Log($"膨脹成功,天敵咬不下去{timing};天敵撲到最前面就定住,開始反擊");
        }
        else
        {
            Say(perfect ? perfectLine : blockedLine);
            Log($"膨脹成功,天敵咬不下去{timing}");
        }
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
        if (Hp <= 0) { Die(); return; }
        if (freezeOnlyAfterHit && freezeWhenAttacked) StartStun();
    }

    // ================= 被啄中:畫面黑一下,之後定住到擋下下一口 =================

    void SetStunned(bool on, string why)
    {
        if (!on && stunRoutine != null) { StopCoroutine(stunRoutine); stunRoutine = null; RestoreFade(); }
        if (Stunned == on) return;
        Stunned = on;
        if (why != null) Log(on ? $"被啄中,定住({why})" : $"解除定住({why})");
    }

    void StartStun()
    {
        if (stunRoutine != null) { StopCoroutine(stunRoutine); stunRoutine = null; RestoreFade(); }
        SetStunned(true, $"扣血後剩 {Hp},要{(postLab && !postLabInflateFirst ? "用舌頭打中標靶" : "膨脹擋下下一口")}才能動");
        stunRoutine = StartCoroutine(StunRoutine());
    }

    OVRScreenFade stunFade;
    float stunOldFadeTime = -1f;

    void RestoreFade()
    {
        if (stunFade == null || stunOldFadeTime < 0f) return;
        stunFade.FadeIn();
        stunFade.fadeTime = stunOldFadeTime;
        stunOldFadeTime = -1f;
    }

    System.Collections.IEnumerator StunRoutine()
    {
        if (stunBlackDelay > 0f) yield return new WaitForSeconds(stunBlackDelay);
        stunFade = OVRScreenFade.instance != null ? OVRScreenFade.instance : FindFirstObjectByType<OVRScreenFade>();
        if (stunFade != null)
        {
            stunOldFadeTime = stunFade.fadeTime;
            stunFade.fadeTime = stunFadeSeconds;
            stunFade.FadeOut();
            yield return new WaitForSeconds(stunFadeSeconds + stunBlackSeconds);
            FaceHeronOnStun(0f);   // 全黑時一次轉好,看不到畫面在轉
            stunFade.FadeIn();
            yield return new WaitForSeconds(stunFadeSeconds);
            stunFade.fadeTime = stunOldFadeTime;
            stunOldFadeTime = -1f;
        }
        else
        {
            Debug.LogWarning("[HeronLevel] 頭上沒有 OVRScreenFade,被啄中不變黑", this);
            FaceHeronOnStun(faceTurnSeconds);
        }
        if (Stunned && InLevel) Say(PostLabInflate ? postLabInflateStunLine : postLab ? postLabStunLine : stunLine, stunLineSeconds);
        stunRoutine = null;
    }

    // 被啄中:視角轉向天敵。天敵一直正對玩家,所以看「天敵面向的反方向」;
    // 不用天敵的位置算,啄的時候身體離頭只有十幾公分,方向會不準
    void FaceHeronOnStun(float seconds)
    {
        if (!faceHeronOnStun || loco == null || heron == null) return;
        Vector3 back = -heron.FacingDirection; back.y = 0f;
        Vector3 at = back.sqrMagnitude > 1e-6f ? HeadPos + back.normalized : heron.transform.position;
        if (loco.TurnToFace(at, seconds, 3f)) Log("被啄中:視角轉向天敵");
    }

    // ================= 天敵卡在牆邊太久:搬到空曠點 =================

    void TickUnstick()
    {
        if (unstickSeconds <= 0f || heron == null || !InLevel || !heron.WallBlocked) { wallBlockedFor = 0f; unstickNoSpotLogged = false; return; }
        wallBlockedFor += Time.deltaTime;
        if (wallBlockedFor < unstickSeconds) return;
        // 玩家在實驗室牆邊、窗戶上(爬牆中):天敵被牆擋住是對的(擋在外面、隔著牆不咬),不要把它搬到玩家旁邊。
        // 2026-12-22:玩家在南窗爬牆時天敵被搬到離玩家 0.98 / 1.67 m 的空曠點,看起來像穿牆過來咬
        if (unstickSkipNearLab > 0f && LabDistance() <= unstickSkipNearLab)
        {
            if (!unstickNearLabLogged) Log($"天敵卡在牆邊 {wallBlockedFor:F1} 秒,但玩家在實驗室旁(離室內範圍 {LabDistance():F2} ≤ {unstickSkipNearLab:F2}),不搬,讓牆擋著");
            unstickNearLabLogged = true;
            return;
        }
        unstickNearLabLogged = false;
        var cam = Camera.main;
        if (cam != null && wallBlockedFor < unstickForceSeconds)
        {
            Vector3 toHeron = heron.transform.position - cam.transform.position;
            if (Vector3.Angle(cam.transform.forward, toHeron) < unstickOutOfViewDegrees) return;   // 玩家正在看,等一下
        }
        if (!PickUnstickSpot(out Vector3 spot))
        {
            if (!unstickNoSpotLogged) Log($"天敵卡在牆邊 {wallBlockedFor:F1} 秒,但玩家附近 {unstickMaxDistance:F1} 內找不到中間沒有牆的空曠點");
            unstickNoSpotLogged = true;
            return;
        }
        Log($"天敵卡在牆邊 {wallBlockedFor:F1} 秒,搬到空曠點 {spot:F2}(離玩家 {FlatDist(spot, HeadPos):F2})");
        heron.WarpTo(spot);
        wallBlockedFor = 0f;
    }

    static float FlatDist(Vector3 a, Vector3 b) { Vector3 d = a - b; d.y = 0f; return d.magnitude; }

    [Tooltip("玩家離實驗室室內範圍這麼近(公尺,世界,水平)時,天敵卡牆也不搬到空曠點(讓實驗室的牆把天敵擋在外面)。0 = 一律照搬")]
    [Min(0f)] public float unstickSkipNearLab = 1.5f;
    bool unstickNearLabLogged;

    bool PickUnstickSpot(out Vector3 spot)
    {
        spot = Vector3.zero;
        if (openSpots == null) return false;
        float minD = heron.attackDistance * 1.5f;
        float best = float.MaxValue;
        bool found = false;
        foreach (var t in openSpots)
        {
            if (t == null) continue;
            float d = FlatDist(t.position, HeadPos);
            if (d < minD || d > unstickMaxDistance) continue;
            if (labInsideZone != null && labInsideZone.Contains(t.position)) continue;
            if (!heron.ClearLineFromFeet(t.position)) continue;
            if (d < best) { best = d; spot = t.position; found = true; }
        }
        return found;
    }

    void OnBiteCancelled()
    {
        if (CurrentPhase != Phase.BChase) return;
        if (counterInWindup || postLabCounterAt > 0f) StopCounter();
        EndBiteSlow();
        SetExpansionBlocked(true);
        if (lineRunner != null) lineRunner.Stop();
        Log($"玩家在預告中跑開,這一口取消,天敵追過去(距離 {FlatDistance():F2} m)");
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
        heron.painSecondsAfterBite = painSeconds;   // 反擊失敗時暫時改成 0,這裡還原
        int result = counterResult;
        bool counterUsed = counterPending || counterFrozen || result != 0;
        if (counterPending || counterFrozen) { StopCounter(); result = 2; }   // 保險:反擊還沒結束天敵就做完了 = 失敗
        counterResult = 0;
        bool counterFailed = counterUsed && result != 1;
        if (blockedThisBite && blockDefendsLikeFill && (!counterFailed || counterFailStillDefends))
        {
            blockedThisBite = false;
            string why = "膨脹擋下" + (lastBlockPerfect ? "(完美)" : "") + (counterUsed ? (counterFailed ? "+反擊沒打完" : "+舌頭反擊") : "");
            Defended(why, null);   // 擋下 / 反擊成功那一刻已經說過台詞
            return;
        }
        if (counterFailed && blockedThisBite) Log("反擊沒打完,不算成功防禦,天敵恢復過來再追");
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

    // ================= 膨脹時機 =================

    float reachedAt = -1f;     // 這一口預告中,膨脹到擋得住的那一刻(Time.time);掉下來就變回 -1
    float curStill;            // 這一口幾乎靜止的長度(真實秒)
    bool timingThisBite;       // 這一口用看時機的預告(第二次遭遇起)
    bool sceneStrikeAsSoonAsHeld = true;   // HeronThreat 在場景裡的設定(第一次遭遇用)
    bool lastBlockPerfect;

    // 預告中:記下膨脹到擋得住的那一刻;最後 tellSeconds 秒天敵加速縮脖子(出嘴的預兆)
    void TickTiming()
    {
        if (!timingThisBite || !biteSlow) return;
        if (heron.CurrentState != HeronThreat.State.Attack || heron.CurrentBitePhase != HeronThreat.BitePhase.Windup) return;
        if (heron.WouldBlock) { if (reachedAt < 0f) reachedAt = Time.time; }
        else reachedAt = -1f;
        float left = heron.WindupRealSecondsLeft;
        if (ramp == RampKind.B && rampDone && left >= 0f && left <= tellSeconds)
        {
            float u = 1f - left / Mathf.Max(0.01f, tellSeconds);
            heron.heronTimeScale = Mathf.Lerp(bSlowScale, tellScale, u * u);
        }
    }

    // ================= 反擊:舌頭打小標靶 =================

    bool counterPending;       // 擋下了,等天敵撲到最前面再定住
    bool counterFrozen;        // 天敵定住、標靶進行中
    int counterResult;         // 0 = 還沒有結果 / 沒反擊,1 = 成功,2 = 失敗

    void TickCounter()
    {
        if (!counterPending || counterTargets == null) return;
        if (heron.CurrentState != HeronThreat.State.Attack || heron.CurrentBitePhase != HeronThreat.BitePhase.Stagger) return;
        if (heron.StaggerProgress01 < HeronThreat.StaggerLungePart) return;
        counterPending = false;
        counterFrozen = true;
        heron.heronTimeScale = counterFreezeScale;
        float secs = postLab ? postLabTargetSeconds : counterTargetSeconds + (lastBlockPerfect ? perfectBonusSeconds : 0f);
        counterTargets.Begin(counterTargetCount, secs);
        Log($"反擊:天敵撲到最前面定住(x{counterFreezeScale:F3}),{counterTargetCount} 個小標靶,每個 {secs:F1} 秒{(lastBlockPerfect ? "(完美防禦加時)" : "")}");
    }

    int lastFlinchSerial;
    // 舌頭打中紅黃標靶 → 天敵身體左右彎折一下
    void TickHitFlinch()
    {
        if (counterTargets == null) return;
        int serial = counterTargets.HitSerial;
        if (serial > lastFlinchSerial && heron != null) heron.HitFlinchFrom(counterTargets.LastHitPos, counterTargets.LastHitAnchor);
        lastFlinchSerial = serial;
    }

    void OnCounterDone(bool ok)
    {
        if (counterInWindup)
        {
            counterInWindup = false;
            if (ok)
            {
                Log("出實驗室後:舌頭打中全部紅黃標靶,天敵吃痛");
                Defended("舌頭打中紅黃標靶", null);
            }
            else
            {
                // 時間到:預告馬上結束,天敵啄下來(沒膨脹 → 被啄中扣血),之後吃痛幾秒再來一口
                heron.SetWindupLength(0.05f, heron.windupPoseHeronSeconds);   // 預告長度改成 0.05 秒 = 已經過了,下一幀就撲出去
                Say(counterFailLine);
                Log("出實驗室後:紅黃標靶時間到,天敵啄下來");
            }
            return;
        }
        if (!counterFrozen) return;
        counterFrozen = false;
        counterResult = ok ? 1 : 2;
        if (!ok && !counterFailStillDefends) heron.painSecondsAfterBite = 0f;   // 沒打完:天敵不吃痛,隔一下再啄(OnBiteFinished 還原)
        heron.heronTimeScale = bStrikeScale;   // 天敵恢復,撞開動作做完 → OnBiteFinished
        Say(ok ? blockedLine : counterFailLine);
        Log(ok ? "反擊成功:舌頭打中全部標靶,天敵吃痛" : "反擊失敗:標靶時間到");
    }

    void StopCounter()
    {
        counterPending = false;
        counterInWindup = false;
        postLabCounterAt = 0f;
        if (counterTargets != null && counterTargets.Running) counterTargets.Stop();
        if (counterFrozen)
        {
            counterFrozen = false;
            if (heron != null && heron.heronTimeScale <= counterFreezeScale) heron.heronTimeScale = 1f;
        }
    }

    // ================= 出實驗室後 =================

    bool postLab, postLabDone, counterInWindup;
    bool PostLabInflate => postLab && postLabInflateFirst;
    float postLabCounterAt;   // > 0 = 天敵已停在面前、字幕顯示中,到這個時間點才出標靶

    void TickPostLabCounter()
    {
        if (postLabCounterAt <= 0f || Time.time < postLabCounterAt) return;
        postLabCounterAt = 0f;
        if (!postLab || counterTargets == null || heron.CurrentState != HeronThreat.State.Attack || heron.CurrentBitePhase != HeronThreat.BitePhase.Windup) return;
        counterInWindup = true;
        counterTargets.Begin(counterTargetCount, postLabTargetSeconds);
        Log($"出實驗室後:出 {counterTargetCount} 個紅黃標靶,每個 {postLabTargetSeconds:F1} 秒");
    }

    bool LeftLab()
    {
        if (labInsideZone == null || playerFeet == null) return false;
        if (labInsideZone.Contains(playerFeet.position)) return false;
        return LabDistance() >= postLabLeaveDistance;
    }

    void BeginPostLab()
    {
        postLab = true;
        if (postLabAttackDistance > 0f) heron.attackDistance = postLabAttackDistance;
        Log("玩家走出實驗室,天敵再來一次(出實驗室後的遭遇:噴射 → 衝過來打紅黃標靶)");
        foreach (var s in hideSubtitles) if (s != null) s.SetSuppressed(true);
        SetExpansionBlocked(true);
        HideShootButton(true);
        Hp = maxHp;
        Hits = 0;
        heron.painAfterRecoilArrived = false;
        EnterBuffer();
        Say(postLabStartLine);
    }

    // 天敵衝過來的那一瞬間才給玩家看膨脹說明:不用按開始、不鎖移動、不念(字幕已經在喊「先膨脹」)、不往上抬(玩家常掛在窗台/牆上)
    [Tooltip("勾選 = 這一關第一次膨脹防禦時(天敵第一次衝過來)也顯示膨脹說明面板")]
    public bool showInflatePanelFirstTime = true;
    bool inflatePanelShownOnce;

    void ShowPostLabInflatePanel()
    {
        if (!PostLabInflate) return;
        ShowInflatePanel("出實驗室後");
    }

    [Tooltip("勾選 = 天敵衝過來要膨脹時,用眼前的人形示範動畫提示(取代說明面板「面板_USB_膨脹」)。2026-12-22 使用者:膨脹要觸發時先不要用面板")]
    public bool inflateHintUsesCoach = true;

    void ShowInflatePanel(string why)
    {
        if (inflateHintUsesCoach && coachGesture)
        {
            coachForced = true;
            inflatePanelShownOnce = true;
            Log($"{why}:天敵衝過來,用示範手臂提示膨脹(不顯示說明面板)");
            return;
        }
        if (postLabInflatePanel == null && !string.IsNullOrWhiteSpace(postLabInflatePanelName))
            foreach (var p in FindObjectsByType<InfoPanel>(FindObjectsInactive.Include, FindObjectsSortMode.None))
                if (p.name == postLabInflatePanelName.Trim()) { postLabInflatePanel = p; break; }
        if (postLabInflatePanel == null) return;
        var panel = postLabInflatePanel;
        if (!panel.gameObject.activeInHierarchy) panel.gameObject.SetActive(true);
        panel.showStartButton = false;
        panel.lockMovementWhileShown = false;
        panel.speakBody = false;
        panel.liftAboveGround = false;
        panel.autoHideSeconds = postLabInflatePanelSeconds;
        panel.Show();
        inflatePanelShownOnce = true;
        Log($"{why}:天敵衝過來,顯示說明面板「{panel.name}」(沒有按鈕,{postLabInflatePanelSeconds:F0} 秒或擋下後收起)");
    }

    void HidePostLabInflatePanel()
    {
        coachForced = false;
        if (postLabInflatePanel != null && postLabInflatePanel.IsShown) postLabInflatePanel.Hide();
    }

    void PostLabDefended(string why)
    {
        postLab = false;
        postLabDone = true;
        CancelRamp();
        biteSlow = false;
        heron.heronTimeScale = 1f;
        Hits = 0;
        Vector3 target = PickOpenSpot(nearRecoilDistance > 0f ? nearRecoilDistance + 2f : 6f, out Vector3 open) ? open
            : (recoilTarget != null ? recoilTarget.position : heron.transform.position);
        heron.BeginRecoil(target);
        heron.painAfterRecoilArrived = false;
        heron.approachOnly = true;
        SetPhase(Phase.Passed);
        Log($"出實驗室後:成功防禦({why}),天敵吃痛退到 {target:F2},這一關結束");
        GuideEvents.Raise("heron_postlab_done");
        EndLevel();
        if (sayPostLabDoneLine) Say(postLabDoneLine);   // EndLevel 會停掉台詞,所以放在後面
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
        if (postLabInflatePanel != null && postLabInflatePanel.IsShown) postLabInflatePanel.Hide();
        StopCounter();
        SetStunned(false, null);
        if (sceneAttackDistance > 0f) heron.attackDistance = sceneAttackDistance;
        if (loco != null) { loco.MoveBlockedBy = null; loco.TurnBlockedBy = null; loco.PushOffSuppressedBy = null; }
        coachForced = false;
        StopCoach();
        inflating = false;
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
        // 2026-12-22 試玩:先膨脹的版本也走進這裡,膨脹還沒做出來就說「用舌頭攻擊他」並出標靶 → 只給舊版(不用膨脹)用
        else if (ramp == RampKind.B && postLab && !postLabInflateFirst)
        {
            if (counterTargets != null && heron.CurrentBitePhase == HeronThreat.BitePhase.Windup)
            {
                postLabCounterAt = Time.time + Mathf.Max(0.01f, postLabReadySeconds);
                Say(postLabCounterLine, postLabCounterLineSeconds);
                Log($"出實驗室後:天敵幾乎靜止,字幕「{postLabCounterLine}」,{postLabReadySeconds:F1} 秒後出標靶");
            }
        }
        else if (ramp == RampKind.B)
        {
            string line = timingThisBite ? timingWindupLine : windupLine;
            Say(line, curStill);
            Log($"B 段:幾乎靜止(x{rampMin:F3}),提示「{line}」,{curStill:F1} 秒後撲出去判定");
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

    const string FirstApproachWhy = "B 段天敵停下準備咬";

    void FaceHeronAlways(string why)
    {
        if (loco == null) return;
        if (faceEveryBite && why == FirstApproachWhy) { }   // 每一口要啄之前都轉一次(不是持續鎖住)
        else if (faceOnlyFirstApproach)
        {
            if (facedFirstApproach || why != FirstApproachWhy) return;
            facedFirstApproach = true;
        }
        if (loco.TurnToFace(heron.transform.position, faceTurnSeconds, faceMinAngle))
            Log($"{why}:玩家轉向天敵({faceTurnSeconds:F1} 秒)");
    }

    // ================= 膨脹手勢示範、倒數暫停、膨脹中不能動＋轉向天敵(2026-12-22) =================

    const string InflateFreezeWhy = "正在膨脹,不能移動";
    bool inflating;            // 這一口預告中,玩家正在做膨脹手勢
    bool coachShowing;
    bool coachStillSeen;       // 這一口已經到了「幾乎靜止」
    float coachNotOpenSince = -1f, coachOpenSince = -1f, coachStartedAt, coachPausedTotal, coachNextLineAt;
    bool coachCapLogged, coachPauseLogged;
    bool coachLastLost;
    bool coachForced;          // 天敵衝過來了:示範手臂取代說明面板,直到張開或擋下

    /// 天敵預告要啄、允許膨脹的這段時間(出實驗室後的標靶反擊不算)
    bool DefenseWindow => CurrentPhase == Phase.BChase && heron != null && expansion != null
        && heron.CurrentState == HeronThreat.State.Attack && heron.CurrentBitePhase == HeronThreat.BitePhase.Windup
        && !expansion.expansionBlocked;

    // 手勢量 0~1;Editor 鍵盤模擬膨脹時用模擬值
    float Gesture01 => DebugInput.Active ? DebugInput.Expand01 : expansion.gestureT;

    void UpdateInflating()
    {
        bool was = inflating;
        if (!DefenseWindow || heron.ExpandLocked) inflating = false;
        else if (Gesture01 >= inflatingGestureAt) inflating = true;
        else if (Gesture01 < inflatingGestureAt * 0.5f) inflating = false;
        if (loco != null)
        {
            string push = noPushOffInDefense && DefenseWindow ? "天敵要啄,張開雙手膨脹中" : null;
            if (loco.PushOffSuppressedBy != push) loco.PushOffSuppressedBy = push;
        }
        if (inflating != was && logWindupExpansion) Log(inflating ? $"玩家開始做膨脹手勢(手勢 {Gesture01:F2})" : "玩家停止膨脹手勢");
    }

    // 在做膨脹手勢:視角慢慢轉向天敵(越接近越慢)
    void TickInflateTurn()
    {
        if (!turnToHeronWhileInflating || !inflating || loco == null || heron == null) return;
        float a = loco.AngleToFace(heron.transform.position);
        float over = Mathf.Abs(a) - inflateTurnDeadzone;
        if (over <= 0f) return;
        float step = Mathf.Min(over, Mathf.Min(inflateTurnDegPerSecond, 20f + over * 3f) * Time.unscaledDeltaTime);
        loco.NudgeView(Mathf.Sign(a) * step);
    }

    void TickCoach()
    {
        if (heron == null || expansion == null) return;
        bool window = coachGesture && DefenseWindow && !timingThisBite && !heron.ExpandLocked;
        bool still = window && (!slowRamp || rampDone);
        // 天敵一衝過來就示範(取代說明面板):不用等幾乎靜止、不暫停倒數,直到張開或擋下
        bool forced = coachForced && coachGesture && CurrentPhase == Phase.BChase && !heron.ExpandLocked;
        if (!still && !forced)
        {
            if (!window) StopCoach();
            return;
        }
        if (still && !coachStillSeen)
        {
            coachStillSeen = true;
            coachNotOpenSince = Time.time;
            coachOpenSince = -1f;
            coachPausedTotal = 0f;
            coachCapLogged = coachPauseLogged = false;
        }

        var hi = HandInput.Instance;
        bool hands = ExpansionInput.UsingHands && hi != null;
        bool leftLost = hands && !hi.left.valid, rightLost = hands && !hi.right.valid;
        float need = heron.expandThreshold;
        bool open = DebugInput.Active ? Gesture01 >= need : expansion.gestureT >= need && !expansion.AsymElbow && !expansion.AsymHeight && !expansion.HandLostTooLong;
        if (open) { coachNotOpenSince = -1f; if (coachOpenSince < 0f) coachOpenSince = Time.time; }
        else { coachOpenSince = -1f; if (coachNotOpenSince < 0f) coachNotOpenSince = Time.time; }

        bool capped = still && coachMaxPauseSeconds > 0f && coachPausedTotal >= coachMaxPauseSeconds;
        // 顯示示範:沒張開超過 coachDelaySeconds(天敵剛衝過來時馬上);張開後要撐一下才收
        bool want = coachShowing ? !(open && Time.time - coachOpenSince >= coachHideAfterOpenSeconds)
                                 : !open && (forced || Time.time - coachNotOpenSince >= coachDelaySeconds);
        if (capped && !forced) want = false;

        if (want)
        {
            var parts = InflateGestureCoach.Part.None;
            if (expansion.elbowT < need || expansion.AsymElbow) parts |= InflateGestureCoach.Part.Elbow;
            if (expansion.distanceT < need) parts |= InflateGestureCoach.Part.Distance;
            if (expansion.AsymHeight) parts |= InflateGestureCoach.Part.Height;
            if (leftLost) parts |= InflateGestureCoach.Part.LeftLost;
            if (rightLost) parts |= InflateGestureCoach.Part.RightLost;
            if (coach == null) coach = gameObject.AddComponent<InflateGestureCoach>();
            float size = expansion.rig != null ? expansion.rig.lossyScale.x : 1f;
            coach.Show(parts, size);
            bool lost = leftLost || rightLost;
            if (!coachShowing)
            {
                coachShowing = true;
                coachStartedAt = Time.time;
                Log((forced && !still ? "天敵衝過來,顯示示範手臂(取代說明面板)" : "手勢沒張開")
                    + $"(手勢 {expansion.gestureT:F2} 距離 {expansion.distanceT:F2} 手肘 {expansion.elbowT:F2}"
                    + (lost ? $" 追蹤不到:{(leftLost ? "左" : "")}{(rightLost ? "右" : "")}" : "")
                    + (expansion.AsymElbow ? " 手肘不對稱" : "") + (expansion.AsymHeight ? " 兩手一高一低" : "")
                    + (still ? "),顯示示範手臂、倒數暫停" : ")"));
                // 天敵剛衝過來時字幕已經在喊「先膨脹」,不要馬上蓋掉;到幾乎靜止還沒張開才說示範台詞
                coachNextLineAt = still ? 0f : float.PositiveInfinity;
            }
            if (still && coachNextLineAt == float.PositiveInfinity) coachNextLineAt = 0f;
            if (Time.time >= coachNextLineAt || (still && lost != coachLastLost))
            {
                coachLastLost = lost;
                coachNextLineAt = Time.time + coachRepeatSeconds;
                Say(lost ? coachHandLostLine : coachLine, coachRepeatSeconds);
            }
        }
        else if (coachShowing) HideCoach(capped ? "暫停時間到" : "手勢張開了");

        if (!still) { heron.WindupPaused = false; return; }
        // 倒數暫停:示範中,或已經張開但還在轉向天敵(沒面向膨脹不算)
        bool turning = open && heron.blockFacingDegrees > 0f && !heron.FacingOk;
        bool pause = !capped && (coachShowing || turning);
        if (pause) coachPausedTotal += Time.unscaledDeltaTime;
        if (pause && turning && !coachShowing && !coachPauseLogged) { coachPauseLogged = true; Log($"手勢張開了但沒面向天敵(偏 {heron.FacingAngle:F0}°),轉過去之前倒數暫停"); }
        if (capped && !coachCapLogged) { coachCapLogged = true; Log($"這一口已經暫停 {coachPausedTotal:F1} 秒(上限 {coachMaxPauseSeconds:F0}),倒數照常走"); }
        heron.WindupPaused = pause;
    }

    void HideCoach(string why)
    {
        if (!coachShowing) return;
        coachShowing = false;
        if (coach != null) coach.Hide();
        Log($"示範手臂收起來({why}),示範了 {Time.time - coachStartedAt:F1} 秒;這一口共暫停 {coachPausedTotal:F1} 秒");
    }

    void StopCoach()
    {
        if (coachForced && CurrentPhase == Phase.BChase) { coachStillSeen = false; if (heron != null) heron.WindupPaused = false; return; }   // 還在衝過來/下一口:繼續示範
        HideCoach("這一口結束");
        coachStillSeen = false;
        if (heron != null) heron.WindupPaused = false;
    }

    float nextWindupLog;

    // 預告期間每 windupLogInterval 秒一行:膨脹到底被什麼壓住(只是紀錄,不影響行為)
    void LogWindupExpansion()
    {
        if (!logWindupExpansion || expansion == null || postLab) return;   // 出實驗室後不用膨脹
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

    /// 天敵預告要啄、正在等玩家膨脹(HeronDamageAlarm 這段時間收起紅光,不要和膨脹同時出現)
    public bool WaitingForExpansion => CurrentPhase == Phase.BChase && expansion != null && !expansion.expansionBlocked;

    void SetExpansionBlocked(bool on)
    {
        if (expansion == null) return;
        expansion.expansionBlocked = on;
        // 天敵要啄的那幾秒:手靠近牆、地面也能膨脹(2026-12-16 實測:手勢 0.90 但抓著牆被凍住,第一口一定被啄中)
        expansion.IgnoreClimbFreeze = !on && CurrentPhase == Phase.BChase;
        expansion.IgnoreStillness = expansion.IgnoreClimbFreeze;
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
