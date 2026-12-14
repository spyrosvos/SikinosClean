using UnityEngine;

public class HoldInteractable : MonoBehaviour
{
    public bool isBeingHeld = false;
    public PlayerCheck playerCheck;
    float holdTime = 0f;
    [SerializeField] [Range(0f, 10f)] public float requiredHoldTime = 3f; // Time in seconds required to trigger the action
    // Start is called once before the first execution of Update after the MonoBehaviour is created
    void Start()
    {
        
    }
    public void IsHeld(bool held)
    {
        isBeingHeld = held;
        if (!isBeingHeld)
        {
            holdTime = 0f; // Reset hold time when released
        }
    }

    // Update is called once per frame
    void Update()
    {
        if (playerCheck.MultipleVisitsAllowed || !playerCheck.Visited)
        {
            if (isBeingHeld)
            {
                holdTime += Time.deltaTime;
                if (holdTime >= 3f)
                {
                    Debug.Log("Object has been held for 3 seconds.");
                    playerCheck.SetPlayerGazing(true); // Set PlayerGazing to true in PlayerCheck
                    holdTime = 0f;
                }
            }
        }
    }
}
