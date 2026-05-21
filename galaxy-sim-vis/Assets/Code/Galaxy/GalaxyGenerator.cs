using UnityEngine;
using UnityEngine.Serialization;
using System.IO;
using System.Collections;
using System.Collections.Generic;
using UnityEngine.UI;
using UnityEngine.Networking;
using Galaxy.DataContracts;

public class DynamicGalaxyParticles : MonoBehaviour
{
    [Header("Data")]
    [Tooltip("Stars File")]
    public string starJsonFileName = "stars.data.json";
    [Tooltip("Wavelet-selected Stars File")]
    public string selectedStarJsonFileName = "stars_wavelet_selected.data.json";
    [Tooltip("Gas File")]
    public string gasJsonFileName = "gas.data.json";
    [Tooltip("DM File")]
    public string dmJsonFileName = "dm.data.json";

    [Header("Render Toggles")]
    public bool renderStars = true;
    public bool renderSelectedStars = false;
    public bool renderGas = true;
    public bool renderDM = true;

    public bool renderTemperature = false; // Whether to use temperature-based gas colours
    public bool renderStarAge = false;
    public bool renderStarMetal = false;
    public bool renderStarMetalOx = false;
    public bool renderDMAge = false;
    
    [Header("Particle Settings")]
    public float starParticleSize = 0.05f; // size of each star
    public float selectedStarParticleSize = 0.05f; // size of each selected star
    public float gasParticleSize = 0.15f;  // size of each gas particle
    public float dmParticleSize = 0.1f;    // size of each dark matter particle
    public bool useLifetime = false;       // kept for compatibility (not used for static buffers)

    [Header("LOD / Scale")]
    public Camera mainCamera;
    public float sceneScale = 1f;          // uniform scale for all positions
    [Range(0f, 1f)]
    public float subsampleFraction = 1f;   // simple random downsampling (0–1)

    [Header("Materials & Textures")]
    public Material starParticleMaterial;  // point-render material for stars
    public Material gasParticleMaterial;   // point-render material for gas
    public Material dmParticleMaterial;    // point-render material for dark matter

    [Header("Debug")]
    public bool forceRender = false;       // ignore Camera.current check and always draw
    public bool logBounds = false;         // log computed bounds after load

    [Header("Loading UI")]
    public bool showLoadingUI = true;
    public string loadingText = "Loading galaxy data...";
    public Vector3 loadingUIPosition = new Vector3(0f, 0f, 1.5f);
    public Vector3 loadingUIRotation = new Vector3(0f, 0f, 0f);
    public float loadingUIScale = 0.01f;
    private StarFile starData;
    private SelectedStarFile selectedStarData;
    private GasFile gasData; 
    private DMFile dmData;

    // GPU data layout: matches HLSL struct used in the shader.
    // 3 (pos) + 4 (color) + 1 (size) + 4 (pad) floats = 12 floats = 48 bytes.
    struct GalaxyPoint
    {
        public Vector3 position;
        public Vector4 color;
        public float size;
        // pad to keep alignment with HLSL struct. Use Vector4 so the C# struct has 12 floats
        // (3 + 4 + 1 + 4 = 12) matching a 48-byte stride on the GPU.
        // pad.x = mass
        // pad.yzw are overloaded by particle type:
        // - gas: raw temperature in pad.y (z,w unused)
        // - stars: age, metal, metal_ox
        public Vector4 pad;
    }

    GraphicsBuffer starBuffer;
    GraphicsBuffer selectedStarBuffer;
    GraphicsBuffer gasBuffer;
    GraphicsBuffer dmBuffer;
    int starCount;
    int selectedStarCount;
    int gasCount;
    int dmCount;
    bool hasDMAgeData;
    float dmAgeLogMin;
    float dmAgeLogMax;

    Bounds galaxyBounds;

    GameObject loadingCanvas;
    GameObject loadingPanel;
    Text loadingLabel;

    void Awake()
    {
        if (mainCamera == null)
            mainCamera = Camera.main;

        if (showLoadingUI)
        {
            EnsureLoadingUI();
            SetLoadingVisible(true);
        }
    }


    void Start()
    {
        StartCoroutine(InitializeWithDelay());
    }

