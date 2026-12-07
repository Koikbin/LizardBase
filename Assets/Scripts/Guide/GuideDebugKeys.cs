using System;
using System.Collections.Generic;
using UnityEngine;
#if UNITY_EDITOR
using UnityEngine.InputSystem;
#endif

// 測試用:在 Editor 裡按數字鍵發出對應的引導事件。打包到頭盔時整段程式不會被編進去(元件仍在、但什麼都不做)。
// 不用 WASD(會和 Meta XR Simulator 衝突)。對應表可以在 Inspector 改。
public class GuideDebugKeys : MonoBehaviour
{
    public enum DigitKey { Key0, Key1, Key2, Key3, Key4, Key5, Key6, Key7, Key8, Key9 }

    [Serializable]
    public class Binding
    {
        public DigitKey key;
        public string eventName;
        public Binding(DigitKey k, string e) { key = k; eventName = e; }
    }

    [Tooltip("數字鍵 → 事件名稱(主鍵盤和數字鍵盤都可以)")]
    public List<Binding> bindings = new List<Binding>
    {
        new Binding(DigitKey.Key0, GuideEvents.Continue),
        new Binding(DigitKey.Key1, "ate_ant"),
        new Binding(DigitKey.Key2, "tongue_pulled"),
        new Binding(DigitKey.Key3, "calib_closed_done"),
        new Binding(DigitKey.Key4, "calib_open_done"),
        new Binding(DigitKey.Key5, "calib_moving"),
        new Binding(DigitKey.Key6, "elbow_not_open"),
        new Binding(DigitKey.Key7, "ant_launched"),
        new Binding(DigitKey.Key8, "ground_calibrated"),
    };

#if UNITY_EDITOR
    // Input System 的 Key 列舉是 Digit1..Digit9 再接 Digit0,不能直接用 Digit0 + i
    static readonly Key[] Digits = { Key.Digit0, Key.Digit1, Key.Digit2, Key.Digit3, Key.Digit4, Key.Digit5, Key.Digit6, Key.Digit7, Key.Digit8, Key.Digit9 };
    static readonly Key[] Numpads = { Key.Numpad0, Key.Numpad1, Key.Numpad2, Key.Numpad3, Key.Numpad4, Key.Numpad5, Key.Numpad6, Key.Numpad7, Key.Numpad8, Key.Numpad9 };

    void Update()
    {
        var kb = Keyboard.current;
        if (kb == null || bindings == null) return;
        foreach (var b in bindings)
        {
            if (b == null || string.IsNullOrWhiteSpace(b.eventName)) continue;
            int i = (int)b.key;
            if (kb[Digits[i]].wasPressedThisFrame || kb[Numpads[i]].wasPressedThisFrame)
            {
                Debug.Log($"[Guide] 鍵盤 {i} → 事件 {b.eventName}");
                GuideEvents.Raise(b.eventName);
            }
        }
    }
#endif
}
