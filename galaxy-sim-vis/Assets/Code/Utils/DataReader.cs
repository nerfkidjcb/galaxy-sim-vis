using UnityEngine;
using System.IO;
using Galaxy.DataContracts;

// GPU-efficient star loader — no GameObjects per star
[RequireComponent(typeof(ParticleSystem))]
public class DataReaderParticles : MonoBehaviour
{
    [Header("Input")]
    public TextAsset jsonAsset;
    public bool useStreamingAssets = false;
    public string jsonFileName = "sim.json";

    [Header("Particle Settings")]
    public float particleSize = 0.05f;
    public bool useLifetime = false;

    private ParticleSystem ps;
    private ParticleSystem.Particle[] particles;

    void Start()
    {
        ps = GetComponent<ParticleSystem>();
        ps.Stop();
        var emission = ps.emission;
        emission.enabled = false; // Disable emission module, we are setting particles manually
        
        LoadAndSpawn();
    }

    public void LoadAndSpawn()
    {
        string json = null;

        if (jsonAsset != null)
        {
            json = jsonAsset.text;
        }
        else if (useStreamingAssets)
        {
            string path = Path.Combine(Application.streamingAssetsPath, jsonFileName);
            if (File.Exists(path)) json = File.ReadAllText(path);
        }
        else
        {
            string localPath = Path.GetFullPath(Path.Combine(Application.dataPath, "..", jsonFileName));
            if (File.Exists(localPath)) json = File.ReadAllText(localPath);
        }

        if (string.IsNullOrEmpty(json))
        {
            Debug.LogWarning("Simulation JSON is empty or not found.");
            return;
        }

        // Wrap as frame list if necessary
        string wrappedFrames = "{\"frames\":" + json + "}";
        FrameList framesParsed = JsonUtility.FromJson<FrameList>(wrappedFrames);

        if (framesParsed == null || framesParsed.frames == null || framesParsed.frames.Length == 0)
        {
            Debug.LogWarning("No frames found in JSON.");
            return;
        }

        int chosenIndex = Mathf.Clamp(0, 0, framesParsed.frames.Length - 1);
        var frame = framesParsed.frames[chosenIndex];
        if (frame == null || frame.stars == null || frame.stars.Length == 0)
        {
            Debug.LogWarning("No stars in selected frame.");
            return;
        }

        Star[] stars = frame.stars;
        int n = stars.Length;
        particles = new ParticleSystem.Particle[n];

        for (int i = 0; i < n; i++)
        {
            var s = stars[i];
            if (s == null) continue;

            Vector3 pos = s.position != null ? new Vector3(s.position.x, s.position.y, s.position.z) : Vector3.zero;
            Color col = s.color != null ? new Color(s.color.r, s.color.g, s.color.b, s.color.a) : Color.white;
            float lifetime = useLifetime ? s.lifetime : Mathf.Infinity;

            particles[i].position = pos;
            particles[i].startColor = col;
            particles[i].startSize = particleSize;
            particles[i].remainingLifetime = lifetime;
            particles[i].startLifetime = lifetime;
            particles[i].velocity = s.velocity != null ? new Vector3(s.velocity.x, s.velocity.y, s.velocity.z) : Vector3.zero;
        }

        ps.SetParticles(particles, n);
        ps.Play();

        Debug.Log($"Loaded {n} stars as GPU particles.");
    }
}
