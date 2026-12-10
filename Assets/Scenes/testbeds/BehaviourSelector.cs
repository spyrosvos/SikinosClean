using UnityEngine;
using UnityEngine.XR;

public class BehaviourSelector : MonoBehaviour {

    public Behaviour[] behaviours;

    private bool wasXHeld;

    // Start is called once before the first execution of Update after the MonoBehaviour is created
    void Start() {
        DebugMessengerXR.instance.ShowMessage("hello world!");
    }

    // Update is called once per frame
    void Update() {
        var leftController = InputDevices.GetDeviceAtXRNode(XRNode.LeftHand);

        bool isXHeld = leftController.TryGetFeatureValue(
            CommonUsages.primaryButton, out bool pressed) && pressed;

        if (isXHeld && !wasXHeld) {
            DebugMessengerXR.instance.ShowMessage("X pressed");
            GameObject.Find("feet").GetComponent<AudioSource>().Play();
            if (behaviours == null || behaviours.Length == 0) { wasXHeld = true; return; }
            int i;
            for(i=0;i<behaviours.Length;i++) {
                if (behaviours[i].enabled) {
                    behaviours[i].enabled = false;
                    DebugMessengerXR.instance.ShowMessage(behaviours[i].GetType().Name + " disabled!");
                    break;
                }
            }
            int nextB = i + 1;
            if (nextB > (behaviours.Length - 1)) nextB = 0;
            behaviours[nextB].enabled = true;
            Debug.Log(behaviours[nextB].GetType().Name + " enabled!");
        }

        wasXHeld = isXHeld;
    }
}
