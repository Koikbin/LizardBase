using UnityEngine;

// 舌尖抓住時的進度圈(TonguePull 執行時建立,不用手動掛)。
// 一圈淡淡的底環 + 上面一段填滿的圓弧(從 12 點鐘方向順時針跑),像 Quest 長按 Meta 鍵的圓環。
// 放在世界座標的抓點上、永遠面向鏡頭;用「角度大小」決定半徑 → 看起來大小固定,不管離多遠、玩家縮放多少。
public class TonguePullRing : MonoBehaviour
{
    const int Segments = 64;

    LineRenderer baseLine;
    LineRenderer fillLine;
    Transform cam;

    // 由 TonguePull 設定
    [HideInInspector] public float angularSizeDeg = 3f;
    [HideInInspector] public float widthRatio = 0.18f;
    [HideInInspector] public float towardCamera = 0.01f;   // 往鏡頭方向挪的距離(公尺,真實大小,會乘 sizeScale),避免被地面吃掉
    [HideInInspector] public float sizeScale = 1f;
    [HideInInspector] public Color baseColor = new Color(1f, 1f, 1f, 0.25f);
    [HideInInspector] public Color fillColor = new Color(1f, 1f, 1f, 0.95f);
    [HideInInspector] public Color flashColor = new Color(1f, 1f, 0.6f, 1f);
    [HideInInspector] public float flashSeconds = 0.25f;

    Vector3 anchor;
    float progress;
    float flashStart = -1f;

    public static TonguePullRing Create(Material material)
    {
        var go = new GameObject("TonguePullRing");
        go.layer = 2;   // Ignore Raycast
        var ring = go.AddComponent<TonguePullRing>();
        ring.baseLine = ring.MakeLine("Base", material, 0);
        ring.fillLine = ring.MakeLine("Fill", material, 1);
        go.SetActive(false);
        return ring;
    }

    LineRenderer MakeLine(string name, Material material, int order)
    {
        var go = new GameObject(name);
        go.layer = 2;
        go.transform.SetParent(transform, false);
        var lr = go.AddComponent<LineRenderer>();
        lr.useWorldSpace = false;
        lr.alignment = LineAlignment.TransformZ;   // 線躺在圓環平面上,圓環本身面向鏡頭
        lr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        lr.receiveShadows = false;
        lr.numCapVertices = 2;
        lr.sharedMaterial = material;
        lr.sortingOrder = order;
        return lr;
    }

    public void Show(Vector3 anchorPoint)
    {
        anchor = anchorPoint;
        progress = 0f;
        flashStart = -1f;
        gameObject.SetActive(true);
        Refresh();
    }

    // 0~1;中斷容許期間呼叫端不改 progress → 圓環停住不倒退
    public void SetProgress(float p)
    {
        progress = Mathf.Clamp01(p);
    }

    // 填滿:閃一下再消失
    public void Flash()
    {
        progress = 1f;
        flashStart = Time.time;
    }

    public void Hide()
    {
        flashStart = -1f;
        gameObject.SetActive(false);
    }

    void LateUpdate()
    {
        if (flashStart >= 0f && Time.time - flashStart >= flashSeconds) { Hide(); return; }
        Refresh();
    }

    void Refresh()
    {
        if (cam == null) cam = Camera.main != null ? Camera.main.transform : null;
        if (cam == null) return;

        Vector3 toCam = cam.position - anchor;
        float dist = toCam.magnitude;
        if (dist < 1e-4f) return;
        Vector3 dirToCam = toCam / dist;

        Vector3 pos = anchor + dirToCam * Mathf.Min(towardCamera * sizeScale, dist * 0.5f);
        float viewDist = Vector3.Distance(cam.position, pos);
        // 面向鏡頭:圓環的 +Z 指離鏡頭,上方跟著頭的上方(只轉圓環,不碰視角)
        transform.SetPositionAndRotation(pos, Quaternion.LookRotation(-dirToCam, cam.up));
        float radius = viewDist * Mathf.Tan(angularSizeDeg * 0.5f * Mathf.Deg2Rad);
        float width = radius * widthRatio;

        float flashT = flashStart >= 0f ? Mathf.Clamp01((Time.time - flashStart) / Mathf.Max(0.01f, flashSeconds)) : -1f;
        Color b = baseColor, f = fillColor;
        float w = width;
        if (flashT >= 0f)
        {
            // 前 30% 變亮變粗,之後淡出
            float a = flashT < 0.3f ? 1f : 1f - (flashT - 0.3f) / 0.7f;
            f = flashColor; f.a *= a;
            b.a *= a;
            w = width * (flashT < 0.3f ? Mathf.Lerp(1f, 1.6f, flashT / 0.3f) : 1.6f);
        }

        SetCircle(baseLine, radius, 1f, width * 0.8f, b);
        SetCircle(fillLine, radius, progress, w, f);
    }

    static void SetCircle(LineRenderer lr, float radius, float fraction, float width, Color color)
    {
        if (fraction <= 0.001f) { lr.enabled = false; return; }
        lr.enabled = true;
        bool full = fraction >= 0.999f;
        int count = Mathf.Max(2, Mathf.CeilToInt(Segments * fraction) + 1);
        lr.loop = full;
        if (full) count = Segments;
        lr.positionCount = count;
        for (int i = 0; i < count; i++)
        {
            float t = full ? (float)i / Segments : fraction * i / (count - 1);
            // 從 12 點鐘方向開始順時針(從鏡頭看)。圓環 +Z 指離鏡頭,所以 +X 在鏡頭看來是右邊
            float ang = t * Mathf.PI * 2f;
            lr.SetPosition(i, new Vector3(Mathf.Sin(ang) * radius, Mathf.Cos(ang) * radius, 0f));
        }
        lr.startWidth = lr.endWidth = width;
        lr.startColor = lr.endColor = color;
    }
}
