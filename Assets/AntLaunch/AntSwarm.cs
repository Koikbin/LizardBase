using UnityEngine;

// 螞蟻群:所有噴出去的螞蟻都在這裡,用陣列記錄(物件池),不再每隻一個 GameObject。
// - 彈道用公式算(和之前的 AntProjectile 一樣),每幀從上一點到這一點做 Linecast。
//   先檢查有沒有穿過 AntHitVolume(天敵,沒有碰撞體)= hit_volume,螞蟻消失;
//   碰到 AntTarget = 命中,停在命中點;碰到其他東西(地面)= 沒命中,回收;飛超過 maxFlightSeconds = 超時,回收。
// - 同時存在(飛行中 + 黏在靶上)最多 maxAntsAlive 隻,超過就回收最舊的;回收到還在飛的會回報 "recycled"。
// - 畫面:一個極簡網格,Graphics.RenderMeshInstanced 一次畫完全部(1 次 draw call)。
// - 靶重新排列時(AntTargetRow.Rearranged)清掉黏在靶上的螞蟻。
public class AntSwarm : MonoBehaviour
{
    [Tooltip("同時存在的螞蟻上限(飛行中 + 黏在靶上)。Play 中改無效。最多 1023")]
    public int maxAntsAlive = 150;
    [Tooltip("螞蟻頭到尾的長度(世界單位)。Play 中改也有效(會重建網格)")]
    public float antLength = 0.05f;
    [Tooltip("頭盔上右手搖桿往上 / 往下:螞蟻變大 / 變小(每次 ×1.25 / ÷1.25)。Editor 用鍵盤 = / -")]
    public bool adjustSizeLive = true;
    [Tooltip("螞蟻的材質(要能 GPU Instancing)。留空會在執行時用 URP Lit 建一個")]
    public Material material;
    public Color fallbackColor = new Color(0.12f, 0.07f, 0.04f);
    public LayerMask hitMask = ~0;
    public float maxFlightSeconds = 8f;

    public struct Result
    {
        public int burstId;
        public int serial;
        public string result;          // hit / hit_volume / miss_ground / miss_timeout / recycled
        public AntHitVolume hitVolume; // result = hit_volume 時打中的受擊範圍(天敵)
        public float power01;
        public Vector3 origin, landing;
        public AntTarget hitTarget;
        public AntTarget closestTarget;
        public float closestApproach;  // 彈道離最近靶中心的距離,沒有靶時 -1
        public float flightSeconds;
    }

    public event System.Action<Result> Resolved;

    public int AliveCount { get; private set; }
    public int FlyingCount { get; private set; }

    enum State : byte { Free, Flying, Stuck }

    struct Ant
    {
        public State state;
        public int serial, burstId;
        public float power, gravity, t;
        public Vector3 p0, v0, prev, pos;
        public Quaternion rot;
        public float closest;
        public AntTarget closestTarget;
    }

    Ant[] ants;
    Matrix4x4[] matrices;
    Mesh mesh;
    float builtLength;
    Material runtimeMaterial;
    int nextSerial;

    void Awake()
    {
        maxAntsAlive = Mathf.Clamp(maxAntsAlive, 1, 1023);
        ants = new Ant[maxAntsAlive];
        matrices = new Matrix4x4[maxAntsAlive];
        RebuildMesh();
        if (material == null)
        {
            var shader = Shader.Find("Universal Render Pipeline/Lit");
            runtimeMaterial = new Material(shader != null ? shader : Shader.Find("Standard"));
            runtimeMaterial.SetColor("_BaseColor", fallbackColor);
            runtimeMaterial.color = fallbackColor;
            runtimeMaterial.enableInstancing = true;
        }
    }

    void OnEnable() { AntTargetRow.Rearranged += ClearStuck; }
    void OnDisable() { AntTargetRow.Rearranged -= ClearStuck; }

    void OnDestroy()
    {
        if (mesh != null) Destroy(mesh);
        if (runtimeMaterial != null) Destroy(runtimeMaterial);
    }

    // 噴出一隻。回傳流水號。
    public int Spawn(Vector3 origin, Vector3 velocity, float gravity, int burstId, float power01)
    {
        int slot = FindFreeSlot();
        ref Ant a = ref ants[slot];
        a.state = State.Flying;
        a.serial = ++nextSerial;
        a.burstId = burstId;
        a.power = power01;
        a.gravity = gravity;
        a.t = 0f;
        a.p0 = a.prev = a.pos = origin;
        a.v0 = velocity;
        a.rot = velocity.sqrMagnitude > 1e-8f ? Quaternion.LookRotation(velocity) : Quaternion.identity;
        a.closest = float.MaxValue;
        a.closestTarget = null;
        return a.serial;
    }

    int FindFreeSlot()
    {
        int oldest = 0;
        for (int i = 0; i < ants.Length; i++)
        {
            if (ants[i].state == State.Free) return i;
            if (ants[i].serial < ants[oldest].serial) oldest = i;
        }
        // 滿了:回收最舊的
        if (ants[oldest].state == State.Flying) Resolve(ref ants[oldest], "recycled", ants[oldest].pos, null);
        ants[oldest].state = State.Free;
        return oldest;
    }

    void RebuildMesh()
    {
        antLength = Mathf.Max(0.001f, antLength);
        if (mesh != null) Destroy(mesh);
        mesh = AntMeshFactory.Create(antLength);
        builtLength = antLength;
    }

