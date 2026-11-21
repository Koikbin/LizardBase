using UnityEngine;

// 玩家撞到會被微微彈回去的表面:目前只有場地外圍的隱形牆(樹葉撞到一直彈太干擾,已拿掉)。
// 由 Lizard > Setup Terrain 自動加在隱形牆上;彈的距離、時間在 Player 的 LizardLocomotion 設定。
// 想讓別的東西也會彈,手動加這個元件即可。只有從側面撞到才彈。
public class BounceSurface : MonoBehaviour
{
    [Tooltip("彈回去的距離倍數(1 = 用 LizardLocomotion 的 Bounce Distance)")]
    public float strength = 1f;
}
