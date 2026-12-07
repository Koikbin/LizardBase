using UnityEngine;

// 噴射螞蟻 → AI 引導事件(不改 AntLauncher / AntSwarm):
//   ant_launched:噴出螞蟻就算。每一次「連續噴」只發一次(停噴超過 Burst Gap 秒後再噴,才算新的一次)
//   ant_hit     :噴出的螞蟻打中靶(AntSwarm.Resolved 的結果是 hit)。兩次至少間隔 Hit Cooldown 秒
public class GuideAntLaunchRelay : MonoBehaviour
{
    [Tooltip("留空 = 找場景裡第一個")]
    public AntLauncher launcher;
    [Tooltip("留空 = 用 Launcher 的 swarm")]
    public AntSwarm swarm;
    public string launchedEvent = "ant_launched";
    public string hitEvent = "ant_hit";
    [Tooltip("停噴超過幾秒,下一次噴才再發 ant_launched")]
    public float burstGap = 0.5f;
    public float hitCooldown = 0.5f;

    int lastEmitted;
    float lastEmitTime = -100f;
    float nextHitAt;
    AntSwarm hooked;

    void Start()
    {
        if (launcher == null) launcher = FindFirstObjectByType<AntLauncher>();
        if (swarm == null && launcher != null) swarm = launcher.swarm;
        if (launcher != null) lastEmitted = launcher.TotalEmitted;
        Hook();
    }

    void OnEnable() { Hook(); }
    void OnDisable()
    {
        if (hooked != null) hooked.Resolved -= OnResolved;
        hooked = null;
    }

    void Hook()
    {
        if (hooked != null || swarm == null) return;
        hooked = swarm;
        hooked.Resolved += OnResolved;
    }

    void Update()
    {
        if (launcher == null) return;
        int now = launcher.TotalEmitted;
        if (now == lastEmitted) return;
        lastEmitted = now;
        if (Time.time - lastEmitTime > burstGap) GuideEvents.Raise(launchedEvent);
        lastEmitTime = Time.time;
    }

    void OnResolved(AntSwarm.Result r)
    {
        if (r.result != "hit" || Time.time < nextHitAt) return;
        nextHitAt = Time.time + hitCooldown;
        GuideEvents.Raise(hitEvent);
    }
}
