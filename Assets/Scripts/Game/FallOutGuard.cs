using System.Collections.Generic;
using UnityEngine;

// 掉出場景保護(2026-12-22 試玩:走到島嶼邊緣掉下去,只能按「回到這一關開頭」)。
// 一直記住最近「腳下有地面、站穩」的位置;玩家比最後站穩的高度低了 Drop Meters(世界)以上,
// 而且不是在地洞深坑(CaveFallDeath 的範圍,那邊故意要重來)→ 拉回 Back Seconds 秒前站穩的地方,說一句提醒,
// 紀錄寫下從哪裡掉下去(之後照位置補擋牆)。
// 掛在 Player(有 CharacterController、LizardLocomotion 的物件)。
public class FallOutGuard : MonoBehaviour
{
    public CharacterController controller;
    public LizardLocomotion locomotion;
    [Tooltip("地洞深坑(掉下去 = 重來這一關)。在這些範圍裡不拉回。留空 = 自動找")]
    public CaveFallDeath[] caveFalls;

    [Tooltip("比最後站穩的高度低這麼多(公尺,世界)就算掉出場景")]
    [Min(0.1f)] public float dropMeters = 2f;
    [Tooltip("低於這個高度(世界 Y)一律拉回")]
    public float killY = 8f;
    [Tooltip("拉回到幾秒前站穩的位置(離開邊緣一點)")]
    [Min(0f)] public float backSeconds = 1.2f;
    [Tooltip("每隔幾秒記一次站穩的位置")]
    [Min(0.05f)] public float sampleSeconds = 0.2f;
    [TextArea(1, 2)] public string fallLine = "小心！那邊是懸崖，先回到安全的地方";

    struct Sample { public Vector3 pos; public float time; }
    readonly List<Sample> safe = new List<Sample>();
    float nextSample;
    float lastSafeY = float.NaN;
    float cooldownUntil;
    MissionHub hub;

    void Start()
    {
        if (controller == null) controller = GetComponent<CharacterController>();
        if (locomotion == null) locomotion = GetComponent<LizardLocomotion>();
        if (caveFalls == null || caveFalls.Length == 0) caveFalls = FindObjectsByType<CaveFallDeath>(FindObjectsInactive.Include, FindObjectsSortMode.None);
        hub = FindFirstObjectByType<MissionHub>();
        if (controller == null) { Debug.LogWarning("[FallOut] 找不到 CharacterController,不會拉回", this); enabled = false; }
    }

    /// 傳送、重新載入後呼叫:清掉舊的站穩位置
    public void ResetSafe()
    {
        safe.Clear();
        lastSafeY = float.NaN;
    }

    void LateUpdate()
    {
        Vector3 p = transform.position;
        // 傳送(一下子移動很遠)→ 重來
        if (safe.Count > 0 && (p - safe[safe.Count - 1].pos).sqrMagnitude > 25f && Time.time - safe[safe.Count - 1].time < 1f) ResetSafe();

        bool grounded = controller.enabled && controller.isGrounded;
        if (grounded && Time.time >= nextSample && GroundBelow(p))
        {
            nextSample = Time.time + sampleSeconds;
            safe.Add(new Sample { pos = p, time = Time.time });
            if (safe.Count > 60) safe.RemoveAt(0);
            lastSafeY = p.y;
        }

        if (Time.time < cooldownUntil || safe.Count == 0 || float.IsNaN(lastSafeY)) return;
        bool fell = p.y < lastSafeY - dropMeters || p.y < killY;
        if (!fell || InCavePit(p)) return;

        // 找 backSeconds 秒前站穩的位置
        Sample back = safe[0];
        float wantTime = safe[safe.Count - 1].time - backSeconds;
        for (int i = safe.Count - 1; i >= 0; i--) if (safe[i].time <= wantTime) { back = safe[i]; break; }
        Vector3 edge = safe[safe.Count - 1].pos;
        Debug.Log($"[FallOut] 掉出場景:最後站穩在 {edge:F2},現在 {p:F2}(低了 {lastSafeY - p.y:F2}),拉回 {back.pos:F2}", this);

        controller.enabled = false;
        transform.position = back.pos + Vector3.up * 0.05f;
        controller.enabled = true;
        Physics.SyncTransforms();
        if (locomotion != null) locomotion.ResetMotion();
        cooldownUntil = Time.time + 1f;
        // 拉回後從那裡重新記
        safe.Clear();
        safe.Add(back);
        lastSafeY = back.pos.y;
        if (hub != null && !string.IsNullOrWhiteSpace(fallLine)) hub.Say(fallLine);
    }

    bool GroundBelow(Vector3 p)
    {
        float s = Mathf.Max(0.01f, transform.lossyScale.y);
        return Physics.Raycast(p + Vector3.up * (0.2f * s), Vector3.down, 0.6f * s + 0.2f, ~(1 << 2), QueryTriggerInteraction.Ignore);
    }

    bool InCavePit(Vector3 p)
    {
        if (caveFalls == null) return false;
        foreach (var c in caveFalls)
            if (c != null && c.isActiveAndEnabled && c.pitZone != null && c.pitZone.Contains(p)) return true;
        return false;
    }
}
