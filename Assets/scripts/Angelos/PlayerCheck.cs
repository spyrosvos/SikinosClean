using UnityEngine;
using Unity.VRTemplate;

public class PlayerCheck : MonoBehaviour
{
    public VideoTimeScrubControl videoTimeScrubControl;
    public GameObject VideoObject;
    public bool PlayerInRange;
    public bool VideoKeepsPlaying;
    // Start is called once before the first execution of Update after the MonoBehaviour is created
    void Start()
    {
        PlayerInRange = false;
    }

    // Update is called once per frame
    void Update()
    {
        
    }
    void OnTriggerEnter(Collider other)
    {
        if (other.CompareTag("Player"))
        {
            PlayerInRange = true;
            VideoObject.SetActive(PlayerInRange); //dumb way to do it but I like it
        }
    }
    void OnTriggerExit(Collider other)
    {
        if (other.CompareTag("Player") && !VideoKeepsPlaying)
        {
            PlayerInRange = false;
            VideoObject.SetActive(PlayerInRange); //dumb way to do it but I like it
        }
    }

    public void ActivateVideo()
    {
        VideoObject.SetActive(true);
    }
    public void DeactivateVideo()
    {
        VideoObject.SetActive(false);
    }
}
