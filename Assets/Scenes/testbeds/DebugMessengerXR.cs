using UnityEngine;
using TMPro;

public class DebugMessengerXR : MonoBehaviour {
    public TMP_Text DebugText;
    public static DebugMessengerXR instance;
    public float TimeToShow = 2;
    // Start is called once before the first execution of Update after the MonoBehaviour is created
    void Awake() {
        instance = this;
    }

    public void ShowMessage(string msg) {
        CancelInvoke();
        DebugText.text = msg;
        Invoke(nameof(Hide), TimeToShow);
    }

    private void Hide() {
        DebugText.text = "";
    }
}
