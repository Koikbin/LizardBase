using UnityEngine;

// 螞蟻群:所有噴出去的螞蟻都在這裡,用陣列記錄(物件池),不再每隻一個 GameObject。
// - 彈道用公式算(和之前的 AntProjectile 一樣),每幀從上一點到這一點做 Linecast。
//   先檢查有沒有穿過 AntHitVolume(天敵,沒有碰撞體)= hit_volume:
//     天敵接受(AcceptsStick)→ 螞蟻黏在打中的骨頭上,跟著天敵走路、後仰、轉脖子一起動,而且持續發光;
//     天敵被迫停住中(不接受)→ 閃一下就消失。
//   碰到 AntTarget = 命中,停在命中點;碰到其他東西(地面)= 沒命中,回收;飛超過 maxFlightSeconds = 超時,回收。
// - 每幀數每個 AntHitVolume 身上黏了幾隻,回報給它(ReportStuck);它被迫停住時照 AllowedStuck 一隻一隻放掉(閃一下消失)。
// - 同時存在(飛行中 + 黏住的)最多 maxAntsAlive 隻,超過就回收最舊的;天敵身上的螞蟻最後才回收。
//   回收到還在飛的會回報 "recycled"。
// - 畫面:螞蟻、光暈、閃光各用 Graphics.RenderMeshInstanced 一次畫完(最多 3 次 draw call)。
//   光暈和閃光用 Resources/AntGlowHalo.shader(面向鏡頭的圓形光暈,加法混合,不用 Bloom 後製)。
// - 靶重新排列時(AntTargetRow.Rearranged)清掉黏在靶上的螞蟻(天敵身上的不動)。
public class AntSwarm : MonoBehaviour
{
    [Tooltip("同時存在的螞蟻上限(飛行中 + 黏住的)。Play 中改無效。最多 1023")]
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

    [Header("光芒(天敵身上的螞蟻)")]
    [Tooltip("光的顏色(黃白色)。A = 不透明度")]
    public Color glowColor = new Color(1f, 0.9f, 0.55f, 0.85f);
    [Tooltip("黏住的螞蟻身上光暈的直徑,螞蟻長度的幾倍")]
    public float glowSize = 3f;
    [Tooltip("黏住時光暈一閃一閃的速度(次/秒)")]
    public float glowPulseHz = 1.5f;
    [Tooltip("光暈最暗時的亮度(最亮 = 1)")]
    [Range(0f, 1f)] public float glowPulseMin = 0.6f;
    [Tooltip("黏住的螞蟻本體也改成發光的顏色(不受光照,Resources/AntGlowSolid.shader)")]
    public bool glowBody = true;
    [Tooltip("打中 / 掉落那一瞬間閃光的直徑,螞蟻長度的幾倍")]
    public float flashSize = 4f;
    [Tooltip("閃光持續幾秒")]
    public float flashSeconds = 0.25f;
    [Tooltip("閃光亮度")]
    public float flashIntensity = 1.5f;
    [Tooltip("同時最多幾個閃光")]
    public int maxFlashes = 64;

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
    public int OnHeronCount { get; private set; }

    // Stuck = 黏在靶上(世界座標固定);OnHeron = 黏在天敵骨頭上(跟著動)
    enum State : byte { Free, Flying, Stuck, OnHeron }

    struct Ant
    {
        public State state;
        public int serial, burstId;
        public float power, gravity, t;
        public Vector3 p0, v0, prev, pos;
        public Quaternion rot;
        public float closest;
        public AntTarget closestTarget;
        // OnHeron
        public AntHitVolume volume;
        public Transform bone;
        public Vector3 localPos;
        public Quaternion localRot;
    }

    struct Flash
    {
        public Vector3 pos;
        public float start;
    }

    Ant[] ants;
    Matrix4x4[] matrices;
    Matrix4x4[] bodyGlowMatrices;   // 黏在天敵身上的螞蟻本體(發光材質)
    Matrix4x4[] glowMatrices;
    Matrix4x4[] flashMatrices;
    Flash[] flashes;
    int flashCount;
    Mesh mesh;
    Mesh quad;
    float builtLength;
    Material runtimeMaterial;
    Material glowMaterial;
    Material flashMaterial;
    Material bodyGlowMaterial;
    int nextSerial;

