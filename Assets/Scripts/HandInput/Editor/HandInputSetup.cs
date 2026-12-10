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
