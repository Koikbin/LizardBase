using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.InputSystem;

public class SceneSwitcher : MonoBehaviour
{
    void Update()
    {
        if (Keyboard.current.digit1Key.wasPressedThisFrame)
        {
            SceneManager.LoadScene("實驗室");
        }

        if (Keyboard.current.digit2Key.wasPressedThisFrame)
        {
            SceneManager.LoadScene("場景1.0");
        }
    }
}