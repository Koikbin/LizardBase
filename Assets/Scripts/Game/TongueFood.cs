using System.Collections.Generic;
using UnityEngine;

// 舌頭可以吃的靜態物件:森林水珠(整顆吞)、地洞礦石(一次咬下一小塊)。
// 掛在物件上即可,TongueTrigger 會自動找到。
//   水珠:Kind = Water,Swallow Whole 打勾,Bites = 1 → 舌尖碰到就整顆黏住,縮回吃掉
//   礦石:Kind = OreEnergy,Swallow Whole 不勾,Bites = 3 → 每次咬下一小塊礦石,咬完變暗
//        拖拽效果(Drag Effect):舌頭黏住後收回,礦石以另一端為支點朝舌頭彎過來,
//        拉到極限「啵」一聲斷下一小塊黏在舌頭上,礦石彈回原位晃幾下
public class TongueFood : MonoBehaviour, ITongueEdible
{
    public static readonly List<TongueFood> All = new List<TongueFood>();
    // 任何一顆被吃了一口(水珠一口就吃完)。參數 = 被吃的那顆。給關卡計數用(例如 MissionHub 森林關數水珠)
    public static event System.Action<TongueFood> AnyEaten;

    [Header("資源")]
    public ResourceKind kind = ResourceKind.Water;
    public float amountPerBite = 1f;
    [Min(1)] public int bites = 1;

    [Header("吃法")]
    [Tooltip("打勾 = 整個物件黏在舌尖上被吞掉(水珠);不勾 = 咬下一小塊,本體留在原地(礦石)")]
    public bool swallowWhole = true;
    [Tooltip("舌尖離物件表面多近算碰到(公尺)")]
    public float catchPadding = 0.1f;
    [Tooltip("吃完後幾秒重生,0 = 不重生")]
    public float respawnSeconds = 0f;
    [Tooltip("整顆吞的東西吃下去後慢慢縮小消失:秒數 = Base + 直徑(公尺) x Per Meter")]
    public float shrinkBaseSeconds = 0.5f;
    public float shrinkSecondsPerMeter = 2f;
    [Tooltip("打勾 = 舌頭碰到時,水珠留在原本的位置(葉子、藤蔓上)慢慢縮小消失,不會被舌頭帶走")]
    public bool shrinkInPlace = true;

    [Header("拖拽效果(Swallow Whole 不勾時)")]
    [Tooltip("舌頭黏住後收回時,礦石朝舌頭彎過來,拉到極限才斷下一小塊")]
    public bool dragEffect = true;
    [Tooltip("最多彎幾度")]
    public float dragMaxTiltDeg = 25f;
    [Tooltip("舌頭想拉的角度超過這個就斷(要比 Drag Max Tilt Deg 大)")]
    public float dragBreakDeg = 32f;
    [Tooltip("舌尖比黏住的點離支點更遠多少(公尺,世界座標,往外拉長)就斷;往下壓或往旁邊拉看角度")]
    public float dragBreakDistance = 0.12f;
    [Tooltip("斷掉後彈回去的彈力和阻尼(越大越快停)")]
    public float springStiffness = 160f;
    public float springDamping = 9f;

    [Header("咬一口的外觀(Swallow Whole 不勾時)")]
    public Material chunkMaterial;
    public float chunkSize = 0.06f;
    [Tooltip("咬完時的顏色亮度(原本顏色的幾倍,0 = 全黑)")]
    [Range(0f, 1f)] public float depletedBrightness = 0.2f;
    [Tooltip("咬完時的發光強度(原本發光的幾倍)。礦石的亮主要來自發光,這個要壓低才看得出變暗")]
    [Range(0f, 1f)] public float depletedGlow = 0.05f;
    [Tooltip("咬完時的不透明度(1 = 完全不透明)。水晶材質本身是透明的,發光變暗後會幾乎看不見,所以咬完要變實心")]
    [Range(0f, 1f)] public float depletedOpacity = 1f;
    [Tooltip("打勾 = 每咬一口就暗一階(3 口 = 暗三次),咬完最暗;不勾 = 咬完才一次變暗")]
    public bool dimEachBite = true;

