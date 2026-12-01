using UnityEngine;

// 讓蜥蜴身體跟著玩家:掛在 Player 底下的空物件上。
// 每幀把這個物件放到頭的正下方(地面高度),身體方向慢慢轉向頭的水平朝向。
// 底下的模型要先擺正:頭朝 +Z、腳底在 y=0,原點(= 鏡頭正下方)放在肩膀上方,
// 低頭才看得到前腳和胸口;背部要比鏡頭低,鏡頭才不會在模型裡面。
public class LizardBodyFollow : MonoBehaviour
{
    public Transform head;     // CenterEyeAnchor
    public Transform ground;   // Player(CharacterController 底部大約在這裡)
    public float groundOffset = 0f;

    [Tooltip("頭和身體方向差超過這個角度,身體才開始轉;低頭看自己時身體不會跟著晃")]
    public float yawDeadZone = 60f;
    [Tooltip("身體追上頭方向的速度,越大越快")]
    public float turnSharpness = 6f;

    [Tooltip("執行時縮到 0 的骨頭(例如頭),避免鏡頭在模型裡面擋住視線;編輯器裡不受影響")]
    public Transform[] hideBones;

    float bodyYaw;
    bool initialized;
    Vector3[] savedScales;

    void OnEnable()
    {
        if (hideBones == null) return;
        savedScales = new Vector3[hideBones.Length];
        for (int i = 0; i < hideBones.Length; i++)
        {
            if (hideBones[i] == null) continue;
            savedScales[i] = hideBones[i].localScale;
            hideBones[i].localScale = Vector3.one * 0.001f;
        }
    }

    void OnDisable()
    {
        if (hideBones == null || savedScales == null) return;
        for (int i = 0; i < hideBones.Length && i < savedScales.Length; i++)
            if (hideBones[i] != null) hideBones[i].localScale = savedScales[i];
    }

    void LateUpdate()
    {
        if (head == null || ground == null) return;

        float headYaw = HeadYaw();
        if (!initialized) { bodyYaw = headYaw; initialized = true; }

        float diff = Mathf.DeltaAngle(bodyYaw, headYaw);
        if (Mathf.Abs(diff) > yawDeadZone)
        {
            float target = headYaw - Mathf.Sign(diff) * yawDeadZone;
            bodyYaw = Mathf.LerpAngle(bodyYaw, target, 1f - Mathf.Exp(-turnSharpness * Time.deltaTime));
        }

        Vector3 p = head.position;
        transform.SetPositionAndRotation(
            new Vector3(p.x, ground.position.y + groundOffset, p.z),
            Quaternion.Euler(0f, bodyYaw, 0f));
    }

    // 頭的水平朝向。正低頭(或正抬頭)時 forward 幾乎垂直,改用頭的 up 方向判斷。
    float HeadYaw()
    {
        Vector3 f = Vector3.ProjectOnPlane(head.forward, Vector3.up);
        if (f.sqrMagnitude < 0.04f)
        {
            Vector3 u = Vector3.ProjectOnPlane(head.up, Vector3.up);
            f = head.forward.y < 0f ? u : -u;
        }
        return Mathf.Atan2(f.x, f.z) * Mathf.Rad2Deg;
    }
}
