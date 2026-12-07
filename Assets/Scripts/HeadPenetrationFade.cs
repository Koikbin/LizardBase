using UnityEngine;

// 防止視角鑽進石頭、植物、地面裡(穿模)。掛在 Player(有 CharacterController 的那個)上。
//
// 為什麼會穿模:碰撞只有 Player 的小膠囊(真實尺寸半徑約 25 公分),頭盔是玩家真的頭在動,
// 頭往前探、低頭彎腰超過膠囊範圍,相機就跑進碰撞體裡,看到石頭/地面的內部。
//
// 做法(VR 常見做法,不把視角硬推回來,推回來會暈、手的位置也會跳):
//   每一幀從膠囊中心往頭的位置做球形掃描,中間被擋住 = 頭鑽進東西了。
//   快碰到時畫面開始變暗,鑽進去一點就全黑;頭收回來就恢復。
// 變黑用 Meta 的 OVRScreenFade(畫在所有東西前面),沒有的話自動加在頭(CenterEyeAnchor)上。
// 距離都用「真實公尺」設定,會乘上目前的玩家縮放(含膨脹)。
public class HeadPenetrationFade : MonoBehaviour
{
    [Tooltip("頭(CenterEyeAnchor);空白 = 自動找 Main Camera")]
    public Transform head;
    [Tooltip("碰撞膠囊;空白 = 用同一個物件上的")]
    public CharacterController body;
    [Tooltip("哪些圖層算「會穿模的東西」。預設 = 一般射線圖層(不含 Ignore Raycast 的場地隱形邊界牆)")]
    public LayerMask mask = Physics.DefaultRaycastLayers;

    [Header("距離(真實公尺,會乘上玩家縮放)")]
    [Tooltip("頭的大小:這顆球碰到東西就算碰到")]
    public float headRadius = 0.06f;
    [Tooltip("離表面還有多遠就開始變暗")]
    public float warnDistance = 0.03f;
    [Tooltip("鑽進表面多深就全黑")]
    public float blackDepth = 0.05f;

    [Header("變暗速度")]
    [Tooltip("恢復亮度要幾秒(變暗是立刻的,才不會先看到石頭內部)")]
    public float recoverSeconds = 0.15f;

    [Header("目前狀態(唯讀)")]
    [Range(0f, 1f)] public float fade;
    public string blockedBy;

    readonly RaycastHit[] hits = new RaycastHit[16];
    OVRScreenFade screenFade;

    void Start()
    {
        if (body == null) body = GetComponent<CharacterController>();
        if (head == null && Camera.main != null) head = Camera.main.transform;
    }

    void OnDisable()
    {
        fade = 0f;
        if (screenFade != null) screenFade.SetExplicitFade(0f);
    }

    void LateUpdate()
    {
        if (head == null && Camera.main != null) head = Camera.main.transform;
        if (head == null || body == null) return;
        EnsureScreenFade();

        float target = Measure();
        // 變暗:立刻;恢復:慢慢亮
        fade = target >= fade ? target : Mathf.MoveTowards(fade, target, Time.deltaTime / Mathf.Max(0.01f, recoverSeconds));
        if (screenFade != null) screenFade.SetExplicitFade(fade);
    }

    // 0 = 沒事,1 = 全黑
    float Measure()
    {
        float s = head.lossyScale.x;                         // 真實公尺 → 世界單位(含膨脹)
        Vector3 origin = transform.TransformPoint(body.center);   // 膠囊中心:被碰撞擋著,一定在外面空的地方
        // 沼澤下沉是把 OVRCameraRig 往下移(故意的),檢查時把這段加回來,只看玩家自己的頭往哪裡探
        Vector3 headPos = head.position;
        Transform rig = RigUnderBody();
        if (rig != null && rig.localPosition.y < 0f) headPos -= transform.TransformVector(new Vector3(0f, rig.localPosition.y, 0f));
        Vector3 toHead = headPos - origin;
        float dist = toHead.magnitude;
        float radius = headRadius * s;
        float warn = warnDistance * s;
        blockedBy = null;
        if (dist < 1e-5f) return 0f;

        Vector3 dir = toHead / dist;
        int n = Physics.SphereCastNonAlloc(origin, radius, dir, hits, dist + warn, mask, QueryTriggerInteraction.Ignore);
        float nearest = float.MaxValue;
        for (int i = 0; i < n; i++)
        {
            var h = hits[i];
            if (h.distance <= 0f) continue;                       // 起點就重疊的(例如自己的舌頭)不算
            if (h.collider.transform.IsChildOf(transform)) continue;
            if (SwampZone.Instance != null && SwampZone.Instance.IsSwamp(h.collider)) continue;   // 沼澤下沉是故意的,不變黑
            if (h.distance < nearest) { nearest = h.distance; blockedBy = h.collider.transform.parent != null ? h.collider.transform.parent.name : h.collider.name; }
        }
        if (nearest == float.MaxValue) return 0f;

        float depth = dist - nearest;                             // 頭超過表面多少(負的 = 還沒碰到)
        return Mathf.Clamp01(Mathf.InverseLerp(-warn, blackDepth * s, depth));
    }

    // 頭往上找,直接掛在 Player 底下的那一層(OVRCameraRig)
    Transform RigUnderBody()
    {
        for (Transform t = head; t != null; t = t.parent)
            if (t.parent == transform) return t;
        return null;
    }

    void EnsureScreenFade()
    {
        if (screenFade != null) return;
        screenFade = head.GetComponent<OVRScreenFade>();
        if (screenFade == null)
        {
            screenFade = head.gameObject.AddComponent<OVRScreenFade>();
            screenFade.fadeOnStart = false;   // Start 還沒跑,這裡關掉就不會一開場整片黑再亮起來
        }
    }
}
