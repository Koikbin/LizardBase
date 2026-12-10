using TMPro;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

// 手部輸入階段 0 的場景設定(只改目前開著的場景,不改專案設定):
//   1. OVRManager:Wide Motion Mode 開、手和手把同時追蹤(Multimodal)關(含啟動時開啟)
//   2. 左右手骨架:rig 底下已經有 OVRHand + OVRSkeleton(XR Hand)就沿用;沒有就在 TrackingSpace 底下建一組
//      (Update Root Pose 開,和實驗室的 HandSkeleton_L/R 一樣)。不加 OVRMesh,手的外觀仍是蜥蜴手。
//   3. Player 底下加 HandInput 並接好參考
// 可以重複執行,已經設定過的不會重複加。
public static class HandInputSetup
{
    const string FontPath = "Assets/Fonts/NotoSansTC SDF.asset";

    [MenuItem("Tools/手部輸入/設定目前場景(WMM、手部骨架、HandInput)")]
    public static void SetupActiveScene()
    {
        var report = Setup(showDebugPanel: true);
        Debug.Log(report);
        EditorUtility.DisplayDialog("手部輸入", report, "好");
    }

    public static string Setup(bool showDebugPanel)
    {
        var scene = EditorSceneManager.GetActiveScene();
        var rig = Object.FindFirstObjectByType<OVRCameraRig>(FindObjectsInactive.Include);
        if (rig == null) return $"[HandInputSetup] {scene.name}:找不到 OVRCameraRig,沒有改任何東西";
        var sb = new System.Text.StringBuilder($"[HandInputSetup] {scene.name}\n");

        // 1. OVRManager
        var manager = rig.GetComponent<OVRManager>();
        if (manager == null) manager = Object.FindFirstObjectByType<OVRManager>(FindObjectsInactive.Include);
        if (manager != null)
        {
            Undo.RecordObject(manager, "手部輸入設定");
            manager.wideMotionModeHandPosesEnabled = true;
            manager.SimultaneousHandsAndControllersEnabled = false;
            manager.launchSimultaneousHandsControllersOnStartup = false;
            PrefabUtility.RecordPrefabInstancePropertyModifications(manager);
            sb.Append($"OVRManager:WMM 開、Multimodal 關(Controller Driven Hand Poses 維持 {manager.controllerDrivenHandPosesType})\n");
        }
        else sb.Append("找不到 OVRManager!\n");

        // 2. 手部骨架
        var leftHand = FindHand(rig, OVRPlugin.Hand.HandLeft) ?? CreateHand(rig, true, sb);
        var rightHand = FindHand(rig, OVRPlugin.Hand.HandRight) ?? CreateHand(rig, false, sb);
        sb.Append($"手部骨架:左 {Path(leftHand.transform)}、右 {Path(rightHand.transform)}\n");

        // 3. HandInput
        var input = Object.FindFirstObjectByType<HandInput>(FindObjectsInactive.Include);
        if (input == null)
        {
            Transform parent = rig.transform.parent != null ? rig.transform.parent : null;   // Player
            var go = new GameObject("HandInput");
            Undo.RegisterCreatedObjectUndo(go, "手部輸入設定");
            if (parent != null) go.transform.SetParent(parent, false);
            input = go.AddComponent<HandInput>();
            sb.Append($"新增 HandInput 在 {(parent != null ? Path(parent) : "場景根")} 底下\n");
        }
        Undo.RecordObject(input, "手部輸入設定");
        input.rig = rig;
        input.manager = manager;
        input.leftHand = leftHand;
        input.rightHand = rightHand;
        input.leftSkeleton = leftHand.GetComponent<OVRSkeleton>();
        input.rightSkeleton = rightHand.GetComponent<OVRSkeleton>();
        input.elbowTracker = Object.FindFirstObjectByType<ElbowTracker>(FindObjectsInactive.Include);
        input.debugFont = AssetDatabase.LoadAssetAtPath<TMP_FontAsset>(FontPath);
        input.showDebugPanel = showDebugPanel;
        EditorUtility.SetDirty(input);
        sb.Append($"手肘:{(input.elbowTracker != null ? Path(input.elbowTracker.transform) : "場景裡沒有 ElbowTracker")}\n");
        sb.Append($"偵錯面板:{(showDebugPanel ? "開" : "關")}\n");

        EditorSceneManager.MarkSceneDirty(scene);
        return sb.ToString();
    }

    // ---------- 階段 1:蜥蜴手對到手掌、地面校準按鈕 ----------

    [MenuItem("Tools/手部輸入/設定目前場景:蜥蜴手與地面校準按鈕(階段 1)")]
    public static void SetupStage1Menu()
    {
        var report = SetupStage1();
        Debug.Log(report);
        EditorUtility.DisplayDialog("手部輸入", report, "好");
    }

