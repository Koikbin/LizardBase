using UnityEngine;

// 沼澤:站上「沼澤」標記的物件就會慢慢往下沉,手抓不住泥巴(不能用平常的抓地爬行),
// 要兩手快速揮動才能浮上來、往看的方向前進。沉到最底就停在那裡(視線貼著泥巴),不會死。
// 下沉是把視角(OVRCameraRig)往下移,碰撞身體還是站在泥巴表面上,所以不管泥巴底下是什麼地形都沒關係。
// 由 Lizard > Setup Game 依「沼澤」標記自動產生;實際的移動在 LizardLocomotion 裡。
// 距離、速度都是「真實公尺」,會乘上玩家縮放(含膨脹)。
public class SwampZone : MonoBehaviour
{
    public static SwampZone Instance { get; private set; }

    [Tooltip("沼澤表面(沼澤標記的物件,含底下的碰撞體)")]
    public Transform[] surfaces;

    [Header("下沉")]
    [Tooltip("不揮手時每秒沉多少(真實公尺)")]
    public float sinkSpeed = 0.05f;
    [Tooltip("最多沉多深(真實公尺)。眼睛離地面大約 0.35,沉 0.3 = 眼睛剛好在泥巴上面一點")]
    public float maxSinkDepth = 0.3f;
    [Tooltip("離開沼澤後每秒浮回多少(真實公尺)")]
    public float recoverSpeed = 0.4f;

    [Header("揮手")]
    [Tooltip("兩手平均速度超過這個值(真實公尺/秒)才算在揮")]
    public float waveMinSpeed = 0.8f;
    [Tooltip("兩手平均速度到這個值 = 揮最用力")]
    public float waveFullSpeed = 2.0f;
    [Tooltip("揮最用力時每秒浮上來多少(真實公尺);要比 Sink Speed 大才浮得起來")]
    public float riseSpeed = 0.25f;
    [Tooltip("揮最用力時每秒往前多少(真實公尺)")]
    public float forwardSpeed = 0.8f;
    [Tooltip("揮手力道的平滑時間(秒),避免揮到一半忽快忽慢")]
    public float waveSmoothing = 0.25f;

    void OnEnable() => Instance = this;
    void OnDisable() { if (Instance == this) Instance = null; }

    public bool IsSwamp(Collider c)
    {
        if (c == null || surfaces == null) return false;
        foreach (var s in surfaces)
            if (s != null && c.transform.IsChildOf(s)) return true;
        return false;
    }

    // 兩手平均速度(真實公尺/秒) → 揮手力道 0~1
    public float WaveStrength(float averageHandSpeed) =>
        Mathf.Clamp01(Mathf.InverseLerp(waveMinSpeed, waveFullSpeed, averageHandSpeed));
}
