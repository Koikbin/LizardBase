using System.IO;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

// 頭盔版測試場景與打包。兩個版本:
// - 扳機版 AntLaunchQuest.unity:右手扳機 = 吹(TriggerBlowSource)。
// - 吹龍版 AntLaunchHorn.unity:麥克風閘門 = 吹、吹龍音量 = 力道(MicBlowSource + BlowMicDetector);
//   深度偵測(DepthProbe)從 MechanismTest 複製過來,舌頭長度跟著吹龍。MechanismTest 只讀,不存檔。
// 打包:只打包指定的場景(不改 Build Settings 的場景清單),打包期間暫時改套件名稱與產品名,結束後(不論成敗)改回原值。
public static class AntLaunchQuestBuilder
{
    const string ScenePath = "Assets/AntLaunch/AntLaunchQuest.unity";
    const string HornScenePath = "Assets/AntLaunch/AntLaunchHorn.unity";
    const string MechanismScenePath = "Assets/Scenes/MechanismTest.unity";
    const string FullTestScenePath = "Assets/Scenes/FullTest.unity";
    // 天敵起點(世界座標):偏右前方,走向玩家的路線不會經過三個靶
    static readonly Vector3 HeronHome = new Vector3(2.5f, 0f, 4.5f);
    const string RigPrefabPath = "Packages/com.meta.xr.sdk.core/Prefabs/OVRCameraRig.prefab";

    [MenuItem("Tools/AntLaunch/建立頭盔測試場景")]
    public static void BuildScene() => BuildSceneInternal(false);

    [MenuItem("Tools/AntLaunch/建立吹龍測試場景")]
    public static void BuildHornScene() => BuildSceneInternal(true);

    [MenuItem("Tools/AntLaunch/打包並安裝到頭盔")]
    public static void BuildAndRun() =>
        BuildAndRunInternal(ScenePath, "com.yourname.lizardbase.antlaunch", "AntLaunch", "建立頭盔測試場景");

    [MenuItem("Tools/AntLaunch/打包吹龍版並安裝到頭盔")]
    public static void BuildAndRunHorn() =>
        BuildAndRunInternal(HornScenePath, "com.yourname.lizardbase.antlaunchhorn", "AntLaunchHorn", "建立吹龍測試場景");

    static void BuildSceneInternal(bool horn)
    {
        string path = horn ? HornScenePath : ScenePath;
        if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;

        if (File.Exists(path) &&
            !EditorUtility.DisplayDialog("AntLaunch", path + " 已經存在,要覆蓋嗎?", "覆蓋", "取消"))
            return;

        var rigPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(RigPrefabPath);
        if (rigPrefab == null)
        {
            EditorUtility.DisplayDialog("AntLaunch", "找不到 " + RigPrefabPath, "OK");
            return;
        }
        if (horn && !File.Exists(MechanismScenePath))
        {
            EditorUtility.DisplayDialog("AntLaunch", "找不到 " + MechanismScenePath + ",無法複製深度偵測設定", "OK");
            return;
        }

        Scene scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);

        var light = new GameObject("Directional Light").AddComponent<Light>();
        light.type = LightType.Directional;
        light.transform.rotation = Quaternion.Euler(50f, -30f, 0f);

        var ground = GameObject.CreatePrimitive(PrimitiveType.Plane);
        ground.name = "Ground";
        ground.transform.localScale = new Vector3(10f, 1f, 10f);

        // OVRCameraRig:scale 0.25(和 FullTest 一致),追蹤原點 FloorLevel(和 FullTest 一致)
        var rig = (GameObject)PrefabUtility.InstantiatePrefab(rigPrefab, scene);
        rig.name = "OVRCameraRig";
        rig.transform.localScale = Vector3.one * 0.25f;
        var manager = rig.GetComponent<OVRManager>();
        if (manager != null)
        {
            var so = new SerializedObject(manager);
            SetInt(so, "_trackingOriginType", (int)OVRManager.TrackingOrigin.FloorLevel);
            if (horn)
            {
                // 深度 API 需要:和 MechanismTest 一樣打開 Passthrough、啟動時要求 Scene 權限
                SetBool(so, "isInsightPassthroughEnabled", true);
                SetBool(so, "requestScenePermissionOnStartup", true);
            }
            so.ApplyModifiedPropertiesWithoutUndo();
        }
        else Debug.LogWarning("[AntLaunch] OVRCameraRig 上沒有 OVRManager");

