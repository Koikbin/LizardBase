using System.Collections.Generic;
using UnityEngine;

// 實驗室的練習螞蟻:「迴轉壽司」。螞蟻沿著 起點 → 終點 的直線走,到終點淡出、從起點淡入,一直循環。
// - 到 GuideRunner 的第 Appear At Step 步(從 1 算)才出現,之後一直保留
// - 被舌頭吃掉的螞蟻回到起點重新出發,線上永遠維持 Count 隻
// - 外觀:程式產生的低面數螞蟻(AntMeshFactory)+ 指定的 URP 透明材質(LabAntHologram.mat),不用自製 shader
//
// 讓 TongueTrigger 吃得到:每隻螞蟻掛現有的 AntWander(不改它的程式),用欄位把它自己的行為關掉:
//   wanderSpeed 0           → 不遊走
//   wanderRadius 很大       → 不會被「離家太遠」拉回去
//   fleeTipRadius / alarmRadius / eatAlarmRadius 0 → 不逃跑、不驚動別隻
//   groundMask Nothing      → 不貼地(AntWander 會印一次「不會貼地」警告,是預期的)
//   respawnSeconds 很短     → 被吃掉後很快把「已吃掉」狀態清掉;位置由這裡在 LateUpdate 放回起點
// 位置和方向每幀在 LateUpdate 覆寫(在 AntWander.Update 之後),TongueTrigger 下一幀就用這裡擺的位置判斷。
public class LabAntConveyor : MonoBehaviour
{
    [Header("路線(在 Scene 視窗拖這兩個點)")]
    public Transform startPoint;
    public Transform endPoint;

    [Header("什麼時候出現")]
    [Tooltip("留空 = 一開始就出現")]
    public GuideRunner runner;
    [Tooltip("第幾步(從 1 算)開始出現,之後一直保留。實驗室「舌頭捕捉獵物」是第 4 步")]
    [Min(1)] public int appearAtStep = 4;

    [Header("數量與速度(實際公尺,自動乘 rig 縮放)")]
    [Min(1)] public int count = 5;
    [Tooltip("前進速度(實際公尺/秒)")]
    [Min(0f)] public float speedMeters = 0.15f;
    [Tooltip("到終點淡出、從起點淡入各花幾秒")]
    [Min(0f)] public float fadeSeconds = 0.5f;
    [Tooltip("螞蟻長度(實際公尺)")]
    [Min(0.005f)] public float antLengthMeters = 0.12f;
    [Tooltip("額外往上抬多少(實際公尺)。0 = 肚子貼著線")]
    public float liftMeters = 0f;

    [Header("外觀")]
    [Tooltip("URP 透明材質(Assets/Scripts/Guide/Materials/LabAntHologram.mat)")]
    public Material material;
    public Color color = Color.white;
    [Range(0f, 1f)] public float opacity = 0.5f;

    [Header("被吃掉")]
    [Tooltip("被吃掉後隱藏多久才從起點淡入(秒)")]
    [Min(0.05f)] public float hiddenSeconds = 0.3f;

    [Header("玩家(留空 = 從場景裡的 OVRCameraRig 讀)")]
    public OVRCameraRig rig;
    public Transform trackingSpace;

    static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");

    class Ant
    {
        public AntWander wander;
        public Renderer renderer;
        public float distance;      // 離起點多遠(世界單位)
    }

    readonly List<Ant> ants = new List<Ant>();
    MaterialPropertyBlock block;
    Mesh mesh;
    float meshLift;                 // 讓肚子貼著線(世界單位)
    bool appeared;
    float builtScale = -1f;

    public bool Appeared => appeared;

    void Update()
    {
        if (!appeared && ShouldAppear()) Appear();
    }

    bool ShouldAppear()
    {
        if (runner == null) return true;
        return runner.IsFinished || (runner.IsRunning && runner.StepIndex + 1 >= appearAtStep);
    }

    float RigScale()
    {
        if (rig == null) rig = GuideRigUtil.FindRig();
        var space = GuideRigUtil.ResolveTrackingSpace(trackingSpace, rig);
        return space != null ? space.lossyScale.x : 1f;
    }

