using UnityEngine;
using UnityEngine.InputSystem;

// 測試場景用:天敵抓到玩家後,過幾秒自動 ResetRound(回起點,計時後再出發)。
// 也可以手動重來:頭盔左手 X(沒按住左手食指扳機時)、鍵盤 H。
// 測試場景沒有 HeronDeathScreen 以外的重來機制,所以需要這個。
public class HeronTestDriver : MonoBehaviour
{
    public HeronThreat heron;
    [Tooltip("被抓後幾秒自動重來。0 = 不自動")]
    public float resetAfterCaughtSeconds = 3f;
    public bool resetWithLeftX = true;
    public bool resetWithKeyH = true;

    float resetAt = -1f;

    void OnEnable() { HeronThreat.OnPlayerCaught += HandleCaught; }
    void OnDisable() { HeronThreat.OnPlayerCaught -= HandleCaught; }

    void HandleCaught()
    {
        if (resetAfterCaughtSeconds > 0f) resetAt = Time.time + resetAfterCaughtSeconds;
        Debug.Log("[AntLaunch] 被天敵抓到" + (resetAt > 0f ? $",{resetAfterCaughtSeconds:F0} 秒後重來" : ""));
    }

    void Update()
    {
        if (heron == null) return;
        bool manual = false;
        // 左手食指扳機是 BlowMicDetector 的偵錯修飾鍵,按著時 X 是它的功能
        if (resetWithLeftX && OVRManager.instance != null && !BlowMicDetector.ModifierHeld &&
            OVRInput.GetDown(OVRInput.Button.One, OVRInput.Controller.LTouch)) manual = true;
        var kb = Keyboard.current;
        if (resetWithKeyH && kb != null && kb.hKey.wasPressedThisFrame) manual = true;

        if (manual || (resetAt > 0f && Time.time >= resetAt))
        {
            resetAt = -1f;
            heron.ResetRound();
            Debug.Log("[AntLaunch] 天敵回起點重來");
        }
    }
}
