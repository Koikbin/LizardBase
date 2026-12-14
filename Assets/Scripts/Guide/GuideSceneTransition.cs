using System.Collections;
using UnityEngine;
using UnityEngine.SceneManagement;

// 引導全部結束時:畫面淡出到黑 → 非同步載入下一個場景。下一個場景 CenterEyeAnchor 上的 OVRScreenFade(Fade On Start)負責淡入。
// 淡出用頭上的 OVRScreenFade(Meta SDK 內建,shader 在套件的 Resources 裡,打包會帶進去);找不到就直接換場景。
// Next Scene Path 留空 = 不換場景(例如場景1 的 AIGuide_Scene1)。
// 暫停選單也用 FadeOutAndLoad 換場景 / 重新載入(先把 timeScale 改回 1,淡出才會動)。
public class GuideSceneTransition : MonoBehaviour
{
    [Tooltip("留空 = 同一個物件上的 GuideRunner")]
    public GuideRunner runner;
    [Tooltip("下一個場景的路徑(要在 Build Settings 或打包清單裡)。空的 = 不換場景")]
    public string nextScenePath = "Assets/NOVA/太空/Scenes/場景1.0.unity";
    [Tooltip("下一個場景要從哪個起點開始(LevelCheckpoints 的起點名稱,例如「火箭內」)。空的 = 場景預設起點")]
    public string nextCheckpoint = "";
    [Tooltip("淡出完成後再保持全黑幾秒才開始載入")]
    [Min(0f)] public float holdBlackSeconds = 0.2f;

    // 正在淡出 / 載入中(暫停選單不要在這時候打開)
    public static bool IsTransitioning { get; private set; }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics() { IsTransitioning = false; }

    // 任何場景載入完成都算換場景結束(不靠新場景裡有沒有 GuideSceneTransition)
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    static void HookSceneLoaded()
    {
        SceneManager.sceneLoaded -= OnSceneLoaded;
        SceneManager.sceneLoaded += OnSceneLoaded;
    }

    static void OnSceneLoaded(Scene s, LoadSceneMode m) { IsTransitioning = false; }

    bool started;

    void Awake()
    {
        if (runner == null) runner = GetComponent<GuideRunner>();
    }

    void OnEnable() { if (runner != null) runner.onFinished.AddListener(Begin); }
    void OnDisable() { if (runner != null) runner.onFinished.RemoveListener(Begin); }

    public void Begin()
    {
        if (started || !isActiveAndEnabled || string.IsNullOrWhiteSpace(nextScenePath)) return;
        // 先確認下一個場景在 App 裡(只打包實驗室時沒有場景1),不在就留在原場景,不要淡出到黑停住
        if (!CanLoad(nextScenePath))
        {
            Debug.LogWarning($"[Guide] {nextScenePath} 不在這次打包 / Build Settings 裡,留在目前場景(只打包實驗室時是正常的)。", this);
            return;
        }
        started = true;   // 只換一次場景
        if (!string.IsNullOrWhiteSpace(nextCheckpoint)) GameProgress.PendingCheckpoint = nextCheckpoint.Trim();
        StartCoroutine(FadeOutAndLoad(nextScenePath, holdBlackSeconds));
    }

    public static bool CanLoad(string scenePath) =>
        !string.IsNullOrWhiteSpace(scenePath) && Application.CanStreamedLevelBeLoaded(scenePath);

    // 淡出到黑 → 載入場景(也用來重新載入目前場景)。由呼叫端用 StartCoroutine 執行。
    public static IEnumerator FadeOutAndLoad(string scenePath, float holdBlackSeconds = 0.2f)
    {
        if (IsTransitioning) yield break;
        IsTransitioning = true;
        Time.timeScale = 1f;            // 暫停中 OVRScreenFade 的淡出用 deltaTime,不改回 1 會卡住
        AudioListener.pause = false;

        var fade = OVRScreenFade.instance != null ? OVRScreenFade.instance : Object.FindFirstObjectByType<OVRScreenFade>();
        if (fade != null)
        {
            Debug.Log($"[Guide] 淡出 {fade.fadeTime:F1} 秒後載入 {scenePath}");
            fade.FadeOut();
            yield return new WaitForSecondsRealtime(fade.fadeTime + holdBlackSeconds);
        }
        else Debug.LogWarning("[Guide] 頭上沒有 OVRScreenFade,不淡出直接換場景。");

        // 載入完成時呼叫端物件會跟著舊場景被銷毀,所以後面不再做事
        Debug.Log($"[Guide] 開始載入 {scenePath}(t={Time.realtimeSinceStartup:F1})");
        SceneManager.LoadSceneAsync(scenePath, LoadSceneMode.Single);
    }
}
