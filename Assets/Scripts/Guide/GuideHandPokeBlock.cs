using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;

// 讓看得到的蜥蜴手(FP_Hand_L / FP_Hand_R)碰按鈕時停在按鈕表面,不會整隻穿過去。
// 只改看得到的手模型,不影響按鈕判定(GuidePokeButton 照樣用手把/指尖位置判斷按下)。
// 手亂揮時不卡住:要從按鈕前面伸進去才擋;伸到按鈕後面超過 maxDepthMeters、或手離開按鈕範圍就放開。
// 場景載入時自動加到有 LizardHandPose 的手模型上,不用在場景裡設定。
[DefaultExecutionOrder(200)]   // 比 LizardHandPose(-20)、HandSurfaceStop(0)晚,用它們算好的位置再擋
public class GuideHandPokeBlock : MonoBehaviour
{
    [Tooltip("手模型原點往前多遠是指尖(實際公尺)")]
    public float fingertipForwardMeters = 0.11f;
    [Tooltip("指尖伸到按鈕後面超過這個深度就不擋了(手揮太大力時直接放開,不會卡住)")]
    public float maxDepthMeters = 0.15f;
    [Tooltip("按鈕邊緣再放寬多少也擋")]
    public float edgeMarginMeters = 0.01f;

    readonly HashSet<GuidePokeButton> latched = new HashSet<GuidePokeButton>();
    bool applied;
    Vector3 lastSetLocal, lastOffsetLocal;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void Init()
    {
        SceneManager.sceneLoaded -= OnSceneLoaded;
        SceneManager.sceneLoaded += OnSceneLoaded;
        AttachAll();
    }

    static void OnSceneLoaded(Scene s, LoadSceneMode m) => AttachAll();

    static void AttachAll()
    {
        foreach (var pose in FindObjectsByType<LizardHandPose>(FindObjectsInactive.Include, FindObjectsSortMode.None))
            if (pose.GetComponent<GuideHandPokeBlock>() == null) pose.gameObject.AddComponent<GuideHandPokeBlock>();
    }

    void OnDisable()
    {
        UndoOffset();
        latched.Clear();
    }

    void UndoOffset()
    {
        // 別的元件(HandSurfaceStop、用手時的 LizardHandPose)這幀已經重設位置 → 不用還原;
        // 拿手把且沒有 HandSurfaceStop 時手模型只是錨點的子物件,要把上一幀推的量拿掉
        if (applied && transform.localPosition == lastSetLocal) transform.localPosition -= lastOffsetLocal;
        applied = false;
    }

    void LateUpdate()
    {
        UndoOffset();
        var buttons = GuidePokeButton.Active;
        if (buttons.Count == 0) { latched.Clear(); return; }

        Transform parent = transform.parent;
        float s = parent != null ? parent.lossyScale.x : 1f;   // 錨點縮放 = 玩家大小(真實公尺 → 世界)
        Vector3 tip = transform.position + transform.forward * (fingertipForwardMeters * s);

        Vector3 push = Vector3.zero;
        float bestDepth = 0f;
        latched.RemoveWhere(b => b == null || !b.isActiveAndEnabled);
        foreach (var b in buttons)
        {
            if (b == null) continue;
            Vector3 q = Quaternion.Inverse(b.transform.rotation) * (tip - b.transform.position) / s;
            Vector2 half = b.HalfExtentsMeters;
            bool inRect = Mathf.Abs(q.x) <= half.x + edgeMarginMeters && Mathf.Abs(q.y) <= half.y + edgeMarginMeters;
            // 玩家在按鈕 -z 那側:q.z <= 0 = 指尖在按鈕前面
            if (!inRect || q.z > maxDepthMeters) { latched.Remove(b); continue; }
            if (q.z <= 0f) { if (q.z > -0.08f) latched.Add(b); continue; }   // 在前面靠近按鈕:記住「從前面來的」
            if (!latched.Contains(b)) continue;                               // 從旁邊/後面繞進來的不擋
            if (q.z > bestDepth) { bestDepth = q.z; push = -b.transform.forward * (q.z * s); }
        }
        if (bestDepth <= 0f) return;

        transform.position += push;
        lastOffsetLocal = parent != null ? parent.InverseTransformVector(push) : push;
        lastSetLocal = transform.localPosition;
        applied = true;
    }
}
