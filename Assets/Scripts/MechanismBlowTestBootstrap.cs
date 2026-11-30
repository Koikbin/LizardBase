using System.Collections;
using Meta.XR;
using UnityEngine;
using UnityEngine.SceneManagement;
#if UNITY_ANDROID && !UNITY_EDITOR
using UnityEngine.Android;
#endif

// 只在 MechanismTest 場景：麥克風 + 深度一起測，不用改場景檔。
//   1. 沒有 BlowMicDetector 就建一個（HUD、blowlog、wav）
//   2. 舌頭改成 DepthAssist，並打開吹龍輸入（場景裡 useDepth 原本是關的）
//   3. 加 DepthSnapshot：閘門開著、或深度看到長條時，每 0.5 秒存彩色照片 + 深度圖 + txt
//      （存到 persistentDataPath/DepthShots/，txt 裡有 blowlog t 可以對齊，blowlog 的 event 欄也會記 photo(編號)）
//   4. 先等麥克風權限，再要相機權限（同時跳兩個對話框，其中一個可能被吃掉），拿到後才建相機
// 其他場景什麼都不做。要停用：把 Enabled 改成 false。
public static class MechanismBlowTestBootstrap
{
    const string SceneName = "MechanismTest";
    const string DepthShaderName = "Hidden/LizardBase/DepthSnapshotLinear";
    public static bool Enabled = true;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void Run()
    {
        if (!Enabled) return;
        if (SceneManager.GetActiveScene().name != SceneName) return;

        if (Object.FindAnyObjectByType<BlowMicDetector>() == null)
        {
            new GameObject("BlowMicDetector (MechanismBlowTestBootstrap)").AddComponent<BlowMicDetector>();
            Debug.Log("[MechanismBlowTest] 已建立 BlowMicDetector");
        }

        var probe = Object.FindAnyObjectByType<BlowoutDepthProbe>();
        TongueTrigger firstTongue = null;
        foreach (var tongue in Object.FindObjectsByType<TongueTrigger>(FindObjectsSortMode.None))
        {
            tongue.useDepth = true;
            tongue.lengthSource = TongueTrigger.LengthSource.DepthAssist;
            if (tongue.depthInput == null) tongue.depthInput = probe;
            if (firstTongue == null) firstTongue = tongue;
            Debug.Log("[MechanismBlowTest] 舌頭改成 DepthAssist、吹龍輸入打開：" + tongue.name);
        }

        if (probe == null)
        {
            Debug.LogWarning("[MechanismBlowTest] 場景裡沒有 BlowoutDepthProbe，不拍照");
            return;
        }
        if (Object.FindAnyObjectByType<DepthSnapshot>() != null) return;

        var go = new GameObject("DepthSnapshot (MechanismBlowTestBootstrap)");
        var snap = go.AddComponent<DepthSnapshot>();   // Start 下一幀才跑，下面設的值來得及生效
        snap.probe = probe;
        snap.tongue = firstTongue;
        snap.depthShader = Shader.Find(DepthShaderName);
        snap.triggerOnRayHit = false;
        snap.triggerOnMicGate = true;
        snap.triggerOnDepthStrip = true;
        snap.requestCameraPermission = false;            // 由 BlowTestCameraStarter 排隊要
        if (snap.depthShader == null)
            Debug.LogWarning("[MechanismBlowTest] 找不到 " + DepthShaderName + "，不會存深度圖");
        go.AddComponent<BlowTestCameraStarter>();
        Debug.Log("[MechanismBlowTest] 已建立 DepthSnapshot（閘門開 / 深度長條 時拍照）");
    }
}

// 等麥克風權限處理完，再要相機權限；拿到後才建 PassthroughCameraAccess（沒權限就建會出錯）
public class BlowTestCameraStarter : MonoBehaviour
{
    const string CameraPermission = "horizonos.permission.HEADSET_CAMERA";

    IEnumerator Start()
    {
#if UNITY_EDITOR
        // 編輯器（Link）開相機曾經讓 Play 直接閃退，這裡不開；照片只在頭盔上拍
        Debug.Log("[MechanismBlowTest] 編輯器裡不開相機，只存深度圖");
        yield break;
#else
#if UNITY_ANDROID
        float t = 0f;
        while (!Permission.HasUserAuthorizedPermission(Permission.Microphone) && t < 15f)
        {
            t += Time.unscaledDeltaTime;
            yield return null;
        }
        yield return new WaitForSecondsRealtime(0.5f);

        if (!Permission.HasUserAuthorizedPermission(CameraPermission))
        {
            Permission.RequestUserPermission(CameraPermission);
            t = 0f;
            float nextAsk = 5f;
            while (!Permission.HasUserAuthorizedPermission(CameraPermission) && t < 60f)
            {
                t += Time.unscaledDeltaTime;
                if (t >= nextAsk)   // 對話框可能被吃掉，沒拿到就再要一次（拒絕後系統不會再跳）
                {
                    nextAsk += 5f;
                    Permission.RequestUserPermission(CameraPermission);
                }
                yield return null;
            }
            if (!Permission.HasUserAuthorizedPermission(CameraPermission))
            {
                Debug.LogWarning("[MechanismBlowTest] 沒有相機權限，只存深度圖");
                yield break;
            }
        }
#endif
        var cam = new GameObject("PassthroughCameraAccess (MechanismBlowTestBootstrap)").AddComponent<PassthroughCameraAccess>();
        var snap = GetComponent<DepthSnapshot>();
        if (snap != null) snap.cameraAccess = cam;
        Debug.Log("[MechanismBlowTest] 相機已建立");
#endif
    }
}
