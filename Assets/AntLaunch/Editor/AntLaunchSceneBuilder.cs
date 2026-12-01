using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

// 選單 Tools/AntLaunch/建立測試場景:用腳本建立不用頭盔的空白測試場景,存成 Assets/AntLaunch/AntLaunchTest.unity。
// 會先詢問是否儲存目前開著且有修改的場景;按取消就不做任何事。
// 不會把場景加進 Build Settings。
public static class AntLaunchSceneBuilder
{
    const string ScenePath = "Assets/AntLaunch/AntLaunchTest.unity";

    [MenuItem("Tools/AntLaunch/建立測試場景")]
    public static void Build()
    {
        if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;

        if (File.Exists(ScenePath) &&
            !EditorUtility.DisplayDialog("AntLaunch", ScenePath + " 已經存在,要覆蓋嗎?", "覆蓋", "取消"))
            return;

        Scene scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);

        // 光源
        var light = new GameObject("Directional Light").AddComponent<Light>();
        light.type = LightType.Directional;
        light.transform.rotation = Quaternion.Euler(50f, -30f, 0f);

        // 地面(Plane 自帶 MeshCollider),100 x 100 公尺
        var ground = GameObject.CreatePrimitive(PrimitiveType.Plane);
        ground.name = "Ground";
        ground.transform.localScale = new Vector3(10f, 1f, 10f);

        // Body(左右轉,scale 0.25 = FullTest 的 OVRCameraRig)→ Head(上下看,Camera)→ Mouth
        var body = new GameObject("Body").transform;
        body.localScale = Vector3.one * 0.25f;

        var head = new GameObject("Head").transform;
        head.SetParent(body, false);
        head.localPosition = new Vector3(0f, 0.6f, 0f);
        var cam = head.gameObject.AddComponent<Camera>();
        cam.nearClipPlane = 0.01f;
        head.gameObject.tag = "MainCamera";
        head.gameObject.AddComponent<AudioListener>();

        var mouth = new GameObject("Mouth").transform;
        mouth.SetParent(head, false);
        mouth.localPosition = new Vector3(0f, -0.08f, 0.08f);

        var look = body.gameObject.AddComponent<SimpleMouseLook>();
        look.body = body;
        look.head = head;

        // 輸入與 HUD
        var systems = new GameObject("Systems");
        var blow = systems.AddComponent<KeyboardBlowSource>();
        var hud = systems.AddComponent<BlowDebugHud>();
        hud.source = blow;

        // 舌頭、螞蟻、靶、發射
        hud.launcher = AntLaunchSceneParts.Add(systems, mouth, head, blow, false);

        Directory.CreateDirectory(Path.GetDirectoryName(ScenePath));
        if (EditorSceneManager.SaveScene(scene, ScenePath))
            Debug.Log("[AntLaunch] 測試場景已建立:" + ScenePath);
        else
            Debug.LogError("[AntLaunch] 存檔失敗:" + ScenePath);
    }
}
