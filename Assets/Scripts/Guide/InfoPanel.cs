using TMPro;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Events;

// 關卡說明面板(可重複使用):HUD 面板(上方動畫插圖)+ 下方中文說明 +「開始」按鈕。
// 出現的那一刻擺到玩家眼前(只看頭的水平方向),之後固定在世界裡不動,不會跟著視線或身體晃。
// 按「開始」→ 面板收起、發出 GuideEvents.Raise(Start Event),並呼叫 On Start。
//
// 怎麼叫出來:
//   - Show On Start 打勾 = 場景開始(頭部追蹤穩定後)就出現
//   - Show On Event 填事件名稱 = 收到這個 GuideEvents 事件時出現(例如引導步驟或選關按鈕發的)
//   - 程式呼叫 Show()
//
// 物件結構(prefab):InfoPanel(這個元件,縮放 = 玩家縮放)→ Canvas(HUD 面板,World Space)。按鈕執行時自動建立。
// 尺寸都用「實際公尺」,會乘上玩家縮放(rig 的縮放,含膨脹),所以蜥蜴大小的玩家看起來一樣大。
public class InfoPanel : MonoBehaviour
{
    [Header("內容")]
    [Tooltip("標題文字物件(面板左上角)")]
    public TMP_Text titleText;
    [Tooltip("標題。留空 = 保留 prefab 原本的標題")]
    public string title = "";
    [Tooltip("下方說明文字物件")]
    public TMP_Text bodyText;
    [Tooltip("下方說明。留空 = 保留 prefab 原本的說明")]
    [TextArea(2, 6)] public string body = "";

    [Header("開始按鈕")]
    public string startLabel = "開始";
    [Tooltip("按下開始時發出的事件。留空 = info_start")]
    public string startEvent = "info_start";
    public TMP_FontAsset font;
    public Vector2 buttonSizeMeters = new Vector2(0.16f, 0.06f);
    [Tooltip("按鈕離眼睛往前幾公尺。面板比較遠(手碰不到),按鈕要擺在伸手碰得到的地方")]
    public float buttonForwardMeters = 0.45f;
    [Tooltip("按鈕比眼睛低幾公尺(胸口高度)")]
    public float buttonBelowEyeMeters = 0.3f;
    [Tooltip("按鈕下緣至少比地面高幾公尺(實際公尺)。坐著玩時地面 = 手放在桌上/腿上的高度,太低手會先碰到地面(被當成爬行、手把震動)")]
    public float buttonAboveGroundMeters = 0.15f;
    [Tooltip("出現後幾秒才能按,避免伸手時誤觸")]
    public float buttonDelaySeconds = 1.0f;
    [Tooltip("除錯:「開始」按鈕顯示時每隔幾秒記錄左右手指尖離按鈕多遠(2026-12-21 查「只有左手按得到」)。0 = 不記錄")]
    [Min(0f)] public float logHandsEverySeconds = 1f;
    public UnityEvent onStart;

    [Header("什麼時候出現")]
    public bool showOnStart = false;
    [Tooltip("收到這個事件時出現。留空 = 不用事件")]
    public string showOnEvent = "";
    [Tooltip("引導走到這一步時出現(從 1 開始算)。0 = 不用引導步驟。這一步的完成事件填 Start Event,按開始就進下一步")]
    [Min(0)] public int showAtStepNumber = 0;
    public GuideRunner runner;
    [Tooltip("開始時要等頭部追蹤穩定幾秒才擺位置(頭還在原點時擺會放錯地方)")]
    public float showOnStartDelay = 0.8f;

