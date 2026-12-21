using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

// 手模型(Assets/NOVA/實驗室/手和手環.fbx)匯入時的暫時修正。2026-12-18 把 LUV手.fbx 覆蓋進來用,
// 新檔面數低很多(每隻手 61 萬 → 約 7 千頂點),但匯出時:
//   1. 帶了 Camera、Light → 不匯入(不然每隻手底下多一台相機、一盞燈)
//   2. 多了用不到的物件(圓柱體、骨架.001/.004,骨架沒綁到網格)→ 刪掉
//   3. 左手(球體.004)離開手環、轉了方向,右手(球體.003)也偏了一點 → 手環和兩隻手擺回舊模型的位置、角度
// 新檔單位是公分(File Scale 0.01):網格縮成 1/100、物件縮放放大 100 倍,位置不變。
// 所以縮放要乘上倍數(用手環 圓柱體.006 的縮放算,新舊網格比例一樣)。
//
// 建模那邊重新匯出正確的檔案(左手在手環裡、沒有相機燈光)之後,刪掉這個檔案再重新匯入就好。
public class HandModelImportFix : AssetPostprocessor
{
    const string HandPath = "Assets/NOVA/實驗室/手和手環.fbx";

    struct P
    {
        public Vector3 pos; public Quaternion rot; public Vector3 scale;
        public P(Vector3 p, Quaternion r, Vector3 s) { pos = p; rot = r; scale = s; }
    }

    // 舊模型(2026-11-30 的 手和手環.fbx)裡各部位的本地位置、角度、縮放
    static readonly Dictionary<string, P> OldPose = new Dictionary<string, P>
    {
        { "圓柱體.006", new P(new Vector3(5.69340563f, 7.39725f, 4.12998152f), new Quaternion(-0.305387527f, 0.391702f, 0.7551031f, 0.427933782f), new Vector3(2.03810263f, 2.03810287f, 0.120355353f)) },
        { "圓柱體.005", new P(new Vector3(-0.1463027f, 0.0648787f, -0.39038372f), new Quaternion(0.01009598f, 0.00339692249f, -0.6780737f, 0.7349168f), new Vector3(0.9354785f, 0.935840845f, 2.48046f)) },
        { "圓柱體.008", new P(new Vector3(6.003677f, 7.14002657f, 3.550373f), new Quaternion(-0.2612134f, -0.4212301f, -0.662719965f, 0.5613689f), new Vector3(1.89734292f, 1.897344f, 0.0709593147f)) },
        { "球體.003", new P(new Vector3(-1.51504076f, 15.6837873f, -4.1443f), new Quaternion(0.7071068f, -5.76011558E-08f, 5.760116E-08f, 0.707106769f), new Vector3(-5.984517f, -6.12905931f, -3.74511385f)) },
        { "球體.004", new P(new Vector3(0.167141557f, 15.6837873f, -4.1443f), new Quaternion(-0.7071068f, -5.7601163E-08f, -5.7601163E-08f, 0.7071068f), new Vector3(5.984517f, 6.12905931f, 3.74511385f)) },
    };

    // 圓柱體.005 是 圓柱體.006 的子物件:縮放、位置都是相對父物件的
    static readonly HashSet<string> ChildOfScaled = new HashSet<string> { "圓柱體.005" };

    void OnPreprocessModel()
    {
        if (assetPath != HandPath) return;
        var importer = (ModelImporter)assetImporter;
        importer.importCameras = false;
        importer.importLights = false;
    }

    void OnPostprocessModel(GameObject root)
    {
        if (assetPath != HandPath) return;

        // 用不到的物件
        var remove = new List<GameObject>();
        foreach (Transform t in root.transform)
            if (t.name == "圓柱體" || t.name == "Camera" || t.name == "Light" || t.name.StartsWith("骨架"))
                remove.Add(t.gameObject);
        foreach (var g in remove) Object.DestroyImmediate(g);

        // 縮放倍數:手環現在的縮放 / 舊的縮放(舊檔 = 1,新檔公分 = 100)
        var band = root.transform.Find("圓柱體.006");
        float factor = band != null ? band.localScale.x / OldPose["圓柱體.006"].scale.x : 1f;
        factor = Mathf.Round(factor * 1000f) / 1000f;

        foreach (var t in root.GetComponentsInChildren<Transform>(true))
        {
            if (!OldPose.TryGetValue(t.name, out var p)) continue;
            bool child = ChildOfScaled.Contains(t.name);
            // 子物件:父物件縮放放大了 factor 倍,本地位置要除回來;縮放是相對的,不變
            t.localPosition = child ? p.pos / factor : p.pos;
            t.localRotation = p.rot;
            t.localScale = child ? p.scale : p.scale * factor;
        }
        Debug.Log($"[HandModelImportFix] {assetPath}:刪掉 {remove.Count} 個多餘物件,手環和手擺回舊位置(縮放倍數 {factor})");
    }
}