    static readonly Collider[] overlap = new Collider[32];
    static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
    static readonly int ColorId = Shader.PropertyToID("_Color");
    static readonly int EmissionColorId = Shader.PropertyToID("_EmissionColor");

    Renderer[] renderers;
    Collider[] colliders;
    int bitesLeft;
    Transform holder;
    Vector3 holdOffset;
    Vector3 homePosition;
    Transform chunk;
    Vector3 homeScale;
    Quaternion homeRotation;
    Coroutine shrinking;

    // 拖拽狀態
    bool pulling;              // 黏住、還沒斷
    Vector3 dragPivot;         // 支點(礦石另一端,世界座標)
    Vector3 dragGrabLocal;     // 黏住的點(礦石本地座標)
    Vector3 dragGrabHome;      // 黏住的點(礦石沒彎時,世界座標)
    Vector3 dragAxis = Vector3.up;
    float dragAngle, dragAngVel;   // 目前彎的角度、角速度(斷掉後用彈簧彈回去)

    public int BitesLeft => bitesLeft;
    public float TotalAmount => bites * amountPerBite;
    public bool IsDepleted => bitesLeft <= 0;
    public string DisplayName => name;
    public bool CanBeCaught => isActiveAndEnabled && bitesLeft > 0 && holder == null;

    void Awake()
    {
        renderers = GetComponentsInChildren<Renderer>(true);
        colliders = GetComponentsInChildren<Collider>(true);
        bitesLeft = bites;
        homePosition = transform.position;
        homeScale = transform.localScale;
        homeRotation = transform.rotation;
    }

    void OnEnable() { All.Add(this); }
    void OnDisable() { All.Remove(this); }

    void LateUpdate()
    {
        if (!swallowWhole && dragEffect) UpdateDrag();
        if (holder == null) return;
        if (swallowWhole) { if (!shrinkInPlace) transform.position = holder.position + holdOffset; }
        else if (chunk != null) chunk.position = holder.position;
    }

    // ---- 拖拽 ----
    void BeginDrag(Transform tip)
    {
        // 還在晃的話先回到原位,再量支點
        transform.SetPositionAndRotation(homePosition, homeRotation);
        Bounds b = WorldBounds();
        Vector3 grab = tip.position;
        // 支點 = 從黏住的點穿過中心,到礦石另一邊的外框
        Vector3 dir = b.center - grab;
        if (dir.sqrMagnitude < 1e-6f) dir = Vector3.down;
        float t = float.MaxValue;
        for (int i = 0; i < 3; i++)
            if (Mathf.Abs(dir[i]) > 1e-5f) t = Mathf.Min(t, b.extents[i] / Mathf.Abs(dir[i]));
        dragPivot = b.center + dir * (t == float.MaxValue ? 1f : t);
        dragGrabLocal = transform.InverseTransformPoint(grab);
        dragGrabHome = grab;
        dragAngle = 0f;
        dragAngVel = 0f;
        pulling = true;
    }

    void UpdateDrag()
    {
        if (pulling && holder != null)
        {
            Vector3 from = dragGrabHome - dragPivot;
            Vector3 to = holder.position - dragPivot;
            float want = Vector3.Angle(from, to);
            Vector3 axis = Vector3.Cross(from, to);
            if (axis.sqrMagnitude > 1e-8f) dragAxis = axis.normalized;
            dragAngle = Mathf.Min(want, dragMaxTiltDeg);
            ApplyTilt();
            // 拉到極限 → 斷下一小塊
            float stretch = to.magnitude - from.magnitude;   // 往外拉長多少
            if (want >= dragBreakDeg || stretch > dragBreakDistance)
                BreakOff();
            return;
        }
        if (dragAngle == 0f && dragAngVel == 0f) return;
        // 斷掉後(或放開)彈回原位,晃幾下才停
        float dt = Time.deltaTime;
        if (dt <= 0f) return;
        // 拆成小步算,幀率低的時候彈簧也不會爆掉
        int steps = Mathf.Clamp(Mathf.CeilToInt(dt / 0.005f), 1, 200);
        float h = dt / steps;
        for (int i = 0; i < steps; i++)
        {
            dragAngVel += (-springStiffness * dragAngle - springDamping * dragAngVel) * h;
            dragAngle += dragAngVel * h;
        }
        if (Mathf.Abs(dragAngle) < 0.05f && Mathf.Abs(dragAngVel) < 0.5f) { dragAngle = 0f; dragAngVel = 0f; }
        ApplyTilt();
    }