    [Header("位置與大小(實際公尺)")]
    [Tooltip("離眼睛多遠")]
    public float distanceMeters = 0.85f;
    [Tooltip("面板中心比眼睛高多少(負數 = 低)。放低一點,上方留給引導字幕")]
    public float heightMeters = -0.12f;
    [Tooltip("面板寬度")]
    public float widthMeters = 0.7f;
    [Tooltip("前面有牆時,面板擺在牆前面幾公尺;整塊會等比例縮小,看起來一樣大")]
    public float wallMarginMeters = 0.08f;
    [Tooltip("面板最近離眼睛幾公尺")]
    public float minDistanceMeters = 0.3f;
    [Tooltip("面板下方還有多少畫布單位(說明欄掛在面板下面),檢查埋進地裡時要算進去")]
    public float belowPanelUnits = 280f;
    [Tooltip("打勾 = 面板跟著目光:頭轉超過 Follow Angle 度,面板才平滑轉到頭前方(位置也跟著頭)。不打勾 = 出現後固定在世界裡")]
    public bool followHead = true;
    [Range(1f, 90f)] public float followAngleDegrees = 20f;
    [Tooltip("面板和按鈕方向差超過幾度才把按鈕重擺到面前(轉身)。小角度不動,伸手碰時按鈕不會跑掉")]
    [Range(10f, 180f)] public float buttonRecenterDegrees = 60f;
    [Tooltip("頭往下看超過這個值(head.forward.y,0.57 ≈ 35°)時面板不跟著轉")]
    [Range(0.2f, 0.95f)] public float lookDownIgnore = 0.57f;
    [Tooltip("面板往上仰幾度(正數 = 下緣靠近玩家)")]
    public float tiltDegrees = 5f;

    [Header("語音")]
    [Tooltip("勾選 = 面板出現時念下方說明(在 VoiceBank 找 InfoPanel_<物件名稱> 的語音;沒有語音就不出聲)。按「開始」就停")]
    public bool speakBody = true;
    [Range(0f, 1f)] public float voiceVolume = 1f;
    [Tooltip("出現後隔幾秒才開始念")]
    [Min(0f)] public float voiceDelaySeconds = 0.4f;
    [Tooltip("AI 引導正在說話時最多等幾秒才開始念(等太久就切掉引導的語音)")]
    [Min(0f)] public float voiceWaitMaxSeconds = 4f;
    float shownAt;

    [Tooltip("面板出現時不能移動(爬行),按「開始」才恢復。避免還沒看完就爬過去穿過面板")]
    public bool lockMovementWhileShown = true;
    [Tooltip("關掉 = 純提示面板:沒有「開始」按鈕,不用按,時間到自動收起(autoHideSeconds)")]
    public bool showStartButton = true;
    [Tooltip("沒有按鈕時幾秒後自動收起(0 = 不自動收,要別的程式呼叫 Hide)")]
    [Min(0f)] public float autoHideSeconds = 0f;
    [Tooltip("面板下緣碰到地面就往上抬。玩家掛在牆上時,往下找地面會打到牆頂/窗台,面板被抬到很高,這時要關掉")]
    public bool liftAboveGround = true;

    [Header("玩家(留空 = 自動找 OVRCameraRig)")]
    public OVRCameraRig rig;
    public Transform head;

    public bool IsShown { get; private set; }

    RectTransform canvasRect;
    GuidePokeButton button;
    float pendingShowAt = -1f;

    string StartEventName => string.IsNullOrWhiteSpace(startEvent) ? "info_start" : startEvent.Trim();

    [Tooltip("勾選 = 面板永遠畫在場景最上面,不會被地面、石頭擋住(2026-12-22:玩家趴在坡上時面板下半部被地面吃掉)")]
    public bool drawOnTop = true;

    // 2026-12-22:AI 引導字幕(GuideSubtitle)要黏在說明面板上方,避免兩塊重疊
    static readonly List<InfoPanel> all = new List<InfoPanel>();

    // 目前顯示中、離眼睛最近的說明面板;沒有就回傳 null
    public static InfoPanel NearestShown(Vector3 eye)
    {
        InfoPanel best = null;
        float bestD = float.MaxValue;
        foreach (var p in all)
        {
            if (p == null || !p.IsShown || !p.isActiveAndEnabled || p.canvasRect == null || !p.canvasRect.gameObject.activeInHierarchy) continue;
            float d = (p.transform.position - eye).sqrMagnitude;
            if (d < bestD) { bestD = d; best = p; }
        }
        return best;
    }

    // 面板上緣中點、面板朝向、面板實際寬度(世界單位),給字幕對齊用
    public bool TryGetTopEdge(out Vector3 topMid, out Quaternion rotation, out float widthWorld)
    {
        topMid = Vector3.zero; rotation = Quaternion.identity; widthWorld = 0f;
        if (canvasRect == null) return false;
        var c = new Vector3[4];
        canvasRect.GetWorldCorners(c);     // 0 左下、1 左上、2 右上、3 右下
        topMid = (c[1] + c[2]) * 0.5f;
        widthWorld = Vector3.Distance(c[1], c[2]);
        rotation = canvasRect.rotation;
        return widthWorld > 1e-6f;
    }

