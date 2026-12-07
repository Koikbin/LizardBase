using UnityEngine;

// 吃 / 噴 切換,和扳機開關(場景 1 用;AntLaunch 測試場景沒有這個元件,行為不變)。
//   按住右手 A = 噴模式:吹(或扳機,若扳機開著)= 噴螞蟻,舌頭交給 AntLauncher(TongueTrigger 不吃東西)。
//   放開右手 A = 吃模式:和原本一樣,吹 = 舌頭伸出去吃。噴到一半放開 A → 馬上停噴,舌頭交還 TongueTrigger。
//   左手 X(沒按住左手食指扳機時)= 切換扳機開/關:開 = 吹龍或右扳機都可以(吃、噴都算),關 = 只認吹龍。
//     左手食指扳機 + X 是 BlowMicDetector 的偵錯鍵,所以按著時不切換。
//   視野右下角顯示目前模式(EAT / SHOOT)和扳機開關(TRIG ON / OFF)。
// 使用端:MicBlowSource.mode、AntLauncher.mode 指向這個元件。
[DefaultExecutionOrder(-50)]   // 比讀它的 MicBlowSource / AntLauncher 先更新
public class AntShootMode : MonoBehaviour
{
    [Header("參考")]
    [Tooltip("吃東西的舌頭。左手 X 會切換它的 Trigger Also Works")]
    public TongueTrigger tongue;
    [Tooltip("噴螞蟻的吹氣來源。左手 X 會切換它的 Trigger Also Works")]
    public MicBlowSource shootSource;

    [Header("按鍵")]
    [Tooltip("按住 = 噴模式")]
    public OVRInput.Button shootButton = OVRInput.Button.One;          // A
    public OVRInput.Controller shootController = OVRInput.Controller.RTouch;
    [Tooltip("按一下 = 切換扳機開/關")]
    public OVRInput.Button triggerToggleButton = OVRInput.Button.One;  // X
    public OVRInput.Controller triggerToggleController = OVRInput.Controller.LTouch;
    [Tooltip("開始時扳機是否可用(和原本一樣 = 開)")]
    public bool triggerEnabledAtStart = true;

    [Header("編輯器測試")]
    [Tooltip("勾選 = 當作一直按著噴模式鍵(沒有頭盔時測試用)")]
    public bool editorHoldShoot = false;

    [Header("畫面提示")]
    public bool showLabel = true;
    [Tooltip("提示在頭部座標的位置(公尺,真實大小):x 左右、y 上下、z 前方距離。吹龍開關提示在左下角,這個在右下角")]
    public Vector3 labelOffset = new Vector3(0.17f, -0.14f, 0.6f);
    public float labelFontSize = 0.2f;
    public Color eatColor = new Color(0.4f, 1f, 0.5f);
    public Color shootColor = new Color(1f, 0.8f, 0.3f);

    public bool ShootMode { get; private set; }
    public bool TriggerEnabled { get; private set; }

    TMPro.TextMeshPro label;
    string shownText;

    void Start()
    {
        SetTriggerEnabled(triggerEnabledAtStart);
    }

    void Update()
    {
        bool hasRig = OVRManager.instance != null;
        ShootMode = editorHoldShoot || (hasRig && OVRInput.Get(shootButton, shootController));

        if (hasRig && !BlowMicDetector.ModifierHeld && OVRInput.GetDown(triggerToggleButton, triggerToggleController))
        {
            SetTriggerEnabled(!TriggerEnabled);
            Debug.Log("[AntShootMode] 扳機 " + (TriggerEnabled ? "開(吹龍或扳機)" : "關(只認吹龍)"));
            OVRInput.SetControllerVibration(1f, TriggerEnabled ? 0.8f : 0.3f, triggerToggleController);
            buzzUntil = Time.unscaledTime + 0.12f;
        }
        if (buzzUntil > 0f && Time.unscaledTime >= buzzUntil)
        {
            buzzUntil = -1f;
            OVRInput.SetControllerVibration(0f, 0f, triggerToggleController);
        }

        UpdateLabel();
    }

    float buzzUntil = -1f;

    public void SetTriggerEnabled(bool on)
    {
        TriggerEnabled = on;
        if (tongue != null) tongue.triggerAlsoWorks = on;
        if (shootSource != null) shootSource.triggerAlsoWorks = on;
    }

    void UpdateLabel()
    {
        if (!showLabel)
        {
            if (label != null) label.gameObject.SetActive(false);
            return;
        }
        if (label == null)
        {
            Transform head = tongue != null && tongue.transform.parent != null ? tongue.transform.parent
                           : (Camera.main != null ? Camera.main.transform : null);
            if (head == null) return;
            var go = new GameObject("ShootModeLabel");
            go.transform.SetParent(head, false);
            label = go.AddComponent<TMPro.TextMeshPro>();
            label.alignment = TMPro.TextAlignmentOptions.Center;
            label.textWrappingMode = TMPro.TextWrappingModes.NoWrap;
            label.rectTransform.sizeDelta = new Vector2(0.3f, 0.06f);
            // 永遠畫在最前面,不會被地面擋住(和 TongueTrigger 的 BLOW ON/OFF 一樣)
            Material m = label.fontMaterial;
            m.SetFloat(TMPro.ShaderUtilities.ShaderTag_ZTestMode, (float)UnityEngine.Rendering.CompareFunction.Always);
            m.renderQueue = 4000;
        }
        label.gameObject.SetActive(true);
        label.transform.localPosition = labelOffset;
        label.transform.localRotation = Quaternion.identity;
        label.fontSize = labelFontSize;

        string text = (ShootMode ? "SHOOT" : "EAT") + "  " + (TriggerEnabled ? "TRIG ON" : "TRIG OFF");
        if (text == shownText) return;
        shownText = text;
        label.text = text;
        label.color = ShootMode ? shootColor : eatColor;
    }

    void OnDestroy()
    {
        if (label != null) Destroy(label.gameObject);
    }
}
