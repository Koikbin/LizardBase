using System.IO;
using TMPro;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.SceneManagement;
using UnityEngine;

// 手部追蹤可行性測試(probe/hand-tracking 分支):
//   Tools/手部追蹤測試/建立場景            → 重建 Assets/HandProbe/HandTrackingProbe.unity
//   Tools/手部追蹤測試/打包並安裝到頭盔    → 只打包這個場景,另一個套件名稱(不會覆蓋遊戲 App)
// 不改 Build Settings、不改專案設定(OVRProjectConfig / OculusRuntimeSettings / AndroidManifest)。
// 這個場景的 OVRManager:Floor Level、不開手和手把同時追蹤(Multimodal)、Wide Motion Mode 先關(HUD 上切換)。
public static class HandProbeBuilder
{
    public const string ScenePath = "Assets/HandProbe/HandTrackingProbe.unity";
    const string PackageName = "com.nova7.lizard.handprobe";
    const string ProductName = "LizardBase HandProbe";
    const string ApkPath = "Temp/HandProbeBuild/HandProbe.apk";
    const string FontPath = "Assets/Fonts/NotoSansTC SDF.asset";
    const string CoreRoot = "Packages/com.meta.xr.sdk.core/Prefabs/";

    [MenuItem("Tools/手部追蹤測試/建立場景")]
    public static void CreateSceneMenu()
    {
        if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
        if (File.Exists(ScenePath) &&
            !EditorUtility.DisplayDialog("手部追蹤測試", ScenePath + " 已經存在,要重建嗎?", "重建", "取消"))
            return;
        CreateScene();
    }