    // 說明欄下緣中點(畫布下緣再往下 Below Panel Units),給字幕黏在下方用
    public bool TryGetBottomEdge(out Vector3 bottomMid, out Quaternion rotation, out float widthWorld)
    {
        bottomMid = Vector3.zero; rotation = Quaternion.identity; widthWorld = 0f;
        if (canvasRect == null) return false;
        var c = new Vector3[4];
        canvasRect.GetWorldCorners(c);
        widthWorld = Vector3.Distance(c[1], c[2]);
        if (widthWorld < 1e-6f) return false;
        float unitToWorld = widthWorld / Mathf.Max(1f, canvasRect.rect.width);
        rotation = canvasRect.rotation;
        bottomMid = (c[0] + c[3]) * 0.5f - (rotation * Vector3.up) * (belowPanelUnits * unitToWorld);
        return true;
    }

    // 字幕黏在下方時多佔的高度(這塊面板那個距離的實際公尺)。算進「不要埋進地裡」「在按鈕上方」,面板會往上抬
    float extraBelowMeters;
    public void SetExtraBelow(float meters)
    {
        if (Mathf.Abs(meters - extraBelowMeters) < 0.003f) return;
        extraBelowMeters = meters;
        if (IsShown && head != null) Place(false);   // 重算高度,按鈕不動
    }

    void Awake()
    {
        if (!all.Contains(this)) all.Add(this);
        var canvas = GetComponentInChildren<Canvas>(true);
        if (canvas != null) canvasRect = canvas.GetComponent<RectTransform>();
        if (drawOnTop && canvas != null) MakeDrawOnTop(canvas.gameObject);
        SetContentVisible(false);
    }

    // UI 和 TextMeshPro 的 shader 都用 unity_GUIZTestMode 當 ZTest:改成 Always 就不會被場景擋住
    public static void MakeDrawOnTop(GameObject root)
    {
        var copies = new System.Collections.Generic.Dictionary<Material, Material>();
        Material OnTop(Material src)
        {
            if (src == null) return null;
            if (!copies.TryGetValue(src, out var m))
            {
                m = new Material(src) { name = src.name + " (最上層)" };
                m.SetInt("unity_GUIZTestMode", (int)UnityEngine.Rendering.CompareFunction.Always);
                m.renderQueue = 4000;
                copies[src] = m;
            }
            return m;
        }
        foreach (var g in root.GetComponentsInChildren<UnityEngine.UI.Graphic>(true))
        {
            if (g is TMP_Text t)
            {
                var fm = t.fontSharedMaterial;
                if (fm != null) t.fontSharedMaterial = OnTop(fm);
            }
            else g.material = OnTop(g.material);
        }
        foreach (var c in root.GetComponentsInChildren<Canvas>(true)) c.sortingOrder = Mathf.Max(c.sortingOrder, 100);
    }

    void OnEnable() => GuideEvents.Raised += OnGuideEvent;
    void OnDestroy()
    {
        all.Remove(this);
        if (button != null) Destroy(button.gameObject);
    }

    void OnDisable()
    {
        GuideEvents.Raised -= OnGuideEvent;
        if (IsShown) SetMovementLock(false);
    }

    void Start()
    {
        if (showOnStart) pendingShowAt = Time.time + showOnStartDelay;
    }

    int lastStep = -1;

    void Update()
    {
        if (showAtStepNumber > 0 && runner != null && runner.IsRunning && runner.StepIndex != lastStep)
        {
            lastStep = runner.StepIndex;
            if (runner.StepIndex + 1 == showAtStepNumber) pendingShowAt = Time.time + 0.3f;
            else if (IsShown) Hide();
        }
        if (pendingShowAt >= 0f && Time.time >= pendingShowAt && HeadReady())
        {
            pendingShowAt = -1f;
            Show();
        }
    }

    void OnGuideEvent(string ev)
    {
        if (!string.IsNullOrWhiteSpace(showOnEvent) && ev == showOnEvent.Trim() && !IsShown) Show();
        else if (IsShown && ev == StartEventName) Press();
    }

