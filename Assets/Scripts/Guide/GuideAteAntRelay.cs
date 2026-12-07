using UnityEngine;

// 舌頭吃掉任何一隻 AntWander 螞蟻時,發出引導事件 ate_ant。
// 不改 TongueTrigger / AntWander:每幀比較 AntWander.EatenCount(每吃一隻 +1 的公開靜態計數)。
public class GuideAteAntRelay : MonoBehaviour
{
    public string eventName = "ate_ant";

    int lastCount;

    void OnEnable() { lastCount = AntWander.EatenCount; }

    void Update()
    {
        int now = AntWander.EatenCount;
        if (now == lastCount) return;
        int eaten = now - lastCount;
        lastCount = now;
        for (int i = 0; i < eaten; i++) GuideEvents.Raise(eventName);
    }
}
