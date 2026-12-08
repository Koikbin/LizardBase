using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

// 把 GuidePokeButton 的外觀換成和 AI 引導對話框(Assets/HUDPanel/Canvas.prefab)同一套:
//   半透明深藍綠底 + hud_frame 框線 + 上下 hud_lightbar 光條 + hud_brackets 角框 + 白色粗體字。
// 不改 GuidePokeButton / GamePauseMenu 程式和 prefab:執行時找到按鈕已建好的「按鈕外觀/底圖」,在底下加圖層。
// - Buttons:直接指定的按鈕(例如 ContinueButton)。
// - Pause Menu:暫停選單的按鈕是執行時才建的,這裡每幀檢查它底下還沒換外觀的按鈕。
// 底色的一般/碰到/按下三種顏色仍由 GuidePokeButton 切換,這裡只改它們的值。
public class GuideHudButtonSkin : MonoBehaviour
{
    [Header("要換外觀的按鈕")]
    public List<GuidePokeButton> buttons = new List<GuidePokeButton>();
    [Tooltip("暫停選單:它的按鈕(執行時建立)都換外觀")]
    public GamePauseMenu pauseMenu;
    [Tooltip("暫停選單按鈕的事件名稱開頭")]
    public string pauseEventPrefix = "pause_";

    [Header("圖(和對話框同一套)")]
    public Sprite frameSprite;
    public Sprite lightBarSprite;
    public Sprite bracketsSprite;
    public Sprite bracketsRoundSprite;

    [Header("顏色")]
    [Tooltip("一般底色(對話框是 0, 0.18, 0.27, 0.23;按鈕稍微不透明一點比較好讀)")]
    public Color normalColor = new Color(0f, 0.18f, 0.27f, 0.55f);
    public Color hoverColor = new Color(0f, 0.42f, 0.6f, 0.75f);
    public Color pressedColor = new Color(0.1f, 0.75f, 0.9f, 0.9f);
    public Color decorColor = Color.white;
    public Color labelColor = Color.white;
    public bool boldLabel = true;

    [Header("比例(相對按鈕高度)")]
    [Tooltip("框線九宮格邊寬 / 按鈕高度")]
    [Range(0.02f, 0.5f)] public float frameBorder = 0.16f;
    [Tooltip("角框九宮格邊寬 / 按鈕高度")]
    [Range(0.02f, 0.5f)] public float bracketBorder = 0.3f;
    [Tooltip("光條寬度 / 按鈕寬度")]
    [Range(0.1f, 1f)] public float lightBarWidth = 0.4f;
    [Tooltip("光條高度 / 按鈕高度")]
    [Range(0.02f, 0.5f)] public float lightBarHeight = 0.14f;

    const string SkinName = "HUD 外觀";
    readonly HashSet<GuidePokeButton> skinned = new HashSet<GuidePokeButton>();
    readonly List<GuidePokeButton> scratch = new List<GuidePokeButton>();

    void Start()
    {
        // 暫停選單「重新開始」確認後會把顏色改回 buttonColor,先改成這裡的底色
        if (pauseMenu != null) pauseMenu.buttonColor = normalColor;
    }

    void LateUpdate()
    {
        foreach (var b in buttons) TrySkin(b);
        // 暫停選單的按鈕建在 TrackingSpace/暫停選單 底下(不在 GamePauseMenu 物件底下),第一次打開選單時才建立。
        // 暫停中(遊戲本來就停著)每幀找事件名稱是 pause_ 開頭、還沒換外觀的按鈕
        if (pauseMenu != null && GamePauseMenu.IsPaused)
        {
            scratch.Clear();
            scratch.AddRange(FindObjectsByType<GuidePokeButton>(FindObjectsSortMode.None));
            foreach (var b in scratch)
                if (b.eventName != null && b.eventName.StartsWith(pauseEventPrefix)) TrySkin(b);
        }
    }