    public static void CreateScene()
    {
        var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
        var font = AssetDatabase.LoadAssetAtPath<TMP_FontAsset>(FontPath);

        // 燈
        var light = new GameObject("Directional Light").AddComponent<Light>();
        light.type = LightType.Directional;
        light.transform.rotation = Quaternion.Euler(50f, -30f, 0f);

        // 攝影機 rig + OVRManager
        var rigPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(CoreRoot + "OVRCameraRig.prefab");
        var rigGo = (GameObject)PrefabUtility.InstantiatePrefab(rigPrefab, scene);
        var rig = rigGo.GetComponent<OVRCameraRig>();
        var manager = rigGo.GetComponent<OVRManager>();
        if (manager == null) manager = rigGo.AddComponent<OVRManager>();
        manager.trackingOriginType = OVRManager.TrackingOrigin.FloorLevel;
        manager.SimultaneousHandsAndControllersEnabled = false;
        manager.launchSimultaneousHandsControllersOnStartup = false;
        manager.controllerDrivenHandPosesType = OVRManager.ControllerDrivenHandPosesType.None;
        manager.wideMotionModeHandPosesEnabled = false;
        manager.isInsightPassthroughEnabled = false;
        EditorUtility.SetDirty(manager);
        rig.EnsureGameObjectIntegrity();

        // 左右手:OVRHand + OVRSkeleton + OVRMesh(OpenXR 手部骨架)
        var handPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(CoreRoot + "OVRHandPrefab.prefab");
        var leftGo = MakeHand(handPrefab, rig.leftHandAnchor, true);
        var rightGo = MakeHand(handPrefab, rig.rightHandAnchor, false);

        // 地面(Floor Level:y = 0 是頭盔設定的地面)
        var ground = GameObject.CreatePrimitive(PrimitiveType.Plane);
        ground.name = "地面";
        ground.transform.localScale = new Vector3(1f, 1f, 1f);
        var gm = new Material(Shader.Find("Universal Render Pipeline/Lit")) { color = new Color(0.32f, 0.34f, 0.36f) };
        AssetDatabase.CreateAsset(gm, "Assets/HandProbe/HandProbeGround.mat");
        ground.GetComponent<Renderer>().sharedMaterial = gm;

        // 高度標記(位置由 HUD 依頭的方向擺)
        var markers = new GameObject("高度標記").transform;
        var mm = new Material(Shader.Find("Universal Render Pipeline/Unlit")) { color = new Color(1f, 0.75f, 0.2f) };
        AssetDatabase.CreateAsset(mm, "Assets/HandProbe/HandProbeMarker.mat");
        foreach (var (name, h) in new[] { ("膝蓋", 0.5f), ("大腿", 0.62f), ("腰", 1.0f) })
        {
            var m = new GameObject(name).transform;
            m.SetParent(markers, false);
            m.localPosition = new Vector3(0f, h, 0f);
            var bar = GameObject.CreatePrimitive(PrimitiveType.Cube);
            Object.DestroyImmediate(bar.GetComponent<Collider>());
            bar.name = "橫條";
            bar.transform.SetParent(m, false);
            bar.transform.localScale = new Vector3(0.7f, 0.008f, 0.008f);
            bar.GetComponent<Renderer>().sharedMaterial = mm;
            var label = new GameObject("字").AddComponent<TextMeshPro>();
            label.transform.SetParent(m, false);
            label.transform.localPosition = new Vector3(-0.42f, 0f, 0f);
            label.transform.localRotation = Quaternion.Euler(0f, 180f, 0f);   // 面向玩家
            label.rectTransform.sizeDelta = new Vector2(0.2f, 0.06f);
            label.fontSize = 0.25f;
            label.alignment = TextAlignmentOptions.Center;
            label.text = name;
            if (font != null) label.font = font;
        }

        // 量測 + 面板
        var probeGo = new GameObject("HandProbe");
        var probe = probeGo.AddComponent<HandProbe>();
        probe.rig = rig;
        probe.manager = manager;
        probe.leftHand = leftGo.GetComponent<OVRHand>();
        probe.rightHand = rightGo.GetComponent<OVRHand>();
        probe.leftSkeleton = leftGo.GetComponent<OVRSkeleton>();
        probe.rightSkeleton = rightGo.GetComponent<OVRSkeleton>();
        // OVRBody 先關著:沒權限時 OnEnable 會把自己關掉,HandProbe 拿到權限才打開
        var bodyGo = new GameObject("OVRBody(上半身)");
        bodyGo.transform.SetParent(probeGo.transform, false);
        bodyGo.SetActive(false);
        probe.body = bodyGo.AddComponent<OVRBody>();
        probe.body.ProvidedSkeletonType = OVRPlugin.BodyJointSet.UpperBody;
        var hud = probeGo.AddComponent<HandProbeHud>();
        hud.probe = probe;
        hud.font = font;
        hud.markers = markers;

        // 吹氣延遲:麥克風偵測(偵測數值和場景1 / 實驗室一樣)+ 舌頭(TongueTrigger,MicOnly)+ 閃光方塊
        var mic = new GameObject("BlowMicDetector").AddComponent<BlowMicDetector>();
        mic.requestedSampleRate = 48000;
        mic.absThresholdDb = -55f;
        mic.marginDb = 15f;
        mic.tonalThresholdDb = 28f;
        mic.tonalWindowSeconds = 0.15f;
        mic.onsetSeconds = 0.1f;
        mic.levelAttackSeconds = 0.05f;
        mic.showHud = false;
        mic.writeLog = false;
        mic.saveWav = false;

        var pivot = new GameObject("TonguePivot").transform;
        pivot.SetParent(rig.centerEyeAnchor, false);
        pivot.localPosition = new Vector3(0f, -0.06f, 0.06f);
        var tongueCube = GameObject.CreatePrimitive(PrimitiveType.Cube);
        tongueCube.name = "Tongue";
        Object.DestroyImmediate(tongueCube.GetComponent<Collider>());
        tongueCube.transform.SetParent(pivot, false);
        tongueCube.transform.localScale = new Vector3(0.015f, 0.006f, 0.001f);
        var tm = new Material(Shader.Find("Universal Render Pipeline/Unlit")) { color = new Color(0.9f, 0.35f, 0.45f) };
        AssetDatabase.CreateAsset(tm, "Assets/HandProbe/HandProbeTongue.mat");
        tongueCube.GetComponent<Renderer>().sharedMaterial = tm;
        var tip = GameObject.CreatePrimitive(PrimitiveType.Sphere);
        tip.name = "Tip";
        Object.DestroyImmediate(tip.GetComponent<Collider>());
        tip.transform.SetParent(pivot, false);
        tip.transform.localScale = Vector3.one * 0.02f;
        tip.GetComponent<Renderer>().sharedMaterial = tm;
        var tongue = pivot.gameObject.AddComponent<TongueTrigger>();
        tongue.tongue = tongueCube.transform;
        tongue.tip = tip.transform;
        tongue.useDepth = true;                       // useDepth 打開才看麥克風
        tongue.lengthSource = TongueTrigger.LengthSource.MicOnly;
        tongue.micInput = mic;
        tongue.triggerAlsoWorks = false;              // 只量吹氣
        tongue.allowDepthToggle = false;
        tongue.showDepthState = false;
        tongue.maxLength = 0.35f;                     // 公尺(TonguePivot 在頭底下,縮放 1)
        tongue.smoothing = 12f;                       // 和遊戲一樣

        // 閃光方塊:舌頭到 10% 的那一幀亮起(慢動作影片對時用),放在視野右下
        var flash = GameObject.CreatePrimitive(PrimitiveType.Quad);
        flash.name = "延遲閃光";
        Object.DestroyImmediate(flash.GetComponent<Collider>());
        flash.transform.SetParent(rig.centerEyeAnchor, false);
        flash.transform.localPosition = new Vector3(0.12f, -0.1f, 0.5f);
        flash.transform.localScale = Vector3.one * 0.08f;
        var fm = new Material(Shader.Find("Universal Render Pipeline/Unlit")) { color = Color.white };
        AssetDatabase.CreateAsset(fm, "Assets/HandProbe/HandProbeFlash.mat");
        flash.GetComponent<Renderer>().sharedMaterial = fm;

        var latency = probeGo.AddComponent<BlowLatencyProbe>();
        latency.mic = mic;
        latency.tongue = tongue;
        latency.flash = flash.GetComponent<Renderer>();
        hud.latency = latency;

        EditorSceneManager.SaveScene(scene, ScenePath);
        AssetDatabase.SaveAssets();
        Debug.Log("[HandProbe] 場景建立完成 " + ScenePath);
    }

