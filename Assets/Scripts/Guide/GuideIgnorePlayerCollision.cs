using UnityEngine;

// 讓玩家穿過這個物件底下的碰撞(例如實驗室的靶),但其他東西照常碰得到。
// 開始時對玩家的 CharacterController 和每個子物件的 Collider 呼叫 Physics.IgnoreCollision。
// 噴出的螞蟻用 Physics.Linecast 判斷命中,不受 IgnoreCollision 影響,所以靶照樣打得到。
// 不改圖層、不改 Project Settings 的碰撞矩陣、不改 Player。
// 注意:Collider 被關掉再打開後,Unity 會清掉 IgnoreCollision;靶一直開著所以沒問題。
public class GuideIgnorePlayerCollision : MonoBehaviour
{
    [Tooltip("玩家的 CharacterController。留空 = 找場景裡 LizardLocomotion 所在物件的")]
    public CharacterController player;
    [Tooltip("要讓玩家穿過的 Collider。留空 = 這個物件和所有子物件的 Collider")]
    public Collider[] colliders;

    void Start()
    {
        if (player == null)
        {
            var loco = FindFirstObjectByType<LizardLocomotion>();
            if (loco != null) player = loco.GetComponent<CharacterController>();
        }
        if (player == null)
        {
            Debug.LogWarning("[Guide] 找不到玩家的 CharacterController,玩家會撞到靶。", this);
            return;
        }
        if (colliders == null || colliders.Length == 0) colliders = GetComponentsInChildren<Collider>(true);

        int n = 0;
        foreach (var c in colliders)
        {
            if (c == null || c == player) continue;
            Physics.IgnoreCollision(player, c, true);
            n++;
        }
        Debug.Log($"[Guide] 玩家穿過 {name} 底下 {n} 個碰撞");
    }
}