    void Awake()
    {
        maxAntsAlive = Mathf.Clamp(maxAntsAlive, 1, 1023);
        maxFlashes = Mathf.Clamp(maxFlashes, 1, 1023);
        ants = new Ant[maxAntsAlive];
        matrices = new Matrix4x4[maxAntsAlive];
        bodyGlowMatrices = new Matrix4x4[maxAntsAlive];
        glowMatrices = new Matrix4x4[maxAntsAlive];
        flashMatrices = new Matrix4x4[maxFlashes];
        flashes = new Flash[maxFlashes];
        RebuildMesh();
        quad = CreateQuad();
        if (material == null)
        {
            var shader = Shader.Find("Universal Render Pipeline/Lit");
            runtimeMaterial = new Material(shader != null ? shader : Shader.Find("Standard"));
            runtimeMaterial.SetColor("_BaseColor", fallbackColor);
            runtimeMaterial.color = fallbackColor;
            runtimeMaterial.enableInstancing = true;
        }

        var glowShader = Resources.Load<Shader>("AntGlowHalo");
        if (glowShader != null)
        {
            glowMaterial = new Material(glowShader) { enableInstancing = true, name = "AntGlow (runtime)" };
            flashMaterial = new Material(glowShader) { enableInstancing = true, name = "AntFlash (runtime)" };
            flashMaterial.SetColor("_Color", glowColor * flashIntensity);
            flashMaterial.SetFloat("_Falloff", 1.5f);
        }
        else Debug.LogWarning("[AntLaunch] 找不到 Resources/AntGlowHalo.shader,螞蟻不會發光");

        var solidShader = Resources.Load<Shader>("AntGlowSolid");
        if (solidShader != null)
            bodyGlowMaterial = new Material(solidShader) { enableInstancing = true, name = "AntBodyGlow (runtime)" };
        else Debug.LogWarning("[AntLaunch] 找不到 Resources/AntGlowSolid.shader,黏住的螞蟻本體不會變色");
    }

    void OnEnable() { AntTargetRow.Rearranged += ClearStuck; }
    void OnDisable() { AntTargetRow.Rearranged -= ClearStuck; }

    void OnDestroy()
    {
        if (mesh != null) Destroy(mesh);
        if (quad != null) Destroy(quad);
        if (runtimeMaterial != null) Destroy(runtimeMaterial);
        if (glowMaterial != null) Destroy(glowMaterial);
        if (flashMaterial != null) Destroy(flashMaterial);
        if (bodyGlowMaterial != null) Destroy(bodyGlowMaterial);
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
        a.volume = null;
        a.bone = null;
        return a.serial;
    }

    // 空格優先;滿了就回收最舊的,天敵身上的螞蟻最後才回收(不然天敵身上的數量會被吃掉)
    int FindFreeSlot()
    {
        int oldest = -1, oldestOnHeron = -1;
        for (int i = 0; i < ants.Length; i++)
        {
            if (ants[i].state == State.Free) return i;
            if (ants[i].state == State.OnHeron)
            {
                if (oldestOnHeron < 0 || ants[i].serial < ants[oldestOnHeron].serial) oldestOnHeron = i;
            }
            else if (oldest < 0 || ants[i].serial < ants[oldest].serial) oldest = i;
        }
        int slot = oldest >= 0 ? oldest : oldestOnHeron;
        if (ants[slot].state == State.Flying) Resolve(ref ants[slot], "recycled", ants[slot].pos, null);
        ants[slot].state = State.Free;
        ants[slot].volume = null;
        ants[slot].bone = null;
        return slot;
    }

    void RebuildMesh()
    {
        antLength = Mathf.Max(0.001f, antLength);
        if (mesh != null) Destroy(mesh);
        mesh = AntMeshFactory.Create(antLength);
        builtLength = antLength;
    }