        Transform head = rig.transform.Find("TrackingSpace/CenterEyeAnchor");
        if (head == null)
        {
            Debug.LogError("[AntLaunch] OVRCameraRig 裡找不到 TrackingSpace/CenterEyeAnchor,場景未存檔");
            return;
        }
        var cam = head.GetComponent<Camera>();
        if (cam != null) cam.nearClipPlane = 0.01f;

        // 嘴巴:和 FullTest 的 TonguePivot 同位置
        var mouth = new GameObject("Mouth").transform;
        mouth.SetParent(head, false);
        mouth.localPosition = new Vector3(0f, -0.08f, 0.08f);

        var systems = new GameObject("Systems");
        BlowSource blow;
        BlowoutDepthProbe probe = null;
        if (horn)
        {
            probe = CopyDepthProbe(scene, head);
            if (probe == null)
            {
                Debug.LogError("[AntLaunch] 沒有複製到深度偵測,場景未存檔");
                return;
            }
            var mic = systems.AddComponent<BlowMicDetector>();
            mic.depthProbe = probe;
            var micSource = systems.AddComponent<MicBlowSource>();
            micSource.mic = mic;
            blow = micSource;
        }
        else
        {
            blow = systems.AddComponent<TriggerBlowSource>();
        }

        var hud = systems.AddComponent<BlowWorldHud>();
        hud.source = blow;
        hud.head = head;

        // 舌頭、螞蟻、靶、發射
        var launcher = AntLaunchSceneParts.Add(systems, mouth, head, blow, true);
        hud.launcher = launcher;
        if (probe != null)
        {
            launcher.depthProbe = probe;
            launcher.tongueFollowsDepth = true;
        }

        // 吹龍版:從 FullTest 複製一隻天敵
        if (horn)
        {
            var heron = CopyHeron(scene, head);
            if (heron != null) systems.AddComponent<HeronTestDriver>().heron = heron;
            else Debug.LogWarning("[AntLaunch] 沒有複製到天敵,場景裡不會有鳥");
        }

