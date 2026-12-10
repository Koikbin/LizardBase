using UnityEngine;

// 第一人稱手的位置校正:手把的原點不是手掌的位置,要把手模型挪到「真的握著握把」的地方。
// 按左手 ☰(Start)進入/離開校正模式。校正時只調左手,右手自動左右鏡像:
//   左搖桿            → 上下、左右移動
//   按住左扳機 + 搖桿 → 前後移動(上下推)、歪手(左右推)
//   按住左握把 + 搖桿 → 手指上下翹(上下推)、手指左右轉(左右推)
// 離開時存到 PlayerPrefs,並在 Console 印出數值(可以寫回場景)。
public class HandCalibration : MonoBehaviour
{
    public Transform leftHand;    // FP_Hand_L(LeftHandAnchor 底下)
    public Transform rightHand;   // FP_Hand_R
    public float moveSpeed = 0.03f;   // 公尺/秒(手把座標)
    public float turnSpeed = 45f;     // 度/秒
    public bool loadSaved = true;
    [Tooltip("校正時暫停這些元件(例如右搖桿轉向),避免搖桿同時做兩件事")]
    public Behaviour[] disableWhileCalibrating;
    [Tooltip("打勾 = 用手(手部追蹤)時不理會 ≡。手部追蹤下左手系統手勢也會回報成 ≡,是暫停選單在用;這個校正只給手把用")]
    public bool ignoreWhenUsingHands = true;

    const string Key = "HandCalib_";
    bool calibrating;

    void Start()
    {
        if (loadSaved && PlayerPrefs.HasKey(Key + "px")) Load();
        Mirror();
    }

    void Update()
    {
        bool usingHands = ignoreWhenUsingHands
            && (OVRInput.GetActiveController() & (OVRInput.Controller.LTouch | OVRInput.Controller.RTouch)) == 0;
        if (OVRInput.GetDown(OVRInput.Button.Start) && (!usingHands || calibrating))
        {
            calibrating = !calibrating;
            foreach (var b in disableWhileCalibrating) if (b != null) b.enabled = !calibrating;
            OVRInput.SetControllerVibration(0.5f, 0.5f, OVRInput.Controller.LTouch);
            Invoke(nameof(StopVibration), 0.1f);
            if (!calibrating) { Save(); Debug.Log("[HandCalib] 存檔 " + Describe()); }
            else Debug.Log("[HandCalib] 進入校正模式 " + Describe());
        }
        if (!calibrating || leftHand == null) return;

        Vector2 s = OVRInput.Get(OVRInput.Axis2D.PrimaryThumbstick, OVRInput.Controller.LTouch);
        bool trigger = OVRInput.Get(OVRInput.Axis1D.PrimaryIndexTrigger, OVRInput.Controller.LTouch) > 0.5f;
        bool grip = OVRInput.Get(OVRInput.Axis1D.PrimaryHandTrigger, OVRInput.Controller.LTouch) > 0.5f;
        float dt = Time.deltaTime;
        Vector3 p = leftHand.localPosition;
        Vector3 e = Vector3.zero;   // 這一幀要轉的角度(手把座標)
        if (grip)
        {
            e.x = -s.y * turnSpeed * dt;   // 手指上下翹
            e.y = s.x * turnSpeed * dt;    // 手指左右轉
        }
        else if (trigger)
        {
            p.z += s.y * moveSpeed * dt;   // 前後
            e.z = -s.x * turnSpeed * dt;   // 歪手
        }
        else
        {
            p.x += s.x * moveSpeed * dt;   // 左右
            p.y += s.y * moveSpeed * dt;   // 上下
        }
        leftHand.localPosition = p;
        leftHand.localRotation = Quaternion.Euler(e) * leftHand.localRotation;
        Mirror();
    }

    void StopVibration() => OVRInput.SetControllerVibration(0f, 0f, OVRInput.Controller.LTouch);

    // 右手 = 左手左右鏡像:位置 x 反號,旋轉的 y、z 分量反號
    void Mirror()
    {
        if (leftHand == null || rightHand == null) return;
        Vector3 p = leftHand.localPosition;
        rightHand.localPosition = new Vector3(-p.x, p.y, p.z);
        Quaternion q = leftHand.localRotation;
        rightHand.localRotation = new Quaternion(q.x, -q.y, -q.z, q.w);
    }

    void Save()
    {
        Vector3 p = leftHand.localPosition; Quaternion q = leftHand.localRotation;
        PlayerPrefs.SetFloat(Key + "px", p.x); PlayerPrefs.SetFloat(Key + "py", p.y); PlayerPrefs.SetFloat(Key + "pz", p.z);
        PlayerPrefs.SetFloat(Key + "qx", q.x); PlayerPrefs.SetFloat(Key + "qy", q.y); PlayerPrefs.SetFloat(Key + "qz", q.z); PlayerPrefs.SetFloat(Key + "qw", q.w);
        PlayerPrefs.Save();
    }

    void Load()
    {
        leftHand.localPosition = new Vector3(PlayerPrefs.GetFloat(Key + "px"), PlayerPrefs.GetFloat(Key + "py"), PlayerPrefs.GetFloat(Key + "pz"));
        leftHand.localRotation = new Quaternion(PlayerPrefs.GetFloat(Key + "qx"), PlayerPrefs.GetFloat(Key + "qy"), PlayerPrefs.GetFloat(Key + "qz"), PlayerPrefs.GetFloat(Key + "qw"));
    }

    string Describe()
    {
        return "左手 localPosition=" + leftHand.localPosition.ToString("F4")
             + " localEuler=" + leftHand.localEulerAngles.ToString("F1")
             + " localRotation=" + leftHand.localRotation.ToString("F4");
    }
}