    // 1×1 的方片,中心在原點,面向 +Z(畫的時候轉成面向鏡頭)
    static Mesh CreateQuad()
    {
        var m = new Mesh { name = "AntGlowQuad" };
        m.vertices = new[] { new Vector3(-0.5f, -0.5f, 0f), new Vector3(0.5f, -0.5f, 0f), new Vector3(0.5f, 0.5f, 0f), new Vector3(-0.5f, 0.5f, 0f) };
        m.uv = new[] { new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(0f, 1f) };
        m.triangles = new[] { 0, 2, 1, 0, 3, 2 };
        m.RecalculateBounds();
        return m;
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

        UpdateOnHeron();

        float dt = Time.deltaTime;
        int alive = 0, flying = 0, onHeron = 0, drawn = 0, bodyGlow = 0;
        bool separateBody = glowBody && bodyGlowMaterial != null;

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
                if (HitAnyVolume(a.prev, lineHit ? hit.point : p, out AntHitVolume vol, out Vector3 vp, out Transform bone))
                {
                    TrackClosest(ref a, a.prev, vp);
                    a.pos = vp;
                    vol.RegisterHit(vp);
                    Resolve(ref a, "hit_volume", vp, null, vol);
                    AddFlash(vp);
                    if (vol.AcceptsStick && bone != null)
                    {
                        // 黏在打中的骨頭上,之後每幀跟著骨頭動
                        a.state = State.OnHeron;
                        a.volume = vol;
                        a.bone = bone;
                        a.localPos = bone.InverseTransformPoint(vp);
                        a.localRot = Quaternion.Inverse(bone.rotation) * a.rot;
                    }
                    else
                    {
                        a.state = State.Free;   // 天敵被迫停住中:黏不上去,閃一下就消失
                    }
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
                alive++;
                var m = Matrix4x4.TRS(a.pos, a.rot, Vector3.one);
                if (a.state == State.OnHeron && separateBody) bodyGlowMatrices[bodyGlow++] = m;
                else matrices[drawn++] = m;
                if (a.state == State.Flying) flying++;
                else if (a.state == State.OnHeron) onHeron++;
            }
        }

        AliveCount = alive;
        FlyingCount = flying;
        OnHeronCount = onHeron;

        if (drawn > 0)
        {
            var rp = new RenderParams(material != null ? material : runtimeMaterial)
            {
                shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off,
                receiveShadows = false,
            };
            Graphics.RenderMeshInstanced(rp, mesh, 0, matrices, drawn);
        }
        if (bodyGlow > 0)
        {
            // 本體亮度跟著光暈一起閃,但不會暗到看不出顏色
            float pulse = Mathf.Lerp(0.75f, 1f, 0.5f + 0.5f * Mathf.Sin(Time.time * glowPulseHz * 2f * Mathf.PI));
            bodyGlowMaterial.SetColor("_Color", glowColor * pulse);
            Graphics.RenderMeshInstanced(new RenderParams(bodyGlowMaterial) { shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off },
                mesh, 0, bodyGlowMatrices, bodyGlow);
        }