    IEnumerator InitializeWithDelay()
    {
        yield return null;

        if (mainCamera == null)
            mainCamera = FindAnyObjectByType<Camera>() ?? Camera.main;

        if (mainCamera == null && showLoadingUI)
        {
            Debug.LogWarning("[DynamicGalaxyParticles] No camera found; loading UI will still render (screen space overlay)." );
        }

       

        if ((renderStars || renderSelectedStars) && starParticleMaterial == null)
        {
            Debug.LogError("[DynamicGalaxyParticles] Star material not assigned.");
            enabled = false;
            yield break;
        }

        if (renderGas && gasParticleMaterial == null)
        {
            Debug.LogError("[DynamicGalaxyParticles] Gas material not assigned.");
            enabled = false;
            yield break;
        }

        if (renderDM && dmParticleMaterial == null)
        {
            Debug.LogError("[DynamicGalaxyParticles] DM material not assigned.");
            enabled = false;
            yield break;
        }

        // Create instances to avoid modifying project assets
        if (renderStars || renderSelectedStars)
            starParticleMaterial = new Material(starParticleMaterial);
        if (renderGas)
            gasParticleMaterial = new Material(gasParticleMaterial);
        if (renderDM)
            dmParticleMaterial = new Material(dmParticleMaterial);

        StartCoroutine(LoadAndCreateBuffersCoroutine());
    }

    IEnumerator LoadAndCreateBuffersCoroutine()
    {
        if (showLoadingUI && loadingCanvas == null)
        {
            EnsureLoadingUI();
            SetLoadingVisible(true);
        }

        // Load data asynchronously
        yield return StartCoroutine(LoadStarDataCoroutine());
        yield return StartCoroutine(LoadSelectedStarDataCoroutine());
        yield return StartCoroutine(LoadGasDataCoroutine());
        yield return StartCoroutine(LoadDMDataCoroutine());

        // Process and create buffers (same as your existing LoadAndCreateBuffers logic)
        ProcessLoadedDataAndCreateBuffers();

        if (showLoadingUI)
        {
            SetLoadingVisible(false);
        }
    }

    // Add these fields to store loaded data
    private StarFile loadedStarData;
    private SelectedStarFile loadedSelectedStarData;
    private GasFile loadedGasData; 
    private DMFile loadedDMData;

    IEnumerator LoadStarDataCoroutine()
    {
        if (!renderStars) yield break;
        
        string starPath = Path.Combine(Application.streamingAssetsPath, starJsonFileName);
        string url = PathToWebRequestUrl(starPath);
        
        using (UnityWebRequest request = UnityWebRequest.Get(url))
        {
            yield return request.SendWebRequest();

            if (request.result != UnityWebRequest.Result.Success)
            {
                Debug.LogWarning($"[DynamicGalaxyParticles] Failed to load stars: {request.error} at {url}");
                yield break;
            }

            loadedStarData = JsonUtility.FromJson<StarFile>(request.downloadHandler.text);
            if (logBounds) Debug.Log($"Loaded {loadedStarData?.stars?.Length ?? 0} stars");
        }
    }

    IEnumerator LoadSelectedStarDataCoroutine()
    {
        if (string.IsNullOrWhiteSpace(selectedStarJsonFileName))
            yield break;

        string selectedPath = Path.Combine(Application.streamingAssetsPath, selectedStarJsonFileName);
        string url = PathToWebRequestUrl(selectedPath);

        using (UnityWebRequest request = UnityWebRequest.Get(url))
        {
            yield return request.SendWebRequest();

            if (request.result != UnityWebRequest.Result.Success)
            {
                Debug.LogWarning($"[DynamicGalaxyParticles] Failed to load selected stars: {request.error} at {url}");
                yield break;
            }

            loadedSelectedStarData = JsonUtility.FromJson<SelectedStarFile>(request.downloadHandler.text);
            if (logBounds) Debug.Log($"Loaded {loadedSelectedStarData?.stars?.Length ?? 0} selected stars");
        }
    }