    void UpdateSizeInput()
    {
        if (!adjustSizeLive) return;
        bool bigger = false, smaller = false;
        // 只有場景裡有 OVRManager(頭盔場景)才讀手把,Editor 測試場景沒有
        if (OVRManager.instance != null)
        {
            bigger |= OVRInput.GetDown(OVRInput.Button.PrimaryThumbstickUp, OVRInput.Controller.RTouch);
            smaller |= OVRInput.GetDown(OVRInput.Button.PrimaryThumbstickDown, OVRInput.Controller.RTouch);
        }
        var kb = UnityEngine.InputSystem.Keyboard.current;
        if (kb != null)
        {
            bigger |= kb.equalsKey.wasPressedThisFrame;
            smaller |= kb.minusKey.wasPressedThisFrame;
        }
        if (bigger) antLength *= 1.25f;
        if (smaller) antLength /= 1.25f;
        if (bigger || smaller) Debug.Log($"[AntLaunch] 螞蟻長度 = {antLength:F3}");
    }

    void Update()
    {
        UpdateSizeInput();
        if (!Mathf.Approximately(antLength, builtLength)) RebuildMesh();

        float dt = Time.deltaTime;
        int alive = 0, flying = 0;

        for (int i = 0; i < ants.Length; i++)
        {
            ref Ant a = ref ants[i];
            if (a.state == State.Flying)
            {
                a.t += dt;
                Vector3 p = a.p0 + a.v0 * a.t + 0.5f * a.gravity * a.t * a.t * Vector3.down;
                TrackClosest(ref a, a.prev, p);

                bool lineHit = Physics.Linecast(a.prev, p, out RaycastHit hit, hitMask, QueryTriggerInteraction.Ignore);

                // 先看有沒有打中受擊範圍(天敵),只算在碰到靶或地面之前的那一段
                if (HitAnyVolume(a.prev, lineHit ? hit.point : p, out AntHitVolume vol, out Vector3 vp))
                {
                    TrackClosest(ref a, a.prev, vp);
                    a.pos = vp;
                    vol.RegisterHit(vp);
                    Resolve(ref a, "hit_volume", vp, null, vol);
                    a.state = State.Free;      // 打中天敵的螞蟻直接消失
                }
                else if (lineHit)
                {
                    TrackClosest(ref a, a.prev, hit.point);
                    a.pos = hit.point;
                    var target = hit.collider.GetComponentInParent<AntTarget>();
                    if (target != null)
                    {
                        target.RegisterHit();
                        a.state = State.Stuck;     // 停在靶上
                        Resolve(ref a, "hit", hit.point, target);
                    }
                    else
                    {
                        Resolve(ref a, "miss_ground", hit.point, null);
                        a.state = State.Free;
                    }
                }
                else
                {
                    a.pos = p;
                    Vector3 v = a.v0 + a.gravity * a.t * Vector3.down;
                    if (v.sqrMagnitude > 1e-8f) a.rot = Quaternion.LookRotation(v);
                    a.prev = p;
                    if (a.t >= maxFlightSeconds)
                    {
                        Resolve(ref a, "miss_timeout", p, null);
                        a.state = State.Free;
                    }
                }
            }

            if (a.state != State.Free)
            {
                matrices[alive++] = Matrix4x4.TRS(a.pos, a.rot, Vector3.one);
                if (a.state == State.Flying) flying++;
            }
        }

        AliveCount = alive;
        FlyingCount = flying;

        if (alive > 0)
        {
            var rp = new RenderParams(material != null ? material : runtimeMaterial)
            {
                shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off,
                receiveShadows = false,
            };
            Graphics.RenderMeshInstanced(rp, mesh, 0, matrices, alive);
        }
    }

    // 線段 a-b 上離各靶中心最近的點
    static void TrackClosest(ref Ant ant, Vector3 a, Vector3 b)
    {
        Vector3 ab = b - a;
        float len2 = ab.sqrMagnitude;
        foreach (var target in AntTarget.All)
        {
            Vector3 c = target.Center;
            float k = len2 > 1e-8f ? Mathf.Clamp01(Vector3.Dot(c - a, ab) / len2) : 0f;
            float d = Vector3.Distance(a + ab * k, c);
            if (d < ant.closest) { ant.closest = d; ant.closestTarget = target; }
        }
    }

    static bool HitAnyVolume(Vector3 from, Vector3 to, out AntHitVolume best, out Vector3 bestPoint)
    {
        best = null;
        bestPoint = default;
        float bestD = float.MaxValue;
        foreach (var v in AntHitVolume.All)
        {
            if (!v.SegmentHit(from, to, out Vector3 pt)) continue;
            float d = (pt - from).sqrMagnitude;
            if (d < bestD) { bestD = d; best = v; bestPoint = pt; }
        }
        return best != null;
    }

    void Resolve(ref Ant a, string result, Vector3 landing, AntTarget hitTarget, AntHitVolume hitVolume = null)
    {
        Resolved?.Invoke(new Result
        {
            burstId = a.burstId,
            serial = a.serial,
            result = result,
            hitVolume = hitVolume,
            power01 = a.power,
            origin = a.p0,
            landing = landing,
            hitTarget = hitTarget,
            closestTarget = a.closestTarget,
            closestApproach = a.closestTarget != null ? a.closest : -1f,
            flightSeconds = a.t,
        });
    }

    // 清掉黏在靶上的螞蟻(飛行中的不動)
    public void ClearStuck()
    {
        if (ants == null) return;
        for (int i = 0; i < ants.Length; i++)
            if (ants[i].state == State.Stuck) ants[i].state = State.Free;
    }
}
