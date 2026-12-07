using UnityEngine;

// 測試用的「繼續」:右手搖桿按下 → GuideEvents.Raise("continue")。頭盔上也有作用。
// 正式做法是 GuidePokeButton(伸手去碰的按鈕)。要關掉就取消勾選這個元件。
// 右手搖桿按下目前沒有其他腳本使用(TongueTrigger 用的是左手搖桿按下)。
public class GuideContinueInput : MonoBehaviour
{
    public bool rightThumbstickClick = true;

    void Update()
    {
        if (rightThumbstickClick && OVRInput.GetDown(OVRInput.Button.PrimaryThumbstick, OVRInput.Controller.RTouch))
        {
            Debug.Log("[Guide] 右手搖桿按下 → 繼續");
            GuideEvents.Raise(GuideEvents.Continue);
        }
    }
}
