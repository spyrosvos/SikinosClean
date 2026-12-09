using UnityEngine;

public sealed class Billboard : MonoBehaviour {
    [SerializeField] private Camera targetCamera;

    private void LateUpdate() {
        if (targetCamera == null) {
            targetCamera = Camera.main;
            if (targetCamera == null)
                return;
        }

        // A Unity Quad's visible face points along its local negative Z axis.
        Vector3 awayFromCamera = transform.position - targetCamera.transform.position;
        awayFromCamera.y = 0f;

        if (awayFromCamera.sqrMagnitude < 0.000001f)
            return;

        transform.rotation = Quaternion.LookRotation(awayFromCamera, Vector3.up);
    }
}