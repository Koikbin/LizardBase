using UnityEngine;

// 標記:這個物件(含它底下所有子物件的碰撞體)可以被舌頭黏住、拉過去(TonguePull)。
// 掛在有碰撞體的物件上,或掛在它的上層都可以。
// 用元件標記而不用圖層/標籤:新增圖層、標籤要改 Project Settings(TagManager)。
[DisallowMultipleComponent]
public class TongueGrabSurface : MonoBehaviour
{
    [Tooltip("取消勾選 = 暫時不能抓")]
    public bool grabbable = true;
}
