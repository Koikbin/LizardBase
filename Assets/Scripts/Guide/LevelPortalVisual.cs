using UnityEngine;

// 傳送點外觀:慢慢旋轉,光柱上下呼吸(縮放),讓玩家注意到。只動外觀,不管觸發(觸發由 AntGoalTransition 判斷)。
public class LevelPortalVisual : MonoBehaviour
{
    [Tooltip("旋轉的部分(地上的圈)。留空 = 不轉")]
    public Transform spin;
    [Tooltip("每秒轉幾度")]
    public float spinDegreesPerSecond = 60f;
    [Tooltip("呼吸的部分(光柱)。留空 = 不呼吸")]
    public Transform pulse;
    [Tooltip("呼吸一次幾秒")]
    [Min(0.1f)] public float pulseSeconds = 1.6f;
    [Tooltip("光柱高度在原本的幾倍之間變化")]
    public Vector2 pulseHeight = new Vector2(0.7f, 1.15f);

    Vector3 pulseBase;

    void Awake()
    {
        if (pulse != null) pulseBase = pulse.localScale;
    }

    void Update()
    {
        if (spin != null) spin.Rotate(0f, spinDegreesPerSecond * Time.deltaTime, 0f, Space.Self);
        if (pulse != null)
        {
            float t = 0.5f + 0.5f * Mathf.Sin(Time.time * Mathf.PI * 2f / pulseSeconds);
            float h = Mathf.Lerp(pulseHeight.x, pulseHeight.y, t);
            pulse.localScale = new Vector3(pulseBase.x, pulseBase.y * h, pulseBase.z);
        }
    }
}