    [Tooltip("每咬一口(斷下一小塊)時額外給的晃動(度/秒)。舌頭收很快、還沒彎就斷時也看得到礦石晃一下")]
    public float biteWobble = 220f;

    // 斷下來的瞬間踢一下彈簧:沒彎過的話,晃動方向 = 垂直於舌頭方向
    void Kick()
    {
        if (biteWobble <= 0f) return;
        if (Mathf.Abs(dragAngle) < 1f)
        {
            Vector3 toTip = (holder != null ? holder.position : dragGrabHome) - WorldBounds().center;
            Vector3 ax = Vector3.Cross(toTip.sqrMagnitude > 1e-8f ? toTip : Vector3.forward, Vector3.up);
            if (ax.sqrMagnitude > 1e-8f) dragAxis = ax.normalized;
            if (dragPivot == Vector3.zero) { Bounds b = WorldBounds(); dragPivot = b.center - Vector3.up * b.extents.y; }
        }
        dragAngVel += biteWobble;
    }

    void ApplyTilt()
    {
        Quaternion tilt = Quaternion.AngleAxis(dragAngle, dragAxis);
        transform.SetPositionAndRotation(dragPivot + tilt * (homePosition - dragPivot), tilt * homeRotation);
    }

    void BreakOff()
    {
        pulling = false;
        Kick();
        if (holder != null && chunk == null) chunk = CreateChunk(holder.position);
        OVRInput.SetControllerVibration(1f, 0.7f, OVRInput.Controller.RTouch);
        Invoke(nameof(StopBuzz), 0.12f);
    }

    void StopBuzz() => OVRInput.SetControllerVibration(0f, 0f, OVRInput.Controller.RTouch);

    Transform CreateChunk(Vector3 at)
    {
        var go = GameObject.CreatePrimitive(PrimitiveType.Sphere);
        go.name = $"{name}_Chunk";
        Destroy(go.GetComponent<Collider>());
        if (chunkMaterial != null) go.GetComponent<Renderer>().sharedMaterial = chunkMaterial;
        var t = go.transform;
        t.localScale = Vector3.one * chunkSize;
        t.position = at;
        return t;
    }

    public Bounds WorldBounds()
    {
        // 編輯器裡(沒進 Play)Awake 不會執行,這裡要自己抓;編輯器重新編譯後留下的舊清單可能是空的或過期,每次重抓
        if (renderers == null || !Application.isPlaying) renderers = GetComponentsInChildren<Renderer>(true);
        Bounds b = default;
        bool any = false;
        foreach (var r in renderers)
        {
            if (r == null || !r.enabled) continue;
            if (!any) { b = r.bounds; any = true; }
            else b.Encapsulate(r.bounds);
        }
        return any ? b : new Bounds(transform.position, Vector3.zero);
    }

    public float CatchValue(TongueTrigger tongue, Vector3 tip)
    {
        float pad = Mathf.Max(0.001f, catchPadding * (tongue != null ? tongue.SizeScale : 1f));
        float d = Mathf.Sqrt(WorldBounds().SqrDistance(tip));
        if (d > pad) return 2f;                        // 連外框都沒碰到

        // 有碰撞體的大物件(礦石):外框太粗略,要真的碰到碰撞體才算
        if (HasEnabledCollider())
        {
            int n = Physics.OverlapSphereNonAlloc(tip, pad, overlap, ~0, QueryTriggerInteraction.Ignore);
            for (int i = 0; i < n; i++)
                if (overlap[i].transform.IsChildOf(transform)) return 0.5f;
            return 2f;
        }
        return d / pad;
    }