    bool HeadReady()
    {
        ResolvePlayer();
        if (head == null) return false;
        // 追蹤還沒開始時頭在原點;最多等 2 秒(Editor 沒接頭盔時頭一直在原點)
        return head.localPosition.sqrMagnitude > 0.0001f || Time.time > pendingShowAt + 2f;
    }

    void ResolvePlayer()
    {
        if (rig == null) rig = GuideRigUtil.FindRig();
        if (head == null) head = GuideRigUtil.ResolveHead(null, rig);
    }

    float PlayerScale()
    {
        if (rig != null && rig.trackingSpace != null) return rig.trackingSpace.lossyScale.x;
        return rig != null ? rig.transform.lossyScale.x : 1f;
    }

    // 擺到眼前並顯示。之後不會再移動,要換位置就再呼叫一次 Show()。
    public void Show()
    {
        ResolvePlayer();
        if (head == null) { Debug.LogWarning("[InfoPanel] 找不到頭(OVRCameraRig),面板不會出現。", this); return; }
        if (!string.IsNullOrEmpty(title) && titleText != null) titleText.text = title;
        if (!string.IsNullOrEmpty(body) && bodyText != null) bodyText.text = body;

        currentYaw = targetYaw = HeadYaw();
        yawVelocity = 0f;
        following = false;
        if (showStartButton) EnsureButton();
        else if (button != null) button.gameObject.SetActive(false);
        Place(true);

        SetContentVisible(true);
        CancelInvoke(nameof(EnableButton));
        CancelInvoke(nameof(Hide));
        if (showStartButton)
        {
            button.gameObject.SetActive(false);
            Invoke(nameof(EnableButton), buttonDelaySeconds);
        }
        else if (autoHideSeconds > 0f) Invoke(nameof(Hide), autoHideSeconds);
        IsShown = true;
        SetMovementLock(true);
        CancelInvoke(nameof(SpeakBody));
        shownAt = Time.time;
        if (speakBody) Invoke(nameof(SpeakBody), voiceDelaySeconds);
    }

    // 語音收集工具(VoiceTools)也用這個:念的內容 = 畫面上的下方說明
    public string SpokenText => !string.IsNullOrEmpty(body) ? body : bodyText != null ? bodyText.text : "";

    AudioSource voiceSource;

    void SpeakBody()
    {
        if (!IsShown) return;
        var guide = VoiceGuide.Active;
        if (guide == null || guide.bank == null) return;
        var e = guide.bank.Find(SpokenText);
        if (e == null || e.clip == null) { Debug.Log($"[InfoPanel] {name} 說明沒有語音", this); return; }
        // AI 引導正在說話(例如「小心，天敵追出來了！」):等它講完再念,最多等 Voice Wait Max Seconds
        if (VoiceGuide.AnyVoicePlaying(voiceSource) && Time.time - shownAt < voiceWaitMaxSeconds) { Invoke(nameof(SpeakBody), 0.2f); return; }
        if (voiceSource == null)
        {
            voiceSource = gameObject.AddComponent<AudioSource>();
            voiceSource.playOnAwake = false;
            voiceSource.spatialBlend = 0f;
            voiceSource.priority = 0;
            voiceSource.dopplerLevel = 0f;
        }
        if (guide.IsSpeaking) guide.Stop("說明面板開始念");   // 等太久了:不要兩段語音疊在一起
        VoiceGuide.Claim(voiceSource, "說明面板 " + name);   // 一次只有一個語音:停掉其他正在播的
        voiceSource.Stop();
        voiceSource.clip = e.clip;
        voiceSource.volume = voiceVolume;
        voiceSource.Play();
        Debug.Log($"[InfoPanel] {name} 念說明 {e.id}({e.clip.length:F1} 秒)", this);
    }

    void StopVoice()
    {
        CancelInvoke(nameof(SpeakBody));
        if (voiceSource != null && voiceSource.isPlaying) voiceSource.Stop();
    }

    float currentYaw, targetYaw, yawVelocity, buttonYaw;
    bool following;

    float HeadYaw()
    {
        Vector3 f = Vector3.ProjectOnPlane(head.forward, Vector3.up);
        if (f.sqrMagnitude < 1e-6f) f = Vector3.ProjectOnPlane(head.up, Vector3.up);
        return f.sqrMagnitude < 1e-6f ? currentYaw : Mathf.Atan2(f.x, f.z) * Mathf.Rad2Deg;
    }