        Directory.CreateDirectory(Path.GetDirectoryName(path));
        if (EditorSceneManager.SaveScene(scene, path))
            Debug.Log("[AntLaunch] " + (horn ? "吹龍" : "頭盔") + "測試場景已建立:" + path);
        else
            Debug.LogError("[AntLaunch] 存檔失敗:" + path);
    }

    // 唯讀開啟 MechanismTest,把 DepthProbe(BlowoutDepthProbe + EnvironmentRaycastManager + DepthStatusLogger)整個複製過來,
    // 參數和 MechanismTest 完全一樣。複製完關閉 MechanismTest,不存檔。
    static BlowoutDepthProbe CopyDepthProbe(Scene target, Transform head)
    {
        Scene mech = EditorSceneManager.OpenScene(MechanismScenePath, OpenSceneMode.Additive);
        try
        {
            BlowoutDepthProbe source = null;
            foreach (var root in mech.GetRootGameObjects())
            {
                source = root.GetComponentInChildren<BlowoutDepthProbe>(true);
                if (source != null) break;
            }
            if (source == null)
            {
                Debug.LogError("[AntLaunch] MechanismTest 裡找不到 BlowoutDepthProbe");
                return null;
            }

            var copy = Object.Instantiate(source.gameObject);
            copy.name = "DepthProbe";
            copy.transform.SetParent(null, false);
            SceneManager.MoveGameObjectToScene(copy, target);
            var probe = copy.GetComponent<BlowoutDepthProbe>();
            probe.head = head;   // 原本指向 MechanismTest 的 CenterEyeAnchor
            Debug.Log("[AntLaunch] 已從 MechanismTest 複製 DepthProbe(MechanismTest 沒有存檔)");
            return probe;
        }
        finally
        {
            EditorSceneManager.CloseScene(mech, true);
        }
    }

    // 唯讀開啟 FullTest,複製啟用中的天敵(HeronRoot:HeronThreat、HeronNeckAim、HeronHipLean、HeronDeathScreen 和模型)。
    // 複製完關閉 FullTest,不存檔。指向 FullTest 其他物件的欄位重新設定:
    //   player = 這個場景的頭;expansion = 無(沒有膨脹,擋不住咬,只能靠噴螞蟻);stages = 無、不限區域;計時自動出發。
    static HeronThreat CopyHeron(Scene target, Transform head)
    {
        if (!File.Exists(FullTestScenePath))
        {
            Debug.LogError("[AntLaunch] 找不到 " + FullTestScenePath);
            return null;
        }
        Scene full = EditorSceneManager.OpenScene(FullTestScenePath, OpenSceneMode.Additive);
        try
        {
            HeronThreat source = null;
            foreach (var root in full.GetRootGameObjects())
            {
                foreach (var h in root.GetComponentsInChildren<HeronThreat>(true))
                {
                    if (h.heronEnabled && h.gameObject.activeInHierarchy) { source = h; break; }
                }
                if (source != null) break;
            }
            if (source == null)
            {
                Debug.LogError("[AntLaunch] FullTest 裡找不到啟用中的 HeronThreat");
                return null;
            }

            var copy = Object.Instantiate(source.gameObject);
            copy.name = "HeronRoot";
            copy.transform.SetParent(null, true);
            SceneManager.MoveGameObjectToScene(copy, target);

            var heron = copy.GetComponent<HeronThreat>();
            heron.player = head;
            heron.expansion = null;
            heron.stages = null;
            heron.requireZone = false;
            heron.useTimer = true;
            heron.hiddenSeconds = new Vector2(3f, 5f);
            heron.heronEnabled = true;

            // 起點:面向玩家(原點)
            Vector3 toPlayer = -HeronHome; toPlayer.y = 0f;
            copy.transform.SetPositionAndRotation(HeronHome,
                Quaternion.LookRotation(toPlayer.normalized) * Quaternion.Euler(0f, heron.modelYawOffsetDeg, 0f));

            var death = copy.GetComponent<HeronDeathScreen>();
            if (death != null) death.head = head;

            // 螞蟻受擊範圍(沿骨架,沒有碰撞體)+ 打中就壓制天敵
            var volume = copy.AddComponent<AntHitVolume>();
            var suppressor = copy.AddComponent<HeronSuppressor>();
            suppressor.heron = heron;
            suppressor.hitVolume = volume;

            Debug.Log($"[AntLaunch] 已從 FullTest 複製天敵 {source.name}(FullTest 沒有存檔),起點 {HeronHome}");
            return heron;
        }
        finally
        {
            EditorSceneManager.CloseScene(full, true);
        }
    }

    static void SetInt(SerializedObject so, string name, int value)
    {
        var p = so.FindProperty(name);
        if (p != null) p.intValue = value;
        else Debug.LogWarning("[AntLaunch] OVRManager 找不到欄位 " + name);
    }

    static void SetBool(SerializedObject so, string name, bool value)
    {
        var p = so.FindProperty(name);
        if (p != null) p.boolValue = value;
        else Debug.LogWarning("[AntLaunch] OVRManager 找不到欄位 " + name);
    }

    static void BuildAndRunInternal(string scenePath, string packageName, string productName, string createMenuName)
    {
        if (!File.Exists(scenePath))
        {
            EditorUtility.DisplayDialog("AntLaunch", "還沒有 " + scenePath + ",請先執行「" + createMenuName + "」。", "OK");
            return;
        }
        if (EditorUserBuildSettings.activeBuildTarget != BuildTarget.Android)
        {
            EditorUtility.DisplayDialog("AntLaunch", "目前的平台不是 Android,請先在 Build Profiles 切到 Android。", "OK");
            return;
        }
        if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;

        var android = NamedBuildTarget.Android;
        string oldId = PlayerSettings.GetApplicationIdentifier(android);
        string oldProduct = PlayerSettings.productName;
        string apkPath = "Temp/AntLaunchBuild/" + productName + ".apk";

        if (!EditorUtility.DisplayDialog("AntLaunch",
                $"只打包 {scenePath},並安裝、啟動到接著的頭盔。\n\n" +
                $"打包期間暫時改成:\n套件 {packageName}\n產品名 {productName}\n\n" +
                $"打包結束後改回:\n套件 {oldId}\n產品名 {oldProduct}",
                "開始", "取消"))
            return;

        Directory.CreateDirectory(Path.GetDirectoryName(apkPath));
        try
        {
            PlayerSettings.SetApplicationIdentifier(android, packageName);
            PlayerSettings.productName = productName;

            var options = new BuildPlayerOptions
            {
                scenes = new[] { scenePath },
                locationPathName = apkPath,
                target = BuildTarget.Android,
                targetGroup = BuildTargetGroup.Android,
                options = BuildOptions.AutoRunPlayer,
            };
            var report = BuildPipeline.BuildPlayer(options);
            Debug.Log($"[AntLaunch] 打包結果:{report.summary.result},錯誤 {report.summary.totalErrors} 個,APK:{apkPath}");
        }
        finally
        {
            PlayerSettings.SetApplicationIdentifier(android, oldId);
            PlayerSettings.productName = oldProduct;
            AssetDatabase.SaveAssets();
            Debug.Log($"[AntLaunch] 套件名稱已改回 {PlayerSettings.GetApplicationIdentifier(android)},產品名 {PlayerSettings.productName}");
        }
    }
}