    // calibrationShowMode:實驗室 = 引導在等 ground_calibrated 的那一步;場景 1 = 還沒校準過就顯示
    public static string SetupStage1()
    {
        var scene = EditorSceneManager.GetActiveScene();
        var sb = new System.Text.StringBuilder($"[HandInputSetup 階段 1] {scene.name}\n");
        var rig = Object.FindFirstObjectByType<OVRCameraRig>(FindObjectsInactive.Include);
        if (rig == null) return sb.Append("找不到 OVRCameraRig").ToString();

        foreach (var pair in new[] { (rig.leftHandAnchor, "FP_Hand_L", HandInput.Side.Left), (rig.rightHandAnchor, "FP_Hand_R", HandInput.Side.Right) })
        {
            var t = pair.Item1 != null ? pair.Item1.Find(pair.Item2) : null;
            if (t == null) { sb.Append($"找不到 {pair.Item2}\n"); continue; }
            var pose = t.GetComponent<LizardHandPose>();
            if (pose == null) pose = Undo.AddComponent<LizardHandPose>(t.gameObject);
            Undo.RecordObject(pose, "手部輸入設定");
            pose.side = pair.Item3;
            EditorUtility.SetDirty(pose);
            sb.Append($"{Path(t)}:LizardHandPose({pair.Item3}){(t.GetComponent<HandSurfaceStop>() != null ? ",配合 HandSurfaceStop" : "")}\n");
        }

        var btn = Object.FindFirstObjectByType<GroundCalibrationButton>(FindObjectsInactive.Include);
        if (btn == null)
        {
            // 主要的引導(有台詞資料、啟用中的那個;場景 1 還有天敵、沼澤的 GuideRunner)
            GuideRunner runner = null;
            var reminder = Object.FindFirstObjectByType<GuideGroundReminder>(FindObjectsInactive.Include);
            if (reminder != null) runner = reminder.runner;
            if (runner == null)
                foreach (var r in Object.FindObjectsByType<GuideRunner>(FindObjectsInactive.Exclude, FindObjectsSortMode.None))
                    if (r.script != null && (runner == null || r.name.StartsWith("AIGuide"))) runner = r;
            var go = new GameObject("地面校準按鈕(伸手碰)");
            Undo.RegisterCreatedObjectUndo(go, "手部輸入設定");
            if (runner != null) go.transform.SetParent(runner.transform, false);
            btn = go.AddComponent<GroundCalibrationButton>();
            btn.runner = runner;
            bool isLab = scene.path.Contains("實驗室");
            btn.showMode = isLab ? GroundCalibrationButton.ShowMode.DuringCalibrationStep : GroundCalibrationButton.ShowMode.UntilCalibrated;
            if (!isLab) { btn.sideMeters = -0.25f; btn.belowEyeMeters = 0.35f; }   // 場景 1:放左前方,不擋正前方
            sb.Append($"新增 地面校準按鈕({btn.showMode}){(runner != null ? $" 在 {Path(runner.transform)} 底下" : "")}\n");
        }
        else sb.Append($"已經有地面校準按鈕:{Path(btn.transform)}\n");

        foreach (var r in Object.FindObjectsByType<GuideGroundReminder>(FindObjectsInactive.Include, FindObjectsSortMode.None))
        {
            Undo.RecordObject(r, "手部輸入設定");
            r.reminder = "一隻手放在要爬行的高度，另一隻手碰「校準地面」";
            EditorUtility.SetDirty(r);
            sb.Append($"{Path(r.transform)}:提醒文字改成「{r.reminder}」\n");
        }

        EditorSceneManager.MarkSceneDirty(scene);
        return sb.ToString();
    }

    static OVRHand FindHand(OVRCameraRig rig, OVRPlugin.Hand side)
    {
        foreach (var h in rig.GetComponentsInChildren<OVRHand>(true))
        {
            var sk = h.GetComponent<OVRSkeleton>();
            if (sk == null || h.GetHand() != side) continue;
            var t = sk.GetSkeletonType();
            if (t == OVRSkeleton.SkeletonType.XRHandLeft || t == OVRSkeleton.SkeletonType.XRHandRight) return h;
        }
        return null;
    }

    static OVRHand CreateHand(OVRCameraRig rig, bool left, System.Text.StringBuilder sb)
    {
        var go = new GameObject(left ? "HandSkeleton_L" : "HandSkeleton_R");
        Undo.RegisterCreatedObjectUndo(go, "手部輸入設定");
        go.transform.SetParent(rig.trackingSpace, false);
        var hand = go.AddComponent<OVRHand>();
        var sk = go.AddComponent<OVRSkeleton>();
        Set(hand, "HandType", (int)(left ? OVRHand.Hand.HandLeft : OVRHand.Hand.HandRight));
        Set(sk, "_skeletonType", (int)(left ? OVRSkeleton.SkeletonType.XRHandLeft : OVRSkeleton.SkeletonType.XRHandRight));
        SetBool(sk, "_updateRootPose", true);
        sb.Append($"新增 {go.name}(TrackingSpace 底下,OVRHand + OVRSkeleton XR Hand,Update Root Pose 開)\n");
        return hand;
    }

    static void Set(Object o, string field, int value)
    {
        var so = new SerializedObject(o);
        var p = so.FindProperty(field);
        if (p == null) { Debug.LogError($"[HandInputSetup] {o.GetType().Name} 沒有欄位 {field}"); return; }
        p.intValue = value;
        so.ApplyModifiedPropertiesWithoutUndo();
    }

    static void SetBool(Object o, string field, bool value)
    {
        var so = new SerializedObject(o);
        var p = so.FindProperty(field);
        if (p == null) { Debug.LogError($"[HandInputSetup] {o.GetType().Name} 沒有欄位 {field}"); return; }
        p.boolValue = value;
        so.ApplyModifiedPropertiesWithoutUndo();
    }

    static string Path(Transform t)
    {
        string p = t.name;
        for (var x = t.parent; x != null; x = x.parent) p = x.name + "/" + p;
        return p;
    }
}