    // 跟著目光:頭轉超過 Follow Angle 度,面板(和按鈕)才平滑轉到頭前方;位置跟著頭
    void LateUpdate()
    {
        if (!IsShown || !followHead || head == null) return;
        // 低頭看按鈕、伸手去碰時,頭的水平方向會亂跳:低頭超過約 35° 就不跟
        if (head.forward.y < -lookDownIgnore) { Place(ButtonLeftBehind()); return; }
        float hy = HeadYaw();
        float diff = Mathf.Abs(Mathf.DeltaAngle(currentYaw, hy));
        if (!following && diff > followAngleDegrees) following = true;
        if (following)
        {
            targetYaw = hy;
            if (diff < 2f) following = false;
        }
        currentYaw = Mathf.SmoothDampAngle(currentYaw, targetYaw, ref yawVelocity, 0.35f);
        // 按鈕固定在出現的位置(伸手去碰時不會跑掉);只有面板已經轉開很多(轉身)或玩家被移走才重擺
        Place(Mathf.Abs(Mathf.DeltaAngle(buttonYaw, currentYaw)) > buttonRecenterDegrees || ButtonLeftBehind());
    }

    [Tooltip("頭離按鈕擺放時的位置超過幾公尺(實際公尺,水平)就把按鈕重擺到胸前。\n" +
             "2026-12-21:面板在玩家爬出窗戶的動畫中出現,爬完被移到窗外、視角又重設轉 -99°,按鈕留在原地離手 1~1.8 m")]
    public float buttonRecenterMeters = 0.35f;
    Vector3 buttonHeadPos;

    bool ButtonLeftBehind()
    {
        if (!showStartButton || button == null || head == null) return false;
        float s = PlayerScale();
        Vector3 d = head.position - buttonHeadPos; d.y = 0f;
        if (d.magnitude > buttonRecenterMeters * s) return true;
        // 按鈕跑到頭後面或太遠(視角重設、被瞬移)
        Vector3 toB = button.transform.position - head.position;
        return toB.magnitude > (buttonForwardMeters + 0.4f) * s;
    }

    // 依 currentYaw 把面板擺到頭前方;placeButton = 按鈕也重擺
    void Place(bool placeButton)
    {
        float s = PlayerScale();
        Vector3 fwd = Quaternion.Euler(0f, currentYaw, 0f) * Vector3.forward;

        // 前面有牆:拉近到牆前,整塊等比例縮小(看起來一樣大)
        float clear = GuideRigUtil.ClearDistance(head.position, fwd, (distanceMeters + wallMarginMeters) * s) / s;
        float dist = Mathf.Clamp(clear - wallMarginMeters, minDistanceMeters, distanceMeters);
        float f = dist / distanceMeters;

        // 根物件:縮放 = 玩家縮放,底下的東西都用實際公尺
        if (transform.parent != null) transform.SetParent(null, true);
        transform.position = head.position + fwd * (dist * s) + Vector3.up * (heightMeters * f * s);
        transform.rotation = Quaternion.LookRotation(fwd, Vector3.up) * Quaternion.Euler(-tiltDegrees, 0f, 0f);
        transform.localScale = Vector3.one * (s * f);

        float k = 0f;
        float below = 0f;
        if (canvasRect != null)
        {
            float w = Mathf.Max(1f, canvasRect.rect.width);
            k = widthMeters / w;                  // 畫布 1 單位 = 幾公尺
            canvasRect.localPosition = Vector3.zero;
            canvasRect.localRotation = Quaternion.identity;
            canvasRect.localScale = Vector3.one * k;

            // 下緣(含下方說明欄)不要埋進地裡:玩家趴在地上、前面是上坡時往上抬
            below = (canvasRect.rect.height * 0.5f + belowPanelUnits) * k * s * f + extraBelowMeters * s * f;
            Vector3 bottom = transform.position - transform.up * below;
            if (liftAboveGround)
            {
                Vector3 lifted = GuideRigUtil.KeepAboveGround(bottom, head.position.y, 0.02f * s, widthMeters * 0.4f * s * f);
                transform.position += Vector3.up * (lifted.y - bottom.y);
            }
        }

        if (showStartButton && placeButton && button != null) PlaceButton(fwd, clear, s);
        if (showStartButton && button != null && canvasRect != null) KeepPanelAboveButton(below, s);
    }