    // 大水珠(Swallow Whole、口數 > 1):還沒到最後一口時,喝一口縮小一點,留在原地可以再喝
    bool IsSip => swallowWhole && bitesLeft > 1;

    public void OnCaught(Transform tip)
    {
        holder = tip;
        if (IsSip)
        {
            // 剩下的水量 → 體積比例 → 大小(立方根)
            float k = Mathf.Pow((bitesLeft - 1f) / bites, 1f / 3f);
            if (shrinking != null) StopCoroutine(shrinking);
            shrinking = StartCoroutine(ShrinkTo(k));
        }
        else if (swallowWhole)
        {
            holdOffset = transform.position - WorldBounds().center;
            SetColliders(false);
            // 留在原地:舌頭一碰到就開始在原本的位置縮小
            if (shrinkInPlace)
            {
                if (shrinking != null) StopCoroutine(shrinking);
                shrinking = StartCoroutine(ShrinkAway(null));
            }
        }
        else if (dragEffect)
            BeginDrag(tip);   // 先不咬下來:收舌頭時礦石跟著彎,拉到極限才斷
        else
            chunk = CreateChunk(tip.position);
    }

    public void OnEaten()
    {
        if (pulling) BreakOff();   // 舌頭收太快、還沒拉到極限就回到嘴邊:直接斷
        Vector3 where = holder != null ? holder.position : transform.position;
        Transform mouth = holder;
        holder = null;
        bitesLeft--;
        LizardResources.Add(kind, amountPerBite, where);
        AnyEaten?.Invoke(this);
        if (swallowWhole && bitesLeft > 0) return;   // 大水珠還沒喝完:已經縮小了,留在原地

        if (swallowWhole && !shrinkInPlace)
        {
            if (shrinking != null) StopCoroutine(shrinking);
            shrinking = StartCoroutine(ShrinkAway(mouth));
        }
        // shrinkInPlace:碰到時已經開始在原地縮小,縮完自己消失
        else
        {
            if (chunk != null) Destroy(chunk.gameObject);
            chunk = null;
            UpdateDim();
        }

        if (bitesLeft <= 0 && respawnSeconds > 0f) Invoke(nameof(Respawn), respawnSeconds);
    }

    // 喝一口:繞著水珠中心縮到原本大小的 k 倍(不消失)
    System.Collections.IEnumerator ShrinkTo(float k)
    {
        Bounds b = WorldBounds();
        float startK = homeScale.x != 0f ? transform.localScale.x / homeScale.x : 1f;
        Vector3 unitOffset = (b.center - transform.position) / Mathf.Max(0.0001f, startK);   // 原點到中心(原本大小時)
        Vector3 anchor = b.center;
        const float seconds = 0.35f;
        for (float t = 0f; t <= seconds; t += Time.deltaTime)
        {
            float kk = Mathf.Lerp(startK, k, Mathf.SmoothStep(0f, 1f, t / seconds));
            transform.localScale = homeScale * kk;
            transform.position = anchor - unitOffset * kk;
            yield return null;
        }
        transform.localScale = homeScale * k;
        transform.position = anchor - unitOffset * k;
        shrinking = null;
    }

    // 慢慢縮小,縮完才消失;大顆的水珠縮比較久。mouth = null:繞著自己的中心在原地縮小;有 mouth:黏在嘴邊縮小
    System.Collections.IEnumerator ShrinkAway(Transform mouth)
    {
        Bounds b = WorldBounds();
        float size = Mathf.Max(b.size.x, Mathf.Max(b.size.y, b.size.z));
        float seconds = Mathf.Clamp(shrinkBaseSeconds + size * shrinkSecondsPerMeter, 0.3f, 3f);
        Vector3 startScale = transform.localScale;
        Vector3 pivotToCenter = b.center - transform.position;   // 模型原點不在水珠中心,縮放時要繞中心縮
        Vector3 anchor = b.center;
        for (float t = 0f; t < seconds; t += Time.deltaTime)
        {
            if (mouth != null) anchor = mouth.position;
            float k = 1f - Mathf.SmoothStep(0f, 1f, t / seconds);
            transform.localScale = startScale * k;
            transform.position = anchor - pivotToCenter * k;
            yield return null;
        }
        SetVisible(false);
        transform.localScale = homeScale;
        transform.position = homePosition;
        shrinking = null;
    }