        DrawGlow();
    }

    // 天敵身上的螞蟻:跟著骨頭動;數量回報給天敵;天敵被迫停住時照 AllowedStuck 一隻一隻放掉
    void UpdateOnHeron()
    {
        for (int i = 0; i < ants.Length; i++)
        {
            ref Ant a = ref ants[i];
            if (a.state != State.OnHeron) continue;
            if (a.bone == null || a.volume == null || !a.volume.isActiveAndEnabled)
            {
                a.state = State.Free;
                continue;
            }
            a.pos = a.bone.TransformPoint(a.localPos);
            a.rot = a.bone.rotation * a.localRot;
        }

        foreach (var vol in AntHitVolume.All)
        {
            int count = 0;
            for (int i = 0; i < ants.Length; i++)
                if (ants[i].state == State.OnHeron && ants[i].volume == vol) count++;

            int allowed = vol.AllowedStuck;
            while (count > allowed)
            {
                // 最早黏上去的先掉
                int oldest = -1;
                for (int i = 0; i < ants.Length; i++)
                    if (ants[i].state == State.OnHeron && ants[i].volume == vol &&
                        (oldest < 0 || ants[i].serial < ants[oldest].serial)) oldest = i;
                if (oldest < 0) break;
                AddFlash(ants[oldest].pos);
                ants[oldest].state = State.Free;
                ants[oldest].volume = null;
                ants[oldest].bone = null;
                count--;
            }
            vol.ReportStuck(count);
        }
    }

    void AddFlash(Vector3 pos)
    {
        if (flashMaterial == null) return;
        if (flashCount >= flashes.Length)
        {
            // 滿了:蓋掉最舊的
            int oldest = 0;
            for (int i = 1; i < flashCount; i++) if (flashes[i].start < flashes[oldest].start) oldest = i;
            flashes[oldest] = new Flash { pos = pos, start = Time.time };
            return;
        }
        flashes[flashCount++] = new Flash { pos = pos, start = Time.time };
    }

    // 光暈(黏在天敵身上的螞蟻,一閃一閃)和閃光(打中 / 掉落的瞬間)。方片轉成面向鏡頭,往鏡頭方向挪一點避免陷進身體
    void DrawGlow()
    {
        if (glowMaterial == null) return;
        var cam = Camera.main;
        if (cam == null) return;
        Transform ct = cam.transform;
        Quaternion face = ct.rotation;

        int g = 0;
        float pulse = Mathf.Lerp(glowPulseMin, 1f, 0.5f + 0.5f * Mathf.Sin(Time.time * glowPulseHz * 2f * Mathf.PI));
        float glowScale = antLength * glowSize;
        for (int i = 0; i < ants.Length; i++)
        {
            if (ants[i].state != State.OnHeron) continue;
            // 往鏡頭方向挪到受擊範圍外面,光暈才不會被脖子模型擋住
            float lift = Mathf.Max(antLength * 0.5f, ants[i].volume != null ? ants[i].volume.radius : 0f);
            Vector3 toCam = (ct.position - ants[i].pos).normalized;
            glowMatrices[g++] = Matrix4x4.TRS(ants[i].pos + toCam * lift, face, Vector3.one * glowScale);
        }
        if (g > 0)
        {
            glowMaterial.SetColor("_Color", glowColor * pulse);
            Graphics.RenderMeshInstanced(new RenderParams(glowMaterial) { shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off }, quad, 0, glowMatrices, g);
        }

        int f = 0;
        float now = Time.time;
        for (int i = 0; i < flashCount; )
        {
            float t = flashSeconds > 0f ? (now - flashes[i].start) / flashSeconds : 1f;
            if (t >= 1f)
            {
                flashes[i] = flashes[--flashCount];   // 結束了:用最後一個補位
                continue;
            }
            float s = Mathf.Sin(t * Mathf.PI);      // 快速變大再縮小
            Vector3 toCam = (ct.position - flashes[i].pos).normalized;
            flashMatrices[f++] = Matrix4x4.TRS(flashes[i].pos + toCam * antLength * 0.5f, face, Vector3.one * (antLength * flashSize * s));
            i++;
        }
        if (f > 0)
            Graphics.RenderMeshInstanced(new RenderParams(flashMaterial) { shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off }, quad, 0, flashMatrices, f);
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

    static bool HitAnyVolume(Vector3 from, Vector3 to, out AntHitVolume best, out Vector3 bestPoint, out Transform bestBone)
    {
        best = null;
        bestPoint = default;
        bestBone = null;
        float bestD = float.MaxValue;
        foreach (var v in AntHitVolume.All)
        {
            if (!v.SegmentHit(from, to, out Vector3 pt, out Transform bone)) continue;
            float d = (pt - from).sqrMagnitude;
            if (d < bestD) { bestD = d; best = v; bestPoint = pt; bestBone = bone; }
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

    // 清掉黏在靶上的螞蟻(飛行中、天敵身上的不動)
    public void ClearStuck()
    {
        if (ants == null) return;
        for (int i = 0; i < ants.Length; i++)
            if (ants[i].state == State.Stuck) ants[i].state = State.Free;
    }
}