    [Tooltip("從眼睛看過去,按鈕上緣和面板下緣(含說明欄)之間至少留多少(按鈕那個距離的實際公尺)。按鈕被抬離地面時面板跟著往上抬,不會疊在一起")]
    public float buttonPanelGapMeters = 0.06f;

    // 從眼睛看:面板下緣要在按鈕上緣的上方,不然按鈕會蓋在面板上(趴在地上時按鈕被抬離地面最常發生)
    void KeepPanelAboveButton(float below, float s)
    {
        Vector3 toB = button.transform.position - head.position;
        float hB = new Vector2(toB.x, toB.z).magnitude;
        if (hB < 1e-4f) return;
        float slope = (toB.y + (buttonSizeMeters.y * 0.5f + buttonPanelGapMeters) * s) / hB;
        Vector3 toP = transform.position - transform.up * below - head.position;
        float hP = new Vector2(toP.x, toP.z).magnitude;
        float needY = slope * hP;
        if (toP.y < needY) transform.position += Vector3.up * (needY - toP.y);
    }

    void PlaceButton(Vector3 fwd, float clear, float s)
    {
        // 按鈕:伸手碰得到的胸口前方,面向眼睛,不埋進地裡(按鈕不掛在面板底下,面板移動時不會跟著晃)
        buttonYaw = currentYaw;
        buttonHeadPos = head.position;
        float bf = Mathf.Min(buttonForwardMeters, Mathf.Max(0.15f, clear - wallMarginMeters));
        Vector3 buttonPos = head.position + fwd * (bf * s) - Vector3.up * (buttonBelowEyeMeters * s);
        buttonPos = GuideRigUtil.KeepAboveGround(buttonPos, head.position.y, (buttonSizeMeters.y * 0.5f + buttonAboveGroundMeters) * s, (buttonSizeMeters.x * 0.5f + 0.02f) * s);
        button.transform.position = buttonPos;
        button.transform.localScale = Vector3.one * s;
        button.transform.rotation = Quaternion.LookRotation(buttonPos - head.position, Vector3.up);
    }

    const string LockReason = "說明面板顯示中";
    LizardLocomotion locomotion;

    void SetMovementLock(bool on)
    {
        if (!lockMovementWhileShown) return;
        if (locomotion == null) locomotion = FindFirstObjectByType<LizardLocomotion>();
        if (locomotion == null) return;
        if (on) { if (locomotion.MoveBlockedBy == null) locomotion.MoveBlockedBy = LockReason; }
        else if (locomotion.MoveBlockedBy == LockReason) locomotion.MoveBlockedBy = null;
    }

    public void Hide()
    {
        CancelInvoke(nameof(EnableButton));
        CancelInvoke(nameof(Hide));
        SetContentVisible(false);
        if (button != null) button.gameObject.SetActive(false);
        StopVoice();
        IsShown = false;
        SetMovementLock(false);
    }

    bool buttonOnTop;
    void EnableButton()
    {
        if (!IsShown || button == null) return;
        button.gameObject.SetActive(true);
        if (drawOnTop && !buttonOnTop) { buttonOnTop = true; MakeDrawOnTop(button.gameObject); }
    }

    void Press()
    {
        Hide();
        onStart?.Invoke();
    }

    void EnsureButton()
    {
        if (button != null) return;
        var go = new GameObject("開始按鈕");
        go.SetActive(false);                       // 先設好欄位,啟用時 GuidePokeButton.Awake 才建外觀
        button = go.AddComponent<GuidePokeButton>();
        button.eventName = StartEventName;
        button.label = startLabel;
        button.font = font;
        button.runner = null;
        button.placement = GuidePokeButton.Placement.Manual;
        button.sizeMeters = buttonSizeMeters;
        button.touchRadiusMeters = Mathf.Min(buttonSizeMeters.x, buttonSizeMeters.y) * 0.9f;
        button.hintUntilOwnPresses = 1;   // 每塊說明面板的「開始」都提醒一次
        button.logHandsEverySeconds = logHandsEverySeconds;
        button.rig = rig;
        button.head = head;
    }

    void SetContentVisible(bool on)
    {
        if (canvasRect != null) canvasRect.gameObject.SetActive(on);
    }
}