    // 重來時:回到指定的剩餘口數(0 = 吃完了)
    public void RestoreState(int bitesLeftValue)
    {
        CancelInvoke(nameof(Respawn));
        if (shrinking != null) { StopCoroutine(shrinking); shrinking = null; }
        if (chunk != null) { Destroy(chunk.gameObject); chunk = null; }
        holder = null;
        pulling = false;
        dragAngle = 0f;
        dragAngVel = 0f;
        transform.localScale = homeScale;
        transform.SetPositionAndRotation(homePosition, homeRotation);
        bitesLeft = Mathf.Clamp(bitesLeftValue, 0, bites);
        bool gone = swallowWhole && bitesLeft <= 0;
        SetVisible(!gone);
        SetColliders(!gone);
        UpdateDim();
    }

    void Respawn()
    {
        bitesLeft = bites;
        transform.localScale = homeScale;
        transform.position = homePosition;
        SetVisible(true);
        SetColliders(true);
        ClearTint();
    }

    bool HasEnabledCollider()
    {
        if (colliders == null) colliders = GetComponentsInChildren<Collider>(true);
        foreach (var c in colliders) if (c != null && c.enabled) return true;
        return false;
    }

    void SetVisible(bool v) { foreach (var r in renderers) if (r != null) r.enabled = v; }
    void SetColliders(bool v) { foreach (var c in colliders) if (c != null) c.enabled = v; }

    // 礦石變暗:照已經咬掉的比例,把顏色和發光一起壓暗(水珠不變暗)
    void UpdateDim()
    {
        if (swallowWhole || bites <= 0) { ClearTint(); return; }
        float eaten = 1f - (float)Mathf.Max(0, bitesLeft) / bites;   // 0 = 沒咬過,1 = 咬完
        float t = dimEachBite ? eaten : (bitesLeft <= 0 ? 1f : 0f);
        if (t <= 0f) { ClearTint(); return; }
        SetDim(Mathf.Lerp(1f, depletedBrightness, t), Mathf.Lerp(1f, depletedGlow, t), t);
    }

    // 用材質原本的顏色乘上倍率,透明度往 Depleted Opacity 靠(t = 咬掉的比例);發光也一起乘
    void SetDim(float brightness, float glow, float t)
    {
        var mpb = new MaterialPropertyBlock();
        foreach (var r in renderers)
        {
            if (r == null) continue;
            var m = r.sharedMaterial;
            if (m == null) continue;
            r.GetPropertyBlock(mpb);
            if (m.HasProperty(BaseColorId)) mpb.SetColor(BaseColorId, Dim(m.GetColor(BaseColorId), brightness, t));
            if (m.HasProperty(ColorId)) mpb.SetColor(ColorId, Dim(m.GetColor(ColorId), brightness, t));
            if (m.HasProperty(EmissionColorId)) mpb.SetColor(EmissionColorId, Scale(m.GetColor(EmissionColorId), glow));
            r.SetPropertyBlock(mpb);
        }
    }

    static Color Scale(Color c, float k) => new Color(c.r * k, c.g * k, c.b * k, c.a);
    Color Dim(Color c, float k, float t) => new Color(c.r * k, c.g * k, c.b * k, Mathf.Lerp(c.a, depletedOpacity, t));

    void ClearTint() { foreach (var r in renderers) if (r != null) r.SetPropertyBlock(null); }

    void OnDrawGizmosSelected()
    {
        Gizmos.color = kind == ResourceKind.Water ? Color.cyan : kind == ResourceKind.OreEnergy ? Color.magenta : Color.green;
        Bounds b = WorldBounds();
        Gizmos.DrawWireCube(b.center, b.size + Vector3.one * catchPadding * 2f);
    }
}