    void Appear()
    {
        if (startPoint == null || endPoint == null)
        {
            Debug.LogError("[Guide] LabAntConveyor 沒有指定起點或終點。", this);
            enabled = false;
            return;
        }
        if (material == null) Debug.LogWarning("[Guide] LabAntConveyor 沒有指定材質,螞蟻會是粉紅色。", this);

        appeared = true;
        BuildMesh();
        block = new MaterialPropertyBlock();

        float length = LineLength();
        for (int i = 0; i < count; i++)
        {
            var go = new GameObject($"練習螞蟻 {i + 1}");
            go.transform.SetParent(transform, true);
            var ant = new Ant { distance = length * i / count };
            Place(go.transform, ant.distance, length);   // AntWander.Start 會讀現在的位置和方向

            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            ant.renderer = go.AddComponent<MeshRenderer>();
            ant.renderer.sharedMaterial = material;
            ant.renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            ant.renderer.receiveShadows = false;

            var w = go.AddComponent<AntWander>();
            w.wanderSpeed = 0f;
            w.wanderRadius = 100000f;
            w.fleeTipRadius = 0f;
            w.alarmRadius = 0f;
            w.eatAlarmRadius = 0f;
            w.groundMask = 0;
            w.autoFootOffset = false;
            w.alignToSlope = false;
            w.maxStepHeight = 0f;
            w.path = null;
            w.respawnSeconds = hiddenSeconds;
            ant.wander = w;

            ants.Add(ant);
        }
        Debug.Log($"[Guide] 練習螞蟻出現:{count} 隻,路線 {length / Mathf.Max(0.0001f, RigScale()):F2} 公尺(實際)");
    }

    void BuildMesh()
    {
        float s = RigScale();
        builtScale = s;
        mesh = AntMeshFactory.Create(antLengthMeters * s);
        mesh.name = "練習螞蟻";
        meshLift = -mesh.bounds.min.y;
    }

    float LineLength() => Vector3.Distance(startPoint.position, endPoint.position);

    Vector3 Direction()
    {
        Vector3 d = endPoint.position - startPoint.position;
        return d.sqrMagnitude > 1e-8f ? d.normalized : Vector3.forward;
    }

    void Place(Transform t, float distance, float length)
    {
        Vector3 dir = Direction();
        float s = builtScale > 0f ? builtScale : RigScale();
        t.position = startPoint.position + dir * Mathf.Clamp(distance, 0f, length) + Vector3.up * (meshLift + liftMeters * s);
        Vector3 flat = new Vector3(dir.x, 0f, dir.z);
        // 面朝前進方向;路線有坡度時頭跟著上下
        t.rotation = flat.sqrMagnitude > 1e-8f ? Quaternion.LookRotation(dir, Vector3.up) : Quaternion.identity;
    }

    void LateUpdate()
    {
        if (!appeared || startPoint == null || endPoint == null) return;

        float length = LineLength();
        if (length < 1e-5f) return;
        float speed = speedMeters * RigScale();
        float fadeDist = Mathf.Min(speed * fadeSeconds, length * 0.5f);
        float dt = Time.deltaTime;

        foreach (var ant in ants)
        {
            if (ant.wander == null) continue;

            if (ant.wander.IsEaten)
            {
                ant.distance = 0f;                                    // 回到起點,等 AntWander 重新顯示後從起點淡入
                Place(ant.wander.transform, 0f, length);
                SetAlpha(ant, 0f);
                continue;
            }
            if (ant.wander.IsCaught) continue;                        // 黏在舌尖上,由 AntWander 跟著舌尖

            ant.distance += speed * dt;
            if (ant.distance >= length) ant.distance -= length;      // 到終點:回起點(淡出/淡入讓它看起來是消失再出現)

            Place(ant.wander.transform, ant.distance, length);

            float a = fadeDist > 1e-6f ? Mathf.Clamp01(Mathf.Min(ant.distance, length - ant.distance) / fadeDist) : 1f;
            SetAlpha(ant, a);
        }
    }

    void SetAlpha(Ant ant, float fade)
    {
        if (ant.renderer == null) return;
        Color c = color;
        c.a = opacity * fade;
        ant.renderer.GetPropertyBlock(block);
        block.SetColor(BaseColorId, c);
        ant.renderer.SetPropertyBlock(block);
    }

    void OnDestroy()
    {
        if (mesh != null) Destroy(mesh);
    }

    void OnDrawGizmos()
    {
        if (startPoint == null || endPoint == null) return;
        Gizmos.color = new Color(1f, 1f, 1f, 0.8f);
        Gizmos.DrawLine(startPoint.position, endPoint.position);
        Gizmos.color = Color.green; Gizmos.DrawWireSphere(startPoint.position, 0.005f);
        Gizmos.color = Color.red;   Gizmos.DrawWireSphere(endPoint.position, 0.005f);
    }
}
