using System.Collections;
using UnityEngine;

// 打包到頭盔時關掉開發用的輸入,Editor 裡不動:
// 1. DebugInput(鍵盤假輸入):實驗室的 DebugInput 沒勾 Disable When Headset Active(Editor 開 Meta XR Simulator 時要用鍵盤吹),
//    但這樣頭盔上 DebugInput.Active 也是 true → TongueTrigger / MicBlowSource 讀鍵盤,舌頭伸不出來、噴不出螞蟻。
//    關掉元件會觸發 DebugInput.OnDisable,把 Active、Blow01、Expand01 清成 0。
// 2. HandCalibration 的「左手 ≡ 進入手部校正模式」(≡ 留給暫停選單)。
//    HandCalibration 在 Start() 套用存好的校正值(PlayerPrefs HandCalib_),Update() 才讀 ≡,
//    所以等第一幀所有 Start() 跑完再關掉元件:校正值照常套用,≡ 不再觸發。
// 不改 DebugInput / HandCalibration 本身。
[DefaultExecutionOrder(-1000)]   // 比 DebugInput 先執行,盡量在它啟用前就關掉
public class GuideDisableDebugInputInBuild : MonoBehaviour
{
    [Tooltip("暫時:Editor 裡也關掉 DebugInput(用 Link 測時,舌頭才會讀右手扳機和吹龍)。" +
             "打勾時 Editor 不能用鍵盤空白鍵吹、方向鍵移動(Meta XR Simulator 測試要取消勾選)。HandCalibration 不受影響")]
    public bool alsoDisableDebugInputInEditor = false;

    void Awake()
    {
        if (Application.isEditor && !alsoDisableDebugInputInEditor) return;
        int n = 0;
        foreach (var d in FindObjectsByType<DebugInput>(FindObjectsInactive.Include, FindObjectsSortMode.None))
        {
            if (!d.enabled) continue;
            d.enabled = false;
            n++;
        }
        DebugInput.Active = false;
        Debug.Log($"[Guide] 打包版:關掉 {n} 個 DebugInput(改用頭盔的真實輸入)");
    }

    IEnumerator Start()
    {
        if (Application.isEditor) yield break;
        yield return null;   // 等所有 Start() 跑完(HandCalibration 已經套用校正值)
        int n = 0;
        foreach (var h in FindObjectsByType<HandCalibration>(FindObjectsInactive.Include, FindObjectsSortMode.None))
        {
            if (!h.enabled) continue;
            h.enabled = false;
            n++;
        }
        if (n > 0) Debug.Log($"[Guide] 打包版:關掉 {n} 個 HandCalibration 的 ≡ 校正模式(已套用存好的手部校正值)");
    }
}
