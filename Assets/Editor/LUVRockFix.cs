// 場景1.0：LUV場景更新 換進來的物件重做碰撞，石頭(物件_4210 系列)換成修好的網格(反面翻正、補小洞)。
// 用法：打開 場景1.0.unity → 選單 Lizard > LUV 碰撞重做(含石頭修正)。可以重複執行。
// 碰撞規則和 TerrainSetup 一樣：比 60° 陡、相連高度 >= 0.4 m 的面是可爬峭壁(_CliffCollider, Climbable)，其餘是地面(_GroundCollider)。
// 2026-12-18 Unity 卡死把 Scene1LUVColliders.asset 寫成全部是 0，這個工具會刪掉它、改存到 Scene1LUVColliders2.asset。
using System.Collections.Generic;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

[InitializeOnLoad]
public static class LUVRockFix
{
    const string ScenePath = "Assets/NOVA/太空/Scenes/場景1.0.unity";

    // 還沒產生新碰撞檔時，Unity 編譯完自動跑一次(不用找選單)
    static LUVRockFix()
    {
        EditorApplication.delayCall += () =>
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode || EditorApplication.isCompiling) return;
            if (System.IO.File.Exists(ColliderAsset)) return;
            if (SessionState.GetBool("LUVRockFix.autoTried", false)) return;
            SessionState.SetBool("LUVRockFix.autoTried", true);
            Debug.Log("[LUVRockFix] 自動執行：還沒有 " + ColliderAsset);
            Run();
        };
    }

    const string FixedMeshAsset = "Assets/Generated/LUVRockFixed.asset";
    const string BrokenColliderAsset = "Assets/Generated/Scene1LUVColliders.asset";
    const string ColliderAsset = "Assets/Generated/Scene1LUVColliders2.asset";
    const string RockPrefix = "物件_4210";
    const float ClimbAngleDeg = 60f, MinCliffHeight = 0.4f, WeldSize = 0.01f;

    // 島嶼底下要重做碰撞的物件(網格被換過的)：名字 → 是否雙面(沿用原本的碰撞)
    static readonly Dictionary<string, bool> IslandTargets = new Dictionary<string, bool>
    {
        { "物件_23", false }, { "物件_30", true }, { "物件_45", true }, { "物件_168", true },
        { "物件_4162", false }, { "物件_4190", false }, { "物件_4285", false },
    };

    [MenuItem("Lizard/LUV 碰撞重做(含石頭修正)")]
    static void Run()
    {
        var report = new StringBuilder("[LUVRockFix]\n");
        bool ok = false;
        try
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) { report.AppendLine("❌ 正在 Play，請先停止再執行"); return; }

            // 找到 場景1.0：已經開著就用它，沒開就打開(會先問要不要存目前的場景)
            var scene = SceneManager.GetSceneByPath(ScenePath);
            if (!scene.IsValid() || !scene.isLoaded)
            {
                if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) { report.AppendLine("❌ 取消：沒有打開 場景1.0"); return; }
                scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
                report.AppendLine("已打開 " + ScenePath);
            }
            var island = scene.GetRootGameObjects().FirstOrDefault(g => g.name == "島嶼");
            var swamp = scene.GetRootGameObjects().FirstOrDefault(g => g.name == "沼澤");
            if (island == null || swamp == null) { report.AppendLine("❌ 場景1.0 裡找不到「島嶼」或「沼澤」"); return; }

            // 1. 石頭換成修好的網格
            var fixedMain = AssetDatabase.LoadMainAssetAtPath(FixedMeshAsset) as Mesh;   // 物件_4210_fixed(主物件被 Unity 改名成檔名)
            var fixedByName = AssetDatabase.LoadAllAssetsAtPath(FixedMeshAsset).OfType<Mesh>().GroupBy(m => m.name).ToDictionary(g => g.Key, g => g.First());
            if (fixedMain == null) { report.AppendLine($"❌ 找不到 {FixedMeshAsset}"); return; }

            var rocks = island.GetComponentsInChildren<MeshFilter>(true).Where(f => f.name.StartsWith(RockPrefix)).ToList();
            int swapped = 0;
            foreach (var mf in rocks)
            {
                var cur = mf.sharedMesh;
                if (cur == null) { report.AppendLine($"⚠ {mf.name} 沒有網格"); continue; }
                if (AssetDatabase.GetAssetPath(cur) == FixedMeshAsset) continue;
                Mesh fx = cur.name == RockPrefix ? fixedMain : (fixedByName.TryGetValue(cur.name + "_fixed", out var f) ? f : null);
                if (fx == null) { report.AppendLine($"⚠ {mf.name} 找不到修好的網格(目前 {cur.name})"); continue; }
                mf.sharedMesh = fx;
                swapped++;
            }
            report.AppendLine($"石頭換成修好的網格：{swapped} 顆(共 {rocks.Count} 顆)");

            // 2. 要重做碰撞的物件
            var targets = new List<(MeshFilter mf, bool twoSided)>();
            foreach (var kv in IslandTargets)
            {
                var found = island.GetComponentsInChildren<MeshFilter>(true).Where(f => f.name == kv.Key).ToList();
                if (found.Count != 1) { report.AppendLine($"⚠ 島嶼底下 {kv.Key} 找到 {found.Count} 個，略過"); continue; }
                targets.Add((found[0], kv.Value));
            }
            var ground4 = swamp.GetComponentsInChildren<MeshFilter>(true).Where(f => f.name == "物件_4").ToList();
            if (ground4.Count == 1) targets.Add((ground4[0], true));
            else report.AppendLine($"⚠ 沼澤底下 物件_4 找到 {ground4.Count} 個，略過");
            targets.AddRange(rocks.Select(r => (r, false)));

            // 3. 刪掉舊碰撞子物件和壞掉的碰撞檔
            foreach (var (mf, _) in targets)
                foreach (var c in mf.transform.Cast<Transform>().Where(c => c.name == "_GroundCollider" || c.name == "_CliffCollider").ToList())
                    Object.DestroyImmediate(c.gameObject);
            if (System.IO.File.Exists(BrokenColliderAsset)) { AssetDatabase.DeleteAsset(BrokenColliderAsset); report.AppendLine($"已刪除壞掉的 {BrokenColliderAsset}"); }
            if (AssetDatabase.LoadMainAssetAtPath(ColliderAsset) != null) AssetDatabase.DeleteAsset(ColliderAsset);

            // 4. 分出地面/峭壁
            var made = new List<(Transform parent, string name, bool climb, Mesh mesh)>();
            for (int i = 0; i < targets.Count; i++)
            {
                var (mf, two) = targets[i];
                EditorUtility.DisplayProgressBar("LUV 碰撞重做", mf.name, (float)i / targets.Count);
                var (g, c) = Split(mf, two);
                if (g != null) made.Add((mf.transform, "_GroundCollider", false, g));
                if (c != null) made.Add((mf.transform, "_CliffCollider", true, c));
                report.AppendLine($"{mf.name}{(two ? "(雙面)" : "")}: 地面 {(g ? g.triangles.Length / 3 : 0)} 面、峭壁 {(c ? c.triangles.Length / 3 : 0)} 面");
            }

            // 5. 一次寫進碰撞檔
            AssetDatabase.StartAssetEditing();
            try
            {
                Object container = null;
                foreach (var m in made)
                {
                    if (container == null) { AssetDatabase.CreateAsset(m.mesh, ColliderAsset); container = m.mesh; }
                    else AssetDatabase.AddObjectToAsset(m.mesh, container);
                }
            }
            finally { AssetDatabase.StopAssetEditing(); }

            foreach (var m in made)
            {
                var go = new GameObject(m.name) { layer = 0 };
                go.transform.SetParent(m.parent, false);
                if (m.climb) go.tag = "Climbable";
                go.AddComponent<MeshCollider>().sharedMesh = m.mesh;
            }

            AssetDatabase.SaveAssets();
            Physics.SyncTransforms();
            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene);
            report.AppendLine($"完成：{targets.Count} 個物件、{made.Count} 個碰撞，存在 {ColliderAsset}，場景已存檔");
            ok = true;
        }
        catch (System.Exception e)
        {
            report.AppendLine("❌ 出錯：" + e);
        }
        finally
        {
            EditorUtility.ClearProgressBar();
            var text = report.ToString();
            if (ok) Debug.Log(text); else Debug.LogError(text);
            System.IO.File.WriteAllText("Logs/LUVRockFix.txt", System.DateTime.Now + "\n" + text);
            EditorUtility.DisplayDialog("LUV 碰撞重做", ok ? "完成，場景已存檔。\n詳細結果在 Console 和 Logs/LUVRockFix.txt" : text, "OK");
        }
    }

    static (Mesh ground, Mesh cliff) Split(MeshFilter mf, bool twoSided)
    {
        var mesh = mf.sharedMesh;
        var local = mesh.vertices;
        var tris = mesh.triangles;
        int tc = tris.Length / 3;
        var l2w = mf.transform.localToWorldMatrix;
        var w = local.Select(v => l2w.MultiplyPoint3x4(v)).ToArray();
        float cosClimb = Mathf.Cos(ClimbAngleDeg * Mathf.Deg2Rad);

        var steep = new bool[tc];
        for (int t = 0; t < tc; t++)
        {
            Vector3 a = w[tris[t * 3]], b = w[tris[t * 3 + 1]], c = w[tris[t * 3 + 2]];
            var n = Vector3.Cross(b - a, c - a);
            float len = n.magnitude;
            if (len > 1e-10f) steep[t] = Mathf.Abs(n.y) / len < cosClimb;
        }

        var weldId = new int[w.Length];
        var weld = new Dictionary<Vector3Int, int>();
        for (int i = 0; i < w.Length; i++)
        {
            var k = Vector3Int.RoundToInt(w[i] / WeldSize);
            if (!weld.TryGetValue(k, out int id)) { id = weld.Count; weld[k] = id; }
            weldId[i] = id;
        }
        var parent = Enumerable.Range(0, tc).ToArray();
        int Find(int x) { while (parent[x] != x) { parent[x] = parent[parent[x]]; x = parent[x]; } return x; }
        var owner = Enumerable.Repeat(-1, weld.Count).ToArray();
        for (int t = 0; t < tc; t++)
        {
            if (!steep[t]) continue;
            for (int k = 0; k < 3; k++)
            {
                int id = weldId[tris[t * 3 + k]];
                if (owner[id] < 0) owner[id] = t;
                else { int ra = Find(t), rb = Find(owner[id]); if (ra != rb) parent[ra] = rb; }
            }
        }
        var minY = new Dictionary<int, float>();
        var maxY = new Dictionary<int, float>();
        for (int t = 0; t < tc; t++)
        {
            if (!steep[t]) continue;
            int r = Find(t);
            for (int k = 0; k < 3; k++)
            {
                float y = w[tris[t * 3 + k]].y;
                minY[r] = minY.TryGetValue(r, out float a) ? Mathf.Min(a, y) : y;
                maxY[r] = maxY.TryGetValue(r, out float b) ? Mathf.Max(b, y) : y;
            }
        }
        var ground = new List<int>();
        var cliff = new List<int>();
        for (int t = 0; t < tc; t++)
        {
            bool climb = steep[t] && maxY[Find(t)] - minY[Find(t)] >= MinCliffHeight;
            var dst = climb ? cliff : ground;
            dst.Add(tris[t * 3]); dst.Add(tris[t * 3 + 1]); dst.Add(tris[t * 3 + 2]);
        }
        return (Build(mf.name + "_GroundCollider", ground, local, twoSided), Build(mf.name + "_CliffCollider", cliff, local, twoSided));
    }

    static Mesh Build(string name, List<int> tris, Vector3[] local, bool twoSided)
    {
        if (tris.Count == 0) return null;
        if (twoSided)
        {
            int n0 = tris.Count;
            for (int i = 0; i < n0; i += 3) { tris.Add(tris[i]); tris.Add(tris[i + 2]); tris.Add(tris[i + 1]); }
        }
        var remap = new Dictionary<int, int>();
        var verts = new List<Vector3>();
        var idx = new int[tris.Count];
        for (int i = 0; i < tris.Count; i++)
        {
            if (!remap.TryGetValue(tris[i], out int n)) { n = verts.Count; remap[tris[i]] = n; verts.Add(local[tris[i]]); }
            idx[i] = n;
        }
        var m = new Mesh { name = name };
        if (verts.Count > 65535) m.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
        m.SetVertices(verts);
        m.SetTriangles(idx, 0);
        m.RecalculateBounds();
        return m;
    }
}