    void TrySkin(GuidePokeButton b)
    {
        if (b == null || skinned.Contains(b)) return;
        // 外觀在 GuidePokeButton.Awake 建立(暫停選單的按鈕第一次啟用時才 Awake)
        var face = b.transform.Find("按鈕外觀/底圖") as RectTransform;
        if (face == null) return;
        skinned.Add(b);
        if (face.Find(SkinName) != null) return;

        b.normalColor = normalColor;
        b.hoverColor = hoverColor;
        b.pressedColor = pressedColor;
        b.labelColor = labelColor;
        var faceImage = face.GetComponent<Image>();
        if (faceImage != null) faceImage.color = normalColor;

        Vector2 size = ((RectTransform)face.parent).sizeDelta;   // 畫布單位(1 = 1 公釐)
        float h = Mathf.Max(1f, size.y);

        var skin = new GameObject(SkinName, typeof(RectTransform));
        skin.layer = face.gameObject.layer;
        var skinRt = (RectTransform)skin.transform;
        skinRt.SetParent(face, false);
        Stretch(skinRt);
        skinRt.SetAsFirstSibling();   // 在文字底下

        if (frameSprite != null) Sliced(skinRt, "Frame", frameSprite, h * frameBorder);
        if (bracketsSprite != null) Sliced(skinRt, "Brackets", bracketsSprite, h * bracketBorder);
        if (bracketsRoundSprite != null) Sliced(skinRt, "BracketsRound", bracketsRoundSprite, h * bracketBorder);
        if (lightBarSprite != null)
        {
            Vector2 barSize = new Vector2(size.x * lightBarWidth, h * lightBarHeight);
            Bar(skinRt, "LightBarTop", barSize, new Vector2(0.5f, 1f));
            Bar(skinRt, "LightBarBottom", barSize, new Vector2(0.5f, 0f));
        }

        var label = face.GetComponentInChildren<TextMeshProUGUI>(true);
        if (label != null)
        {
            label.color = labelColor;
            if (boldLabel) label.fontStyle |= FontStyles.Bold;
        }
    }

    static void Stretch(RectTransform rt)
    {
        rt.anchorMin = Vector2.zero;
        rt.anchorMax = Vector2.one;
        rt.offsetMin = rt.offsetMax = Vector2.zero;
        rt.localScale = Vector3.one;
    }

    Image NewImage(RectTransform parent, string name, Sprite sprite)
    {
        var go = new GameObject(name, typeof(RectTransform));
        go.layer = parent.gameObject.layer;
        go.transform.SetParent(parent, false);
        var img = go.AddComponent<Image>();
        img.sprite = sprite;
        img.color = decorColor;
        img.raycastTarget = false;
        return img;
    }

    // 九宮格:讓圖的邊寬(像素)在畫布上剛好是 borderUnits
    void Sliced(RectTransform parent, string name, Sprite sprite, float borderUnits)
    {
        var img = NewImage(parent, name, sprite);
        Stretch(img.rectTransform);
        img.type = Image.Type.Sliced;
        float borderPx = Mathf.Max(sprite.border.x, sprite.border.y, sprite.border.z, sprite.border.w, 1f);
        var canvas = parent.GetComponentInParent<Canvas>();
        float refPpu = canvas != null ? canvas.referencePixelsPerUnit : 100f;
        img.pixelsPerUnitMultiplier = borderPx * refPpu / (sprite.pixelsPerUnit * Mathf.Max(0.01f, borderUnits));
    }

    void Bar(RectTransform parent, string name, Vector2 barSize, Vector2 anchor)
    {
        var img = NewImage(parent, name, lightBarSprite);
        var rt = img.rectTransform;
        rt.anchorMin = rt.anchorMax = anchor;
        rt.pivot = new Vector2(0.5f, 0.5f);
        rt.sizeDelta = barSize;
        rt.anchoredPosition = Vector2.zero;   // 光條中心壓在上/下邊線上,和對話框一樣
        img.type = Image.Type.Sliced;
        float borderPx = Mathf.Max(lightBarSprite.border.x, lightBarSprite.border.z, 1f);
        var canvas = parent.GetComponentInParent<Canvas>();
        float refPpu = canvas != null ? canvas.referencePixelsPerUnit : 100f;
        // 光條左右兩端的漸層寬 = 光條高度
        img.pixelsPerUnitMultiplier = borderPx * refPpu / (lightBarSprite.pixelsPerUnit * Mathf.Max(0.01f, barSize.y));
    }
}
