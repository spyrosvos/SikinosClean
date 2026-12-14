using UnityEngine;
using Unity.VRTemplate;

public class PlayerCheck : MonoBehaviour
{
    [Tooltip("Technically unnecessary.")]
    [SerializeField] public VideoTimeScrubControl videoTimeScrubControl;
    [SerializeField] public GameObject MediaObject;
    [SerializeField] public bool PlayerInRange;
    
    [Tooltip("True when player is gazing. If the interaction doesn't need gazing leave as true")]
    [SerializeField] public bool PlayerGazing; 
    [SerializeField] public bool MediaKeepsPlaying;
    public bool Visited = false; 
    [Tooltip("If true, the player can trigger the video multiple times. If false, the video will only play once.")]   
    [SerializeField] public bool MultipleVisitsAllowed = false;
    // Start is called once before the first execution of Update after the MonoBehaviour is created
    void Start()
    {
        PlayerInRange = false;
    }

    // Update is called once per frame
    void Update()
    {
        /*
        if (MediaObject.activeSelf && !audioSource.isPlaying)
        {
            DeactivateVideo();
        }
        */
    }
    void OnTriggerEnter(Collider other)
    {
        if (other.CompareTag("Player"))
        {
            PlayerInRange = true;
            Debug.Log("Trigger enter did playcheck");
            VideoPlayCheck();
        }
    }
    void OnTriggerExit(Collider other)
    {
        if (other.CompareTag("Player"))
        {
            PlayerInRange = false;
            Debug.Log("Trigger exit did playcheck");
            VideoPlayCheck();
        }
    }
    void VideoPlayCheck()
    {
        if (PlayerInRange && PlayerGazing)
        {
            if (!Visited || MultipleVisitsAllowed)
            {
                ActivateVideo();
            }
        }
        else if (!MediaKeepsPlaying && MediaObject.activeSelf) 
        {
            DeactivateVideo();
        }
        
    }

    public void ActivateVideo()
    {
        MediaObject.SetActive(true);
        if (!MultipleVisitsAllowed)
        {
            Visited = true;
        }
        Debug.Log($"{name} activated",this);
    }
    public void DeactivateVideo()
    {
        MediaObject.SetActive(false);
        Debug.Log($"{name} deactivated",this);
    }

    public void SetPlayerGazing(bool gazing)
    {
        PlayerGazing = gazing;
        Debug.Log("Gaze did playcheck");
        VideoPlayCheck();
    }
}