    IEnumerator LoadGasDataCoroutine()
    {
        if (!renderGas) yield break;
        
        string gasPath = Path.Combine(Application.streamingAssetsPath, gasJsonFileName);
        string url = PathToWebRequestUrl(gasPath);
        
        using (UnityWebRequest request = UnityWebRequest.Get(url))
        {
            yield return request.SendWebRequest();

            if (request.result != UnityWebRequest.Result.Success)
            {
                Debug.LogWarning($"[DynamicGalaxyParticles] Failed to load gas: {request.error} at {url}");
                yield break;
            }

            loadedGasData = JsonUtility.FromJson<GasFile>(request.downloadHandler.text);
            if (logBounds) Debug.Log($"Loaded {loadedGasData?.gas?.Length ?? 0} gas particles");
        }
    }

    IEnumerator LoadDMDataCoroutine()
    {
        if (!renderDM) yield break;
        
        string dmPath = Path.Combine(Application.streamingAssetsPath, dmJsonFileName);
        string url = PathToWebRequestUrl(dmPath);
        
        using (UnityWebRequest request = UnityWebRequest.Get(url))
        {
            yield return request.SendWebRequest();

            if (request.result != UnityWebRequest.Result.Success)
            {
                Debug.LogWarning($"[DynamicGalaxyParticles] Failed to load DM: {request.error} at {url}");
                yield break;
            }

            loadedDMData = JsonUtility.FromJson<DMFile>(request.downloadHandler.text);
            if (logBounds) Debug.Log($"Loaded {loadedDMData?.dm?.Length ?? 0} DM particles");
        }
    }

    string PathToWebRequestUrl(string localPath)
    {
    #if UNITY_ANDROID && !UNITY_EDITOR
        // Android: Use absolute path without file:// (UnityWebRequest handles it)
        return localPath.Replace("\\", "/");
    #elif UNITY_EDITOR || UNITY_STANDALONE || UNITY_IOS
        // Editor/Desktop/iOS: use file:// protocol
        return "file://" + localPath.Replace("\\", "/");
    #else
        // WebGL: use filename only (served from relative path)
        return Path.GetFileName(localPath);
    #endif
    }



    void EnsureLoadingUI()
    {
        if (loadingCanvas != null)
            return;

        var canvasGO = new GameObject("LoadingCanvas");
        loadingCanvas = canvasGO;
        var canvas = canvasGO.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;

        var scaler = canvasGO.AddComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920f, 1080f);
        scaler.scaleFactor = 1f;
        canvasGO.AddComponent<GraphicRaycaster>();

        loadingPanel = new GameObject("LoadingPanel");
        loadingPanel.transform.SetParent(canvasGO.transform, false);
        var img = loadingPanel.AddComponent<Image>();
        img.color = new Color(0f, 0f, 0f, 0.75f);
        img.raycastTarget = false;

        var rt = loadingPanel.GetComponent<RectTransform>();
        rt.anchorMin = new Vector2(0.5f, 0.5f);
        rt.anchorMax = new Vector2(0.5f, 0.5f);
        rt.sizeDelta = new Vector2(400f, 150f);
        rt.anchoredPosition = Vector2.zero;

        var textGO = new GameObject("LoadingLabel");
        textGO.transform.SetParent(loadingPanel.transform, false);
        loadingLabel = textGO.AddComponent<Text>();
        loadingLabel.color = Color.white;
        loadingLabel.fontSize = 22;
        loadingLabel.alignment = TextAnchor.MiddleCenter;
        loadingLabel.horizontalOverflow = HorizontalWrapMode.Wrap;
        loadingLabel.verticalOverflow = VerticalWrapMode.Overflow;
        loadingLabel.font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");

        var tr = textGO.GetComponent<RectTransform>();
        tr.anchorMin = Vector2.zero;
        tr.anchorMax = Vector2.one;
        tr.offsetMin = new Vector2(8f, 6f);
        tr.offsetMax = new Vector2(-8f, -6f);

