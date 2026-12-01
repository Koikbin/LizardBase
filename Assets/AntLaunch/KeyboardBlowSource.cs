using UnityEngine;
using UnityEngine.InputSystem;

// 沒有頭盔時用鍵盤/滑鼠代替「吹」:滑鼠左鍵或 Space 任一個按住都算吹。
// 力道:滑鼠滾輪每個刻度加或減 0.1(只看正負號,不看數值大小),範圍 0.1~1。
public class KeyboardBlowSource : BlowSource
{
    [Tooltip("按住滑鼠左鍵 = 吹")]
    public bool useMouseLeft = true;
    [Tooltip("按住 Space = 吹")]
    public bool useSpace = true;

    [Tooltip("按住時回報的力道。滑鼠滾輪每格加減 0.1")]
    [Range(0.1f, 1f)]
    public float setPower = 0.5f;

    const float PowerStep = 0.1f;
    const float PowerMin = 0.1f;
    const float PowerMax = 1f;

    protected override void Update()
    {
        UpdateScroll();
        base.Update();
    }

    void UpdateScroll()
    {
        var mouse = Mouse.current;
        if (mouse == null) return;
        float y = mouse.scroll.ReadValue().y;
        if (y == 0f) return;
        float next = setPower + (y > 0f ? PowerStep : -PowerStep);
        // 四捨五入到 0.1,避免浮點數累加誤差(0.30000001 之類)
        setPower = Mathf.Clamp(Mathf.Round(next * 10f) / 10f, PowerMin, PowerMax);
    }

    protected override bool ReadRaw()
    {
        bool held = false;
        var mouse = Mouse.current;
        if (useMouseLeft && mouse != null && mouse.leftButton.isPressed) held = true;
        var kb = Keyboard.current;
        if (useSpace && kb != null && kb.spaceKey.isPressed) held = true;
        return held;
    }

    protected override float ReadPower01() => setPower;

    void OnValidate()
    {
        setPower = Mathf.Clamp(setPower, PowerMin, PowerMax);
        dropoutTolerance = Mathf.Max(0f, dropoutTolerance);
    }
}
