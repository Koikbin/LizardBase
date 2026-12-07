using System.Collections;
using UnityEngine;
using UnityEngine.SceneManagement;

// 引導全部結束時:畫面淡出到黑 → 非同步載入下一個場景。下一個場景 CenterEyeAnchor 上的 OVRScreenFade(Fade On Start)負責淡入。
// 淡出用頭上的 OVRScreenFade(Meta SDK 內建,shader 在套件的 Resources 裡,打包會帶進去);找不到就直接換場景。
// Next Scene Path 留空 = 不換場景(例如場景1 的 AIGuide_Scene1)。
public class GuideSceneTransition : MonoBehaviour
{
    [Tooltip("留空 = 同一個物件上的 GuideRunner")]
    public GuideRunner runner;
    [Tooltip("下一個場景的路徑(要在 Build Settings 或打包清單裡)。空的 = 不換場景")]
    public string nextScenePath = "Assets/NOVA/太空/Scenes/場景1.0.unity";
    [Tooltip("淡出完成後再保持全黑幾秒才開始載入")]
    [Min(0f)] public float holdBlackSeconds = 0.2f;

    bool started;

    void Awake() { if (runner == null) runner = GetComponent<GuideRunner>(); }

    void OnEnable() { if (runner != null) runner.onFinished.AddListener(Begin); }
    void OnDisable() { if (runner != null) runner.onFinished.RemoveListener(Begin); }

    public void Begin()
    {
        if (started || !isActiveAndEnabled || string.IsNullOrWhiteSpace(nextScenePath)) return;
        started = true;   // 只換一次場景
        StartCoroutine(Run());
    }

    IEnumerator Run()
    {
        var fade = OVRScreenFade.instance != null ? OVRScreenFade.instance : FindFirstObjectByType<OVRScreenFade>();
        if (fade != null)
        {
            Debug.Log($"[Guide] 淡出 {fade.fadeTime:F1} 秒後載入 {nextScenePath}");
            fade.FadeOut();
            yield return new WaitForSeconds(fade.fadeTime + holdBlackSeconds);
        }
        else Debug.LogWarning("[Guide] 頭上沒有 OVRScreenFade,不淡出直接換場景。", this);

        if (!Application.CanStreamedLevelBeLoaded(nextScenePath))
        {
            Debug.LogError($"[Guide] 無法載入 {nextScenePath}:不在 Build Settings / 打包清單裡。", this);
            yield break;
        }
        // 載入完成時這個物件會跟著舊場景被銷毀,所以後面不再做事
        Debug.Log($"[Guide] 開始載入 {nextScenePath}(t={Time.realtimeSinceStartup:F1})");
        SceneManager.LoadSceneAsync(nextScenePath, LoadSceneMode.Single);
    }
}