        SetLoadingVisible(false);
    }

    void SetLoadingVisible(bool isVisible)
    {
        if (loadingCanvas == null)
            return;

        if (loadingLabel != null)
            loadingLabel.text = loadingText;

        loadingCanvas.SetActive(isVisible);
    }

    void ProcessLoadedDataAndCreateBuffers()
    {
        starData = loadedStarData;
        selectedStarData = loadedSelectedStarData;
        gasData = loadedGasData;
        dmData = loadedDMData;

        int rawStarCount = starData != null && starData.stars != null ? starData.stars.Length : 0;
        int rawSelectedStarCount = selectedStarData != null && selectedStarData.stars != null ? selectedStarData.stars.Length : 0;
        int rawGasCount = gasData != null && gasData.gas != null ? gasData.gas.Length : 0;
        int rawDMCount = dmData != null && dmData.dm != null ? dmData.dm.Length : 0;

        if (rawStarCount == 0 && rawSelectedStarCount == 0 && rawGasCount == 0 && rawDMCount == 0)
        {
            Debug.LogWarning("[DynamicGalaxyParticles] No stars, gas, or dark matter to render.");
            return;
        }

        // Temporary arrays for subsampling
        GalaxyPoint[] starPointsTemp = new GalaxyPoint[rawStarCount];
        GalaxyPoint[] selectedStarPointsTemp = new GalaxyPoint[rawSelectedStarCount];
        GalaxyPoint[] gasPointsTemp = new GalaxyPoint[rawGasCount];
        GalaxyPoint[] dmPointsTemp = new GalaxyPoint[rawDMCount];
        int starWrite = 0;
        int selectedStarWrite = 0;
        int gasWrite = 0;
        int dmWrite = 0;

        galaxyBounds = new Bounds(Vector3.zero, Vector3.zero);

        System.Random rng = new System.Random(12345);

        bool hasAgeData = false;
        float ageLogMin = 0f;
        float ageLogMax = 1f;
        bool hasMetalData = false;
        float metalLogMin = 0f;
        float metalLogMax = 1f;
        bool hasMetalOxData = false;
        float metalOxLogMin = 0f;
        float metalOxLogMax = 1f;
        bool hasDMAgeData = false;
        float dmAgeLogMin = 0f;
        float dmAgeLogMax = 1f;

        if ((starData != null && starData.stars != null) || (selectedStarData != null && selectedStarData.stars != null))
        {
            // put out warning
            Debug.LogWarning("[DynamicGalaxyParticles] We're missing some bits");
            
            float minAge = float.MaxValue;
            float maxAge = float.MinValue;
            int validAgeCount = 0;
            float minMetal = float.MaxValue;
            float maxMetal = float.MinValue;
            int validMetalCount = 0;
            float minMetalOx = float.MaxValue;
            float maxMetalOx = float.MinValue;
            int validMetalOxCount = 0;

            for (int i = 0; i < rawStarCount; i++)
            {
                Star s = starData.stars[i];

                if (s.age > 0f && !float.IsNaN(s.age) && !float.IsInfinity(s.age))
                {
                    minAge = Mathf.Min(minAge, s.age);
                    maxAge = Mathf.Max(maxAge, s.age);
                    validAgeCount++;
                }

                if (s.metal > 0f && !float.IsNaN(s.metal) && !float.IsInfinity(s.metal))
                {
                    minMetal = Mathf.Min(minMetal, s.metal);
                    maxMetal = Mathf.Max(maxMetal, s.metal);
                    validMetalCount++;
                }

                if (s.metal_ox > 0f && !float.IsNaN(s.metal_ox) && !float.IsInfinity(s.metal_ox))
                {
                    minMetalOx = Mathf.Min(minMetalOx, s.metal_ox);
                    maxMetalOx = Mathf.Max(maxMetalOx, s.metal_ox);
                    validMetalOxCount++;
                }
            }

            for (int i = 0; i < rawSelectedStarCount; i++)
            {
                SelectedStar s = selectedStarData.stars[i];
                float wavelet = s.spinScore;
                if (wavelet > 0f && !float.IsNaN(wavelet) && !float.IsInfinity(wavelet))
                {
                    minAge = Mathf.Min(minAge, wavelet);
                    maxAge = Mathf.Max(maxAge, wavelet);
                    validAgeCount++;
                }
            }

            if (validAgeCount > 0)
            {
                ageLogMin = Mathf.Log10(minAge);
                ageLogMax = Mathf.Log10(maxAge);
                if (Mathf.Approximately(ageLogMin, ageLogMax))
                    ageLogMax = ageLogMin + 1f;
                hasAgeData = true;
            }

            if (validMetalCount > 0)
            {
                metalLogMin = Mathf.Log10(minMetal);
                metalLogMax = Mathf.Log10(maxMetal);
                if (Mathf.Approximately(metalLogMin, metalLogMax))
                    metalLogMax = metalLogMin + 1f;
                hasMetalData = true;
            }

            if (validMetalOxCount > 0)
            {
                metalOxLogMin = Mathf.Log10(minMetalOx);
                metalOxLogMax = Mathf.Log10(maxMetalOx);
                if (Mathf.Approximately(metalOxLogMin, metalOxLogMax))
                    metalOxLogMax = metalOxLogMin + 1f;
                hasMetalOxData = true;
            }
        }

        // Calculate DM age ranges
        if (renderDM && dmData != null && dmData.dm != null)
        {
            float minDMAge = float.MaxValue;
            float maxDMAge = float.MinValue;
            int validDMAgeCount = 0;

            for (int i = 0; i < rawDMCount; i++)
            {
                DM d = dmData.dm[i];
                if (d.age > 0f && !float.IsNaN(d.age) && !float.IsInfinity(d.age))
                {
                    minDMAge = Mathf.Min(minDMAge, d.age);
                    maxDMAge = Mathf.Max(maxDMAge, d.age);
                    validDMAgeCount++;
                }
            }

            if (validDMAgeCount > 0)
            {
                dmAgeLogMin = Mathf.Log10(minDMAge);
                dmAgeLogMax = Mathf.Log10(maxDMAge);
                if (Mathf.Approximately(dmAgeLogMin, dmAgeLogMax))
                    dmAgeLogMax = dmAgeLogMin + 1f;
                hasDMAgeData = true;
            }
        }

        // Fill stars
        for (int i = 0; i < rawStarCount; i++)
        {
            // Simple random subsampling for performance
            if (subsampleFraction < 1f && rng.NextDouble() > subsampleFraction)
                continue;

            Star s = starData.stars[i];

            Vector3 pos = s.position != null
                ? new Vector3(s.position.x, s.position.y, s.position.z) * sceneScale
                : Vector3.zero;

            Color baseColor = s.color != null
                ? new Color(s.color.r, s.color.g, s.color.b, s.color.a)
                : Color.white;
            baseColor.a *= 0.1f;

            float size = s.size != 0f ? s.size : starParticleSize;

            GalaxyPoint p = new GalaxyPoint
            {
                position = pos,
                color = baseColor,
                size = size,
                pad = new Vector4(s.mass, s.age, s.metal, s.metal_ox)
            };

            starPointsTemp[starWrite++] = p;
        }

        // Fill selected stars (wavelet)
        for (int i = 0; i < rawSelectedStarCount; i++)
        {
            if (subsampleFraction < 1f && rng.NextDouble() > subsampleFraction)
                continue;

            SelectedStar s = selectedStarData.stars[i];

            Vector3 pos = s.position != null
                ? new Vector3(s.position.x, s.position.y, s.position.z) * sceneScale
                : Vector3.zero;

            Color baseColor = Color.white;
            // s.color != null
            //     ? new Color(s.color.r, s.color.g, s.color.b, s.color.a)
            //     : Color.white;
            baseColor.a *= 0.1f;

            float size = s.size != 0f ? s.size : selectedStarParticleSize;

            GalaxyPoint p = new GalaxyPoint
            {
                position = pos,
                color = baseColor,
                size = size,
                pad = new Vector4(s.mass, s.spinScore, s.metal, s.metal_ox)
            };

            selectedStarPointsTemp[selectedStarWrite++] = p;
        }

        bool hasTemperatureData = false;
        float tempLogMin = 0f;
        float tempLogMax = 1f;

        if (renderGas && gasData != null && gasData.gas != null)
        {
            float minTemp = float.MaxValue;
            float maxTemp = float.MinValue;
            int validTempCount = 0;

            for (int i = 0; i < rawGasCount; i++)
            {
                float temp = gasData.gas[i].temperature;
                if (temp > 0f && !float.IsNaN(temp) && !float.IsInfinity(temp))
                {
                    minTemp = Mathf.Min(minTemp, temp);
                    maxTemp = Mathf.Max(maxTemp, temp);
                    validTempCount++;
                }
            }

            if (validTempCount > 0 && minTemp > 0f && maxTemp > 0f)
            {
                tempLogMin = Mathf.Log10(minTemp);
                tempLogMax = Mathf.Log10(maxTemp);
                if (Mathf.Approximately(tempLogMin, tempLogMax))
                {
                    tempLogMax = tempLogMin + 1f;
                }
                hasTemperatureData = true;
            }
            else
            {
                Debug.LogWarning("[DynamicGalaxyParticles] No valid gas temperatures found; temperature colors will match base colors.");
            }
        }

        // Fill gas
        for (int i = 0; i < rawGasCount; i++)
        {
            // Simple random subsampling for performance
            if (subsampleFraction < 1f && rng.NextDouble() > subsampleFraction)
                continue;

            Gas g = gasData.gas[i];

            Vector3 pos = g.position != null
                ? new Vector3(g.position.x, g.position.y, g.position.z) * sceneScale
                : Vector3.zero;

            Color baseColor = g.color != null
                ? new Color(g.color.r, g.color.g, g.color.b, 0.1f)
                : Color.darkGray;


            float size = g.size != 0f ? g.size : gasParticleSize;

            GalaxyPoint p = new GalaxyPoint
            {
                position = pos,
                color = baseColor,
                // color = new Color(0.2f, 0.4f, 1f, 0.2f), // temp blue
                size = size,
                pad = new Vector4(g.mass, g.temperature, 0f, 0f)  // Store mass in pad.x and raw temperature in pad.y
            };

            gasPointsTemp[gasWrite++] = p;
        }

        // Fill dark matter
        for (int i = 0; i < rawDMCount; i++)
        {
            // Simple random subsampling for performance
            if (subsampleFraction < 1f && rng.NextDouble() > subsampleFraction)
                continue;

            DM d = dmData.dm[i];

            Vector3 pos = d.position != null
                ? new Vector3(d.position.x, d.position.y, d.position.z) * sceneScale
                : Vector3.zero;

            Color col = d.color != null
                ? new Color(d.color.r, d.color.g, d.color.b, d.color.a)
                : Color.white;

            col.a *= 0.05f;

            float size = d.size != 0f ? d.size : dmParticleSize;

            GalaxyPoint p = new GalaxyPoint
            {
                position = pos,
                color = col,
                size = size,
                pad = new Vector4(d.mass, d.age, 0, 0)
            };

            dmPointsTemp[dmWrite++] = p;
        }

        starCount = starWrite;
        selectedStarCount = selectedStarWrite;
        gasCount = gasWrite;
        dmCount = dmWrite;


        ReleaseBuffers();

        // 3 (pos) + 4 (color) + 1 (size) + 4 (pad) floats = 12 floats = 48 bytes.
        // Use 48 to match the padded HLSL struct layout and avoid GPU/CPU stride mismatch.
        int stride = sizeof(float) * 12; // 12 floats * 4 bytes = 48 bytes

        // Upload stars
        if (starCount > 0)
        {
            GalaxyPoint[] finalStars = new GalaxyPoint[starCount];
            System.Array.Copy(starPointsTemp, finalStars, starCount);

            starBuffer = new GraphicsBuffer(GraphicsBuffer.Target.Structured, starCount, stride);
            starBuffer.SetData(finalStars);
            starParticleMaterial.SetBuffer("_Points", starBuffer);
            
            starParticleMaterial.SetFloat("_PointSize", 20f);
            starParticleMaterial.SetFloat("_AgeLogMin", ageLogMin);
            starParticleMaterial.SetFloat("_AgeLogMax", ageLogMax);
            starParticleMaterial.SetFloat("_HasAgeData", hasAgeData ? 1f : 0f);
            starParticleMaterial.SetFloat("_MetalLogMin", metalLogMin);
            starParticleMaterial.SetFloat("_MetalLogMax", metalLogMax);
            starParticleMaterial.SetFloat("_HasMetalData", hasMetalData ? 1f : 0f);
            starParticleMaterial.SetFloat("_MetalOxLogMin", metalOxLogMin);
            starParticleMaterial.SetFloat("_MetalOxLogMax", metalOxLogMax);
            starParticleMaterial.SetFloat("_HasMetalOxData", hasMetalOxData ? 1f : 0f);
        }

        // Upload selected stars
        if (selectedStarCount > 0)
        {
            GalaxyPoint[] finalSelectedStars = new GalaxyPoint[selectedStarCount];
            System.Array.Copy(selectedStarPointsTemp, finalSelectedStars, selectedStarCount);

            selectedStarBuffer = new GraphicsBuffer(GraphicsBuffer.Target.Structured, selectedStarCount, stride);
            selectedStarBuffer.SetData(finalSelectedStars);

            starParticleMaterial.SetFloat("_PointSize", 20f);
            starParticleMaterial.SetFloat("_AgeLogMin", ageLogMin);
            starParticleMaterial.SetFloat("_AgeLogMax", ageLogMax);
            starParticleMaterial.SetFloat("_HasAgeData", hasAgeData ? 1f : 0f);
            starParticleMaterial.SetFloat("_MetalLogMin", metalLogMin);
            starParticleMaterial.SetFloat("_MetalLogMax", metalLogMax);
            starParticleMaterial.SetFloat("_HasMetalData", hasMetalData ? 1f : 0f);
            starParticleMaterial.SetFloat("_MetalOxLogMin", metalOxLogMin);
            starParticleMaterial.SetFloat("_MetalOxLogMax", metalOxLogMax);
            starParticleMaterial.SetFloat("_HasMetalOxData", hasMetalOxData ? 1f : 0f);
        }

        // Upload gas
        if (gasCount > 0)
        {
            GalaxyPoint[] finalGas = new GalaxyPoint[gasCount];
            System.Array.Copy(gasPointsTemp, finalGas, gasCount);

            gasBuffer = new GraphicsBuffer(GraphicsBuffer.Target.Structured, gasCount, stride);
            gasBuffer.SetData(finalGas);
            gasParticleMaterial.SetBuffer("_Points", gasBuffer);
            
            gasParticleMaterial.SetFloat("_PointSize", 20f);            
            gasParticleMaterial.SetFloat("_TempLogMin", tempLogMin);
            gasParticleMaterial.SetFloat("_TempLogMax", tempLogMax);
            gasParticleMaterial.SetFloat("_HasTempData", hasTemperatureData ? 1f : 0f);
        }

        // Upload dark matter
        if (dmCount > 0)
        {
            GalaxyPoint[] finalDM = new GalaxyPoint[dmCount];
            System.Array.Copy(dmPointsTemp, finalDM, dmCount);

            dmBuffer = new GraphicsBuffer(GraphicsBuffer.Target.Structured, dmCount, stride);
            dmBuffer.SetData(finalDM);
            dmParticleMaterial.SetBuffer("_Points", dmBuffer);
            dmParticleMaterial.SetFloat("_AgeLogMin", dmAgeLogMin);
            dmParticleMaterial.SetFloat("_AgeLogMax", dmAgeLogMax);
            dmParticleMaterial.SetFloat("_HasAgeData", hasDMAgeData ? 1f : 0f);
            dmParticleMaterial.SetFloat("_PointSize", 20f);
        }

        if (logBounds)
        {
            Debug.Log($"[DynamicGalaxyParticles] Loaded {starCount} stars, {selectedStarCount} selected stars, {gasCount} gas points, {dmCount} dark matter points. Bounds center={galaxyBounds.center}, size={galaxyBounds.size}");
            Debug.Log($"[DynamicGalaxyParticles] starParticleMaterial={starParticleMaterial}, starBuffer={starBuffer}");
        }

    }

    void OnRenderObject()
    {
        // if (mainCamera == null)
        //     return;

        // Camera cam = Camera.current;

        // // If Camera.current is null (can happen in some editor callbacks), bail
        // if (cam == null)
        //     return;

        // if (cam != mainCamera && !forceRender)
        // {
        //     // Not the camera we want to render from; skip drawing.
        //     return;
        // }

        // Stars
        if (renderStars && starBuffer != null && starCount > 0 && starParticleMaterial != null)
        {
            starParticleMaterial.SetBuffer("_Points", starBuffer);
            // Ensure age, metal and metal ox are mutually exclusive
            int numTrue = (renderStarAge ? 1 : 0) + (renderStarMetal ? 1 : 0) + (renderStarMetalOx ? 1 : 0);
            if (numTrue > 1)            {
                Debug.LogWarning("[DynamicGalaxyParticles] Multiple star color modes enabled (age, metal, metal ox). This may produce unexpected results.");
            }
            starParticleMaterial.SetFloat("_UseAgeColor", renderStarAge ? 1f : 0f);
            starParticleMaterial.SetFloat("_UseMetalColor", renderStarMetal ? 1f : 0f);
            starParticleMaterial.SetFloat("_UseMetalOxColor", renderStarMetalOx ? 1f : 0f);
            starParticleMaterial.SetFloat("_PointSize", starParticleSize * 200f);
            if (starParticleMaterial.SetPass(0))
            {
                Graphics.DrawProceduralNow(MeshTopology.Points, starCount);
            }
            else if (forceRender)
            {
                Debug.Log($"[DynamicGalaxyParticles] Star material SetPass(0) failed! Shader: {starParticleMaterial.shader.name}");
            }
        }

        // Selected stars (wavelet)
        if (renderSelectedStars && selectedStarBuffer != null && selectedStarCount > 0 && starParticleMaterial != null)
        {
            starParticleMaterial.SetBuffer("_Points", selectedStarBuffer);
            int numTrue = (renderStarAge ? 1 : 0) + (renderStarMetal ? 1 : 0) + (renderStarMetalOx ? 1 : 0);
            if (numTrue > 1)
            {
                Debug.LogWarning("[DynamicGalaxyParticles] Multiple star color modes enabled (age, metal, metal ox). This may produce unexpected results.");
            }
            starParticleMaterial.SetFloat("_UseAgeColor", renderStarAge ? 1f : 0f);
            starParticleMaterial.SetFloat("_UseMetalColor", renderStarMetal ? 1f : 0f);
            starParticleMaterial.SetFloat("_UseMetalOxColor", renderStarMetalOx ? 1f : 0f);
            starParticleMaterial.SetFloat("_PointSize", selectedStarParticleSize * 200f);
            if (starParticleMaterial.SetPass(0))
            {
                Graphics.DrawProceduralNow(MeshTopology.Points, selectedStarCount);
            }
            else if (forceRender)
            {
                Debug.Log($"[DynamicGalaxyParticles] Selected star material SetPass(0) failed! Shader: {starParticleMaterial.shader.name}");
            }
        }

        // Gas
        if (renderGas && gasBuffer != null && gasCount > 0 && gasParticleMaterial != null)
        {
            gasParticleMaterial.SetBuffer("_Points", gasBuffer);
            gasParticleMaterial.SetFloat("_UseTempColor", renderTemperature ? 1f : 0f);
            gasParticleMaterial.SetFloat("_PointSize", gasParticleSize * 200f);
            if (gasParticleMaterial.SetPass(0))
            {
                Graphics.DrawProceduralNow(MeshTopology.Points, gasCount);
            }
            else if (forceRender)
            {
                Debug.Log($"[DynamicGalaxyParticles] Gas material SetPass(0) failed! Shader: {gasParticleMaterial.shader.name}");
            }
        }

        // Dark Matter
        if (renderDM && dmBuffer != null && dmCount > 0 && dmParticleMaterial != null)
        {
            dmParticleMaterial.SetBuffer("_Points", dmBuffer);
            dmParticleMaterial.SetFloat("_UseDMAgeColor", renderDMAge ? 1f : 0f);
            dmParticleMaterial.SetFloat("_AgeLogMin", dmAgeLogMin);
            dmParticleMaterial.SetFloat("_AgeLogMax", dmAgeLogMax);
            dmParticleMaterial.SetFloat("_HasAgeData", hasDMAgeData ? 1f : 0f);
            dmParticleMaterial.SetFloat("_PointSize", dmParticleSize * 200f);
            if (dmParticleMaterial.SetPass(0))
            {
                Graphics.DrawProceduralNow(MeshTopology.Points, dmCount);
            }
            else if (forceRender)
            {
                Debug.Log($"[DynamicGalaxyParticles] DM material SetPass(0) failed! Shader: {dmParticleMaterial.shader.name}");
            }
        }
    }

    void OnDestroy()
    {
        ReleaseBuffers();
    }

    void ReleaseBuffers()
    {
        if (starBuffer != null)
        {
            starBuffer.Release();
            starBuffer = null;
        }

        if (selectedStarBuffer != null)
        {
            selectedStarBuffer.Release();
            selectedStarBuffer = null;
        }

        if (gasBuffer != null)
        {
            gasBuffer.Release();
            gasBuffer = null;
        }

        if (dmBuffer != null)
        {
            dmBuffer.Release();
            dmBuffer = null;
        }
    }

}