    static GameObject MakeHand(GameObject prefab, Transform anchor, bool left)
    {
        var go = (GameObject)PrefabUtility.InstantiatePrefab(prefab, anchor);
        go.name = left ? "左手 OVRHand" : "右手 OVRHand";
        Set(go.GetComponent<OVRHand>(), "HandType", (int)(left ? OVRHand.Hand.HandLeft : OVRHand.Hand.HandRight));
        Set(go.GetComponent<OVRSkeleton>(), "_skeletonType", (int)(left ? OVRSkeleton.SkeletonType.XRHandLeft : OVRSkeleton.SkeletonType.XRHandRight));
        Set(go.GetComponent<OVRMesh>(), "_meshType", (int)(left ? OVRMesh.MeshType.XRHandLeft : OVRMesh.MeshType.XRHandRight));
        return go;
    }

    static void Set(Object o, string field, int value)
    {
        if (o == null) { Debug.LogWarning("[HandProbe] 手的 prefab 少了元件,設定不到 " + field); return; }
        var so = new SerializedObject(o);
        var p = so.FindProperty(field);
        if (p == null) { Debug.LogWarning($"[HandProbe] {o.GetType().Name} 找不到欄位 {field}"); return; }
        p.intValue = value;
        so.ApplyModifiedPropertiesWithoutUndo();
    }

    [MenuItem("Tools/手部追蹤測試/打包並安裝到頭盔")]
    public static void BuildAndRun()
    {
        if (!File.Exists(ScenePath))
        {
            EditorUtility.DisplayDialog("手部追蹤測試", "找不到 " + ScenePath + ",請先執行「建立場景」。", "OK");
            return;
        }
        if (EditorUserBuildSettings.activeBuildTarget != BuildTarget.Android)
        {
            EditorUtility.DisplayDialog("手部追蹤測試", "目前的平台不是 Android,請先在 Build Profiles 切到 Android。", "OK");
            return;
        }
        if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;

        var android = NamedBuildTarget.Android;
        string oldId = PlayerSettings.GetApplicationIdentifier(android);
        string oldProduct = PlayerSettings.productName;
        if (!EditorUtility.DisplayDialog("手部追蹤測試",
                $"只打包 HandTrackingProbe,並安裝、啟動到接著的頭盔。\n\n" +
                $"打包期間暫時改成:\n套件 {PackageName}\n產品名 {ProductName}\n\n" +
                $"打包結束後改回:\n套件 {oldId}\n產品名 {oldProduct}",
                "開始", "取消"))
            return;

        Directory.CreateDirectory(Path.GetDirectoryName(ApkPath));
        try
        {
            PlayerSettings.SetApplicationIdentifier(android, PackageName);
            PlayerSettings.productName = ProductName;
            var options = new BuildPlayerOptions
            {
                scenes = new[] { ScenePath },
                locationPathName = ApkPath,
                target = BuildTarget.Android,
                targetGroup = BuildTargetGroup.Android,
                options = BuildOptions.AutoRunPlayer,
            };
            var report = BuildPipeline.BuildPlayer(options);
            Debug.Log($"[HandProbe] 打包結果:{report.summary.result},錯誤 {report.summary.totalErrors} 個,APK:{ApkPath}");
        }
        finally
        {
            PlayerSettings.SetApplicationIdentifier(android, oldId);
            PlayerSettings.productName = oldProduct;
            AssetDatabase.SaveAssets();
            Debug.Log($"[HandProbe] 套件名稱已改回 {PlayerSettings.GetApplicationIdentifier(android)},產品名 {PlayerSettings.productName}");
        }
    }
}
