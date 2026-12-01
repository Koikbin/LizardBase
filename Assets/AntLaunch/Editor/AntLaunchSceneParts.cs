using System.IO;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

// 兩個測試場景(Editor 版、頭盔版)共用:在 Mouth 底下放舌頭與舌尖、三個靶、AntSwarm、AntLauncher。
// 只讀取現有資產(AntRoot.prefab 用來量大小、TongueColor.mat),不修改它們。
// 會在 Assets/AntLaunch/ 建立螞蟻用的材質 AntSwarmMaterial.mat(已經有就沿用)。
public static class AntLaunchSceneParts
{
    const string AntPrefabPath = "Assets/Prefab/AntRoot.prefab";
    const string TongueMaterialPath = "Assets/TongueColor.mat";
    const string AntMaterialPath = "Assets/AntLaunch/AntSwarmMaterial.mat";
    // FullTest 場景裡螞蟻實例的縮放
    const float AntWorldScale = 0.0020268606f;
    const float FallbackAntLength = 0.03f;
    const float DefaultAntLength = 0.05f;

    public static AntLauncher Add(GameObject systems, Transform mouth, Transform head, BlowSource blow, bool headset)
    {
        // 舌頭:和 FullTest 一樣是 0.03 x 0.03 的單位立方體,朝 +Z 伸出;長度由 AntLauncher 設定
        var tongue = GameObject.CreatePrimitive(PrimitiveType.Cube);
        tongue.name = "Tongue";
        Object.DestroyImmediate(tongue.GetComponent<Collider>());   // 不要讓螞蟻的 Linecast 撞到舌頭
        tongue.transform.SetParent(mouth, false);
        tongue.transform.localScale = new Vector3(0.03f, 0.03f, 0.001f);
        var tongueMat = AssetDatabase.LoadAssetAtPath<Material>(TongueMaterialPath);
        if (tongueMat != null) tongue.GetComponent<Renderer>().sharedMaterial = tongueMat;
        else Debug.LogWarning("[AntLaunch] 找不到 " + TongueMaterialPath + ",舌頭用預設材質");

        var tip = new GameObject("Tip").transform;
        tip.SetParent(mouth, false);

        // 三個靶:近、中、遠
        var row = new GameObject("Targets").AddComponent<AntTargetRow>();
        string[] names = { "Target_Near", "Target_Mid", "Target_Far" };
        Color[] colors = { new Color(0.3f, 0.9f, 0.3f), new Color(1f, 0.85f, 0.2f), new Color(1f, 0.3f, 0.3f) };
        row.targets = new AntTarget[names.Length];
        for (int i = 0; i < names.Length; i++)
        {
            var go = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            go.name = names[i];
            Object.DestroyImmediate(go.GetComponent<Collider>());   // 圓柱預設是 CapsuleCollider,和扁圓靶形狀差很多
            go.AddComponent<MeshCollider>();                       // 用圓柱網格本身
            go.transform.SetParent(row.transform, false);
            var target = go.AddComponent<AntTarget>();
            target.color = colors[i];
            row.targets[i] = target;
        }
        row.viewer = head;
        row.rearrangeWithKeyT = true;
        row.rearrangeWithRightB = headset;
        row.Arrange(Vector3.zero, Vector3.forward);   // 編輯時先排好,Play 時 Start 會再排一次

        var swarm = systems.AddComponent<AntSwarm>();
        // 依 FullTest 縮放量到的 AntRoot 長度約 0.169,頭盔實測太大(2026-11-30),改用固定 0.05,大小在頭盔上用右搖桿調
        float measured = MeasureAntLength();
        swarm.antLength = DefaultAntLength;
        Debug.Log($"[AntLaunch] 螞蟻長度設為 {DefaultAntLength}(AntRoot 量到 {measured:F3})");
        swarm.material = GetOrCreateAntMaterial();

        var launcher = systems.AddComponent<AntLauncher>();
        launcher.source = blow;
        launcher.swarm = swarm;
        launcher.aimHead = head;
        launcher.tongue = tongue.transform;
        launcher.tip = tip;
        return launcher;
    }

    // 量 AntRoot 在 FullTest 縮放下的大小(取最長的一邊當螞蟻長度),量完就刪掉
    static float MeasureAntLength()
    {
        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(AntPrefabPath);
        if (prefab == null)
        {
            Debug.LogWarning($"[AntLaunch] 找不到 {AntPrefabPath},螞蟻長度用 {FallbackAntLength}");
            return FallbackAntLength;
        }
        var ant = Object.Instantiate(prefab);
        try
        {
            ant.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
            ant.transform.localScale = Vector3.one * AntWorldScale;
            var renderers = ant.GetComponentsInChildren<Renderer>(true);
            if (renderers.Length == 0) return FallbackAntLength;
            Bounds b = renderers[0].bounds;
            foreach (var r in renderers) b.Encapsulate(r.bounds);
            float len = Mathf.Max(b.size.x, b.size.y, b.size.z);
            Debug.Log($"[AntLaunch] AntRoot 在 FullTest 縮放下的大小:{b.size.x:F3} x {b.size.y:F3} x {b.size.z:F3},極簡螞蟻長度用 {len:F3}");
            return len > 0f ? len : FallbackAntLength;
        }
        finally
        {
            Object.DestroyImmediate(ant);
        }
    }

    // 螞蟻材質:用目前渲染管線的預設 Shader(URP Lit),深褐色,打開 GPU Instancing
    static Material GetOrCreateAntMaterial()
    {
        var mat = AssetDatabase.LoadAssetAtPath<Material>(AntMaterialPath);
        if (mat != null) return mat;

        Shader shader = null;
        var pipeline = GraphicsSettings.defaultRenderPipeline;
        if (pipeline != null && pipeline.defaultMaterial != null) shader = pipeline.defaultMaterial.shader;
        if (shader == null) shader = Shader.Find("Universal Render Pipeline/Lit");
        if (shader == null) shader = Shader.Find("Standard");

        mat = new Material(shader) { name = "AntSwarmMaterial", enableInstancing = true };
        var color = new Color(0.12f, 0.07f, 0.04f);
        if (mat.HasProperty("_BaseColor")) mat.SetColor("_BaseColor", color);
        if (mat.HasProperty("_Color")) mat.SetColor("_Color", color);
        Directory.CreateDirectory(Path.GetDirectoryName(AntMaterialPath));
        AssetDatabase.CreateAsset(mat, AntMaterialPath);
        Debug.Log("[AntLaunch] 已建立螞蟻材質:" + AntMaterialPath);
        return mat;
    }
}
