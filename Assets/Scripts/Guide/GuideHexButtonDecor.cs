using UnityEngine;
using UnityEngine.UI;
using TMPro;

// 把 GuidePokeButton 換成六角形(和 AI 引導對話框同一套配色:半透明深藍綠底 + 白色框線):
// - 底色形狀:GuidePokeButton 的 Sprite 欄位指定 HexFill.png(底色的一般/碰到/按下顏色仍由 GuidePokeButton 切換)
// - 這裡在「按鈕外觀/底圖」底下加一層六角形框線(HexOutline.png),並把文字縮進六角形裡面
// 不改 GuidePokeButton。按鈕的外觀在 GuidePokeButton.Awake 建立,所以這裡等到找得到才加。
[RequireComponent(typeof(GuidePokeButton))]
public class GuideHexButtonDecor : MonoBehaviour
{
    [Tooltip("六角形框線圖(Assets/Scripts/Guide/Textures/HexOutline.png)")]
    public Sprite outlineSprite;
    public Color outlineColor = Color.white;
    [Tooltip("文字框左右各縮進按鈕寬度的幾成(六角形左右是尖角,要縮進來)")]
    [Range(0f, 0.45f)] public float labelInsetX = 0.2f;
    [Tooltip("文字框上下各縮進按鈕高度的幾成")]
    [Range(0f, 0.45f)] public float labelInsetY = 0.25f;
    public Color labelColor = Color.white;
    public bool boldLabel = true;

    const string DecorName = "六角形框線";
    GuidePokeButton button;
    bool done;

    void Awake() { button = GetComponent<GuidePokeButton>(); }

    void LateUpdate()
    {
        if (done) return;
        var face = transform.Find("按鈕外觀/底圖") as RectTransform;
        if (face == null) return;
        done = true;
        if (face.Find(DecorName) != null) return;

        if (outlineSprite != null)
        {
            var go = new GameObject(DecorName, typeof(RectTransform));
            go.layer = face.gameObject.layer;
            var rt = (RectTransform)go.transform;
            rt.SetParent(face, false);
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.offsetMin = rt.offsetMax = Vector2.zero;
            rt.SetAsFirstSibling();   // 在文字底下
            var img = go.AddComponent<Image>();
            img.sprite = outlineSprite;
            img.color = outlineColor;
            img.raycastTarget = false;
        }

        var label = face.GetComponentInChildren<TextMeshProUGUI>(true);
        if (label != null)
        {
            var lrt = label.rectTransform;
            lrt.anchorMin = new Vector2(labelInsetX, labelInsetY);
            lrt.anchorMax = new Vector2(1f - labelInsetX, 1f - labelInsetY);
            lrt.offsetMin = lrt.offsetMax = Vector2.zero;
            label.color = labelColor;
            if (boldLabel) label.fontStyle |= FontStyles.Bold;
        }
        if (button != null) button.labelColor = labelColor;
    }
}
