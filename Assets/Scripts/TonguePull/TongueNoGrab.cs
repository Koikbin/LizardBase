using UnityEngine;

// 標記:舌頭不能黏住這個物件(含子物件的碰撞體),就算它在 TongueGrabZone(例如「地洞可抓範圍」)裡面也一樣。
// 2026-12-22:地洞的發光水晶礦石有些會被黏住拉過去 → 地洞裡全部礦石掛這個。可以吃的礦石(TongueFood)照樣吃得到。
public class TongueNoGrab : MonoBehaviour
{
}
