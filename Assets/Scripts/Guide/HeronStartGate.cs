using UnityEngine;

/// 天敵出發條件(場景1):天敵一開始關著(HeronThreat.heronEnabled = false),
/// 等到「吃掉硬碟」(引導事件 drive_eaten)而且玩家離開實驗室建築的範圍,才把天敵打開。
/// 天敵打開後就照 HeronThreat 原本的規則:玩家在天敵區域裡 → 等 Enter Delay 秒出發。
/// HeronGuideLines 會在這時說「天敵正在逼近 / 趕快跑」(只說一次)。
///
/// 為什麼要這個:場景1 的天敵區域(PredatorBoundary)把地洞出口、實驗室都包在裡面,
/// 不擋的話一出地洞天敵就會出發,不是在爬出實驗室的時候。
public class HeronStartGate : MonoBehaviour
{
    [Tooltip("留空 = 自動找場景裡的 HeronThreat")]
    public HeronThreat heron;
    [Tooltip("留空 = 自動找 LizardLocomotion 所在的玩家")]
    public Transform player;

    [Header("條件")]
    [Tooltip("收到這個引導事件後才算拿到資料。空的 = 不用等")]
    public string requiredEvent = "drive_eaten";
    [Tooltip("實驗室建築的範圍(世界座標)。玩家水平位置離開這個範圍才放天敵。預設 = 實驗室模型(島嶼/Layer0)碰撞體的外框")]
    public Bounds labBounds = new Bounds(new Vector3(-28.39f, 17.12f, -12.155f), new Vector3(3.5f, 1.84f, 4.71f));
    [Tooltip("離開範圍多遠(公尺,世界)才算出來了,避免在窗邊來回觸發")]
    public float exitMargin = 0.05f;

    [Header("開始時")]
    [Tooltip("勾選 = 一開始就把天敵關掉,等條件達成才打開")]
    public bool disableHeronAtStart = true;

    [Header("除錯")]
    public bool logEvents = true;

    bool gotEvent;
    bool released;

    void Awake()
    {
        if (heron == null) heron = FindFirstObjectByType<HeronThreat>();
        if (player == null)
        {
            var loco = FindFirstObjectByType<LizardLocomotion>();
            if (loco != null) player = loco.transform;
        }
        if (heron != null && disableHeronAtStart) heron.heronEnabled = false;
        gotEvent = string.IsNullOrEmpty(requiredEvent);
    }

    void OnEnable() { GuideEvents.Raised += OnGuideEvent; }
    void OnDisable() { GuideEvents.Raised -= OnGuideEvent; }

    void OnGuideEvent(string name)
    {
        if (gotEvent || name != requiredEvent) return;
        gotEvent = true;
        Log($"收到 {requiredEvent},等玩家離開實驗室");
    }

    void Update()
    {
        if (released || heron == null || player == null || !gotEvent) return;
        if (InsideLab(player.position)) return;
        released = true;
        heron.heronEnabled = true;
        Log($"玩家離開實驗室 {player.position:F2},天敵打開");
    }

    bool InsideLab(Vector3 p)
    {
        Vector3 c = labBounds.center, e = labBounds.extents;
        return Mathf.Abs(p.x - c.x) <= e.x + exitMargin && Mathf.Abs(p.z - c.z) <= e.z + exitMargin;
    }

    void OnDrawGizmosSelected()
    {
        Gizmos.color = new Color(1f, 0.4f, 0.2f, 0.8f);
        Gizmos.DrawWireCube(labBounds.center, labBounds.size);
    }

    void Log(string msg)
    {
        if (logEvents) Debug.Log("[HeronGate] " + msg, this);
    }
}
