using UnityEngine;
using UnityEngine.UI;
using TMPro;
using UnityEngine.XR;
using UnityEngine.XR.Interaction.Toolkit;
using Unity.XR.CoreUtils;

namespace Galaxy
{
    // Minimal bottom-right overlay that toggles and shows multi-page info.
    public class Overlay : MonoBehaviour
    {
        public KeyCode toggleKey = KeyCode.P;
        public bool enableXRControls = true;
        public bool alwaysShowOverlay = false;  // todo from somerscience
        public XRNode overlayPageNode = XRNode.RightHand;
        public XRNode overlayToggleNode = XRNode.LeftHand;
        // Global toggle to enable/disable timer functionality (default: enabled)
        public bool enableTimer = false;
        // todo from somerscience
        public bool enableCameraPoseLogging = false;

        private GameObject panel;
        private GameObject timerPanel;
        private GameObject timeUpPanel;
        private GameObject timeUpCanvasGO;
        private TMP_Text label;
        private TMP_Text timerLabel;
        private TMP_Text timeUpLabel;
        private RawImage colorBarImage;
        private TMP_Text colorBarTitle;
        private TMP_Text colorBarLowLabel;
        private TMP_Text colorBarHighLabel;
        private DynamicGalaxyParticles galaxy;
        private int currentOverlay = 0;
        public int[] activeOverlayModes = { 0, 1, 2, 3, 4, 6, 7 };  // Modes to cycle through; edit in Inspector to change
        private const float TimerDurationSeconds = 120f;
        private float timerSecondsRemaining = TimerDurationSeconds;
        private bool timerExpired = false;
        private float cameraLogTimer = 0f;
        private bool wasPrimaryPressed = false;
        private bool wasSecondaryPressed = false;
        private bool wasOverlayTogglePressed = false;
        private bool wasResetChordPressed = false;
        private int lastLegendMode = -1;
        private float resetThumbHoldTimer = 0f;
        private const float ResetThumbHoldDuration = 2.0f;
        private GameObject overlayCanvasGO;
        private Vector3 initialCanvasPosition = new Vector3(-0.45f, -0.3f, 1.2f);
        private Quaternion initialCanvasRotation = Quaternion.Euler(22.5f, -45f, 0f);
        private Vector3 resetCameraPosition = new Vector3(2491.826f, 807.833f, 754.296f);
        private Vector3 resetCameraViewDirection = new Vector3(0.444f, 0.018f, 0.896f);

        private const float BoxWidth = 128f;
        private const float BoxHeight = 72f;
        private const float MarginX = 20f;
        private const float MarginY = 20f;
        // Make overlay panel fully transparent to avoid shading bleeding into the color map
        private static readonly Color PanelColor = new Color(0f, 0f, 0f, 0f);

        private void Awake()
        {
            var canvasGO = new GameObject("OverlayCanvas");
            overlayCanvasGO = canvasGO;  // Store reference for later position resets
            var canvas = canvasGO.AddComponent<Canvas>();

            // use world space canvas so it can be in front at all times
            canvas.renderMode = RenderMode.WorldSpace;
            canvas.worldCamera = GetXRCamera();
            canvas.planeDistance = 2.0f;

            // scales that look nice
            var scaler = canvasGO.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ConstantPixelSize;
            scaler.scaleFactor = 0.025f;
            canvasGO.AddComponent<GraphicRaycaster>();

            panel = new GameObject("OverlayPanel");
            panel.transform.SetParent(canvasGO.transform, false);
            var img = panel.AddComponent<Image>();
            img.color = PanelColor;
            img.raycastTarget = false; // purely visual

            var rt = panel.GetComponent<RectTransform>();
            rt.anchorMin = new Vector2(1f, 0f);
            rt.anchorMax = new Vector2(1f, 0f);
            rt.pivot = new Vector2(1f, 0f);
            rt.sizeDelta = new Vector2(BoxWidth, BoxHeight);
            rt.anchoredPosition = new Vector2(-MarginX, MarginY);

            if (canvas.worldCamera == null)
            {
                Debug.LogWarning("[Overlay] XR camera not found for overlay; using fallback positioning.");
            }

            if (enableCameraPoseLogging)
                LogCameraPose(canvas.worldCamera);

            var xrOrigin = FindAnyObjectByType<XROrigin>();
            if (xrOrigin != null)
            {
                canvasGO.transform.SetParent(xrOrigin.transform);
                canvasGO.transform.localPosition = new Vector3(-0.45f, -0.3f, 1.2f);
                canvasGO.transform.localRotation = Quaternion.Euler(22.5f, -45f, 0f);
            }

            canvasGO.transform.localScale = Vector3.one * 0.01f;

            var textGO = new GameObject("Label");
            textGO.transform.SetParent(panel.transform, false);
            label = textGO.AddComponent<TextMeshProUGUI>();
            // Ensure label has transparent background and opaque text
            var labelImg = textGO.GetComponent<Image>();
            if (labelImg != null) Destroy(labelImg);
            label.color = new Color(1f, 1f, 1f, 1f);
            label.raycastTarget = false;
            label.fontSize = 70;
            label.alignment = TextAlignmentOptions.Left;
            label.textWrappingMode = TextWrappingModes.NoWrap;

            var tr = textGO.GetComponent<RectTransform>();
            tr.anchorMin = Vector2.zero;
            tr.anchorMax = Vector2.one;
            // moved the overlay label down slightly for improved layout, and left by 30
            tr.offsetMin = new Vector2(-43f, 44f);
            tr.offsetMax = new Vector2(-49f, 28f);
            tr.localScale = Vector3.one * 0.15f;

            CreateColorBarUI();
            CreateTimerUI(canvasGO.transform);
            // Ensure timer panel visibility respects the global flag
            if (timerPanel != null)
                timerPanel.SetActive(enableTimer);
            CreateTimeUpUI(null);

            galaxy = FindAnyObjectByType<DynamicGalaxyParticles>();
            panel.SetActive(alwaysShowOverlay); // Show overlay if alwaysShowOverlay is true
            
            // Ensure camera starts at the saved reset pose on load
            var startXrOrigin = FindAnyObjectByType<XROrigin>();
            if (startXrOrigin != null)
            {
                startXrOrigin.transform.position = resetCameraPosition;
                startXrOrigin.transform.rotation = Quaternion.LookRotation(resetCameraViewDirection);
            }
            else
            {
                var startCam = GetXRCamera();
                if (startCam != null)
                {
                    startCam.transform.position = resetCameraPosition;
                    startCam.transform.rotation = Quaternion.LookRotation(resetCameraViewDirection);
                }
            }

            SetTimerExpired(false);
            UpdateStatusText();
            UpdateTimerLabel();
        }

        private void Update()
        {
            if (HandleResetChord())
                return;

            if (enableXRControls && IsXRActive())
                HandleXRButtons();

            if (Input.GetKeyDown(toggleKey))
            {
                if (!alwaysShowOverlay)
                {
                    bool newState = !panel.activeSelf;
                    panel.SetActive(newState);
                    Debug.Log($"[Overlay] Toggled to {(newState ? "visible" : "hidden")}");
                }
                else
                {
                    Debug.Log("[Overlay] Toggle disabled: alwaysShowOverlay is true");
                }
            }

            if (Input.GetKeyDown(KeyCode.PageUp))
            {
                currentOverlay = (currentOverlay - 1 + activeOverlayModes.Length) % activeOverlayModes.Length;
                UpdateStatusText();
            }
            else if (Input.GetKeyDown(KeyCode.PageDown))
            {
                currentOverlay = (currentOverlay + 1) % activeOverlayModes.Length;
                UpdateStatusText();
            }

            if (panel != null && panel.activeSelf)
            {
                UpdateStatusText();
            }

            if (enableTimer)
                UpdateTimer();
            
            // (Removed delayed reset) resets now happen instantly when hold completes
            
            // Log camera pose every second (if enabled)
            if (enableCameraPoseLogging)
            {
                cameraLogTimer += Time.deltaTime;
                if (cameraLogTimer >= 1.0f)
                {
                    LogCameraPose(GetXRCamera());
                    cameraLogTimer = 0f;
                }
            }
        }

        private void UpdateStatusText()
        {
            if (label == null)
                return;

            // Don't update render flags if timer has expired
            if (timerExpired)
                return;

            int mode = activeOverlayModes[currentOverlay];
            string modeLabel = "";
            switch (mode)
            {
                case 0:
                    if (galaxy != null)
                    {
                        galaxy.renderStars = true;
                        galaxy.renderSelectedStars = false;
                        galaxy.renderGas = true;
                        galaxy.renderDM = true;
                        galaxy.renderTemperature = false;
                        galaxy.renderStarAge = false;
                        galaxy.renderStarMetal = false;
                        galaxy.renderStarMetalOx = false;
                        galaxy.renderDMAge = false;
                    }
                    modeLabel = "All";
                    break;

                case 2:
                    // Overlay 3: Gas only
                    if (galaxy != null)
                    {
                        galaxy.renderStars = false;
                        galaxy.renderSelectedStars = false;
                        galaxy.renderGas = true;
                        galaxy.renderDM = false;
                        galaxy.renderTemperature = false;
                        galaxy.renderStarAge = false;
                        galaxy.renderStarMetal = false;
                        galaxy.renderStarMetalOx = false;
                        galaxy.renderDMAge = false;
                    }
                    modeLabel = "Gas Metal";
                    break;

                case 4:
                    // Overlay 5: Temp mode
                    if (galaxy != null)
                    {
                        galaxy.renderStars = false;
                        galaxy.renderSelectedStars = false;
                        galaxy.renderGas = true;
                        galaxy.renderDM = false;
                        galaxy.renderTemperature = true;
                        galaxy.renderStarAge = false;
                        galaxy.renderStarMetal = false;
                        galaxy.renderStarMetalOx = false;
                        galaxy.renderDMAge = false;
                    }
                    modeLabel = "Gas Temp";
                    break;

                case 6:
                    if (galaxy != null)
                    {
                        galaxy.renderStars = true;
                        galaxy.renderSelectedStars = false;
                        galaxy.renderGas = false;
                        galaxy.renderDM = false;
                        galaxy.renderTemperature = false;
                        galaxy.renderStarAge = true;
                        galaxy.renderStarMetal = false;
                        galaxy.renderStarMetalOx = false;
                        galaxy.renderDMAge = false;
                    }
                    modeLabel = "Star Age";
                    break;

            case 1:
                // Overlay 2: Stars only
                if (galaxy != null)
                {
                    galaxy.renderStars = true;
                    galaxy.renderSelectedStars = false;
                    galaxy.renderGas = false;
                    galaxy.renderDM = false;
                    galaxy.renderTemperature = false;
                    galaxy.renderStarAge = true;
                    galaxy.renderStarMetal = false;
                    galaxy.renderStarMetalOx = false;
                    galaxy.renderDMAge = false;
                }
                modeLabel = "Stars Only";
                break;

            case 3:
                // Overlay 4: Dark Matter only
                if (galaxy != null)
                {
                    galaxy.renderStars = false;
                    galaxy.renderSelectedStars = false;
                    galaxy.renderGas = false;
                    galaxy.renderDM = true;
                    galaxy.renderTemperature = false;
                    galaxy.renderStarAge = false;
                    galaxy.renderStarMetal = false;
                    galaxy.renderStarMetalOx = false;
                    galaxy.renderDMAge = true;
                }
                modeLabel = "Dark Matter Only";
                break;

            case 5:
                if (galaxy != null)
                {
                    galaxy.renderStars = false;
                    galaxy.renderSelectedStars = true;
                    galaxy.renderGas = false;
                    galaxy.renderDM = false;
                    galaxy.renderTemperature = false;
                    galaxy.renderStarAge = false;
                    galaxy.renderStarMetal = false;
                    galaxy.renderStarMetalOx = false;
                    galaxy.renderDMAge = false;
                }
                modeLabel = "Star Wavelet";
                break;

            case 7:
                if (galaxy != null)
                {
                    galaxy.renderStars = true;
                    galaxy.renderSelectedStars = false;
                    galaxy.renderGas = false;
                    galaxy.renderDM = false;
                    galaxy.renderTemperature = false;
                    galaxy.renderStarAge = false;
                    galaxy.renderStarMetal = false;
                    galaxy.renderStarMetalOx = true;
                    galaxy.renderDMAge = false;
                }
                modeLabel = "Star Ox";
                break;
            }

            DrawUI(modeLabel, mode);
        }

        private void DrawUI(string modeLabel, int mode)
        {
            label.text = $"Layer {currentOverlay + 1}/{activeOverlayModes.Length} - {modeLabel}";
            UpdateColorBarLegend(mode);
        }

        private void CreateColorBarUI()
        {
            var barTitleGO = new GameObject("ColorBarTitle");
            barTitleGO.transform.SetParent(panel.transform, false);
            colorBarTitle = barTitleGO.AddComponent<TextMeshProUGUI>();
            var barTitleImg = barTitleGO.GetComponent<Image>();
            if (barTitleImg != null) Destroy(barTitleImg);
            colorBarTitle.color = new Color(1f, 1f, 1f, 1f);
            colorBarTitle.raycastTarget = false;
            colorBarTitle.fontSize = 80f;
            colorBarTitle.alignment = TextAlignmentOptions.Left;
            colorBarTitle.textWrappingMode = TextWrappingModes.NoWrap;

            var titleRect = barTitleGO.GetComponent<RectTransform>();
            titleRect.anchorMin = new Vector2(0f, 0f);
            titleRect.anchorMax = new Vector2(0f, 0f);
            titleRect.pivot = new Vector2(0f, 0f);
            titleRect.sizeDelta = new Vector2(110f, 20f);
            titleRect.anchoredPosition = new Vector2(8f, 55f);
            titleRect.localScale = Vector3.one * 0.12f;

            var barGO = new GameObject("ColorBar");
            barGO.transform.SetParent(panel.transform, false);
            colorBarImage = barGO.AddComponent<RawImage>();
            var barRect = barGO.GetComponent<RectTransform>();
            barRect.anchorMin = new Vector2(0f, 0f);
            barRect.anchorMax = new Vector2(1f, 0f);
            barRect.pivot = new Vector2(0.5f, 0f);
            barRect.sizeDelta = new Vector2(-16f, 14f);
            barRect.anchoredPosition = new Vector2(0f, 34f);

            var lowGO = new GameObject("ColorBarLow");
            lowGO.transform.SetParent(panel.transform, false);
            colorBarLowLabel = lowGO.AddComponent<TextMeshProUGUI>();
            var lowImg = lowGO.GetComponent<Image>();
            if (lowImg != null) Destroy(lowImg);
            colorBarLowLabel.color = new Color(1f, 1f, 1f, 1f);
            colorBarLowLabel.raycastTarget = false;
            colorBarLowLabel.fontSize = 70f;
            colorBarLowLabel.alignment = TextAlignmentOptions.Left;
            colorBarLowLabel.textWrappingMode = TextWrappingModes.NoWrap;

            var lowRect = lowGO.GetComponent<RectTransform>();
            lowRect.anchorMin = new Vector2(0f, 0f);
            lowRect.anchorMax = new Vector2(0f, 0f);
            lowRect.pivot = new Vector2(0f, 0f);
            lowRect.sizeDelta = new Vector2(55f, 18f);
            lowRect.anchoredPosition = new Vector2(8f, 25f);
            lowRect.localScale = Vector3.one * 0.12f;

            var highGO = new GameObject("ColorBarHigh");
            highGO.transform.SetParent(panel.transform, false);
            colorBarHighLabel = highGO.AddComponent<TextMeshProUGUI>();
            var highImg = highGO.GetComponent<Image>();
            if (highImg != null) Destroy(highImg);
            colorBarHighLabel.color = new Color(1f, 1f, 1f, 1f);
            colorBarHighLabel.raycastTarget = false;
            colorBarHighLabel.fontSize = 70f;
            colorBarHighLabel.alignment = TextAlignmentOptions.Right;
            colorBarHighLabel.textWrappingMode = TextWrappingModes.NoWrap;

            var highRect = highGO.GetComponent<RectTransform>();
            highRect.anchorMin = new Vector2(1f, 0f);
            highRect.anchorMax = new Vector2(1f, 0f);
            highRect.pivot = new Vector2(1f, 0f);
            highRect.sizeDelta = new Vector2(55f, 18f);
            highRect.anchoredPosition = new Vector2(-8f, 25f);
            highRect.localScale = Vector3.one * 0.12f;
        }

        private void UpdateColorBarLegend(int mode)
        {
            if (colorBarImage == null || colorBarTitle == null || colorBarLowLabel == null || colorBarHighLabel == null)
                return;

            if (lastLegendMode == mode)
                return;

            lastLegendMode = mode;

            switch (mode)
            {
                case 0:
                    SetColorBarVisible(true);
                    var gasMat = galaxy.gasParticleMaterial;
                    ApplyLegend(
                        "Gas Metallicity",
                        "Low",
                        "High",
                        gasMat.GetColor("_MetalColorLow"),
                        gasMat.GetColor("_MetalColorMid")
                    );
                    break;

                case 2:
                    SetColorBarVisible(true);
                    var gasMatOnly = galaxy.gasParticleMaterial;
                    ApplyLegend(
                        "Iron Content",
                        "Low",
                        "High",
                        gasMatOnly.GetColor("_MetalColorLow"),
                        gasMatOnly.GetColor("_MetalColorMid")
                    );
                    break;

                case 4:
                    SetColorBarVisible(true);
                    var gasTempMat = galaxy.gasParticleMaterial;
                    ApplyLegend(
                        "Temperature",
                        "Cold",
                        "Hot",
                        gasTempMat.GetColor("_TempColorLow"),
                        gasTempMat.GetColor("_TempColorMid"),
                        gasTempMat.GetColor("_TempColorHigh")
                    );
                    break;

                case 6:
                    SetColorBarVisible(true);
                    var starsOnlyMat = galaxy.starParticleMaterial;
                    ApplyLegend(
                        "Age",
                        "Young",
                        "Old",
                        starsOnlyMat.GetColor("_AgeColorLow"),
                        starsOnlyMat.GetColor("_AgeColorHigh")
                    );
                    break;
            }
        }

        private void CreateTimerUI(Transform parent)
        {
            timerPanel = new GameObject("TimerPanel");
            timerPanel.transform.SetParent(parent, false);

            var img = timerPanel.AddComponent<Image>();
            img.color = PanelColor;
            img.raycastTarget = false;

            var rt = timerPanel.GetComponent<RectTransform>();
            rt.anchorMin = new Vector2(1f, 0.5f);
            rt.anchorMax = new Vector2(1f, 0.5f);
            rt.pivot = new Vector2(1f, 0.5f);
            rt.sizeDelta = new Vector2(152f, 72f);
            // Shift slightly up and right for better placement (twice the previous vertical offset)
            rt.anchoredPosition = new Vector2(-MarginX + 2f, MarginY + 40f);

            var textGO = new GameObject("TimerLabel");
            textGO.transform.SetParent(timerPanel.transform, false);
            timerLabel = textGO.AddComponent<TextMeshProUGUI>();
            var timerImg = textGO.GetComponent<Image>();
            if (timerImg != null) Destroy(timerImg);
            timerLabel.color = new Color(1f, 1f, 1f, 1f);
            timerLabel.raycastTarget = false;
            timerLabel.fontSize = 92f;
            timerLabel.alignment = TextAlignmentOptions.Center;
            timerLabel.textWrappingMode = TextWrappingModes.NoWrap;

            var tr = textGO.GetComponent<RectTransform>();
            tr.anchorMin = Vector2.zero;
            tr.anchorMax = Vector2.one;
            tr.offsetMin = new Vector2(8f, 8f);
            tr.offsetMax = new Vector2(-8f, -8f);
            tr.localScale = Vector3.one * 0.15f;
        }

        private void CreateTimeUpUI(Transform parent)
        {
            // Create a WorldSpace canvas for VR/PC compatibility (ScreenSpaceOverlay doesn't work in VR)
            timeUpCanvasGO = new GameObject("TimeUpCanvas");
            var canvas = timeUpCanvasGO.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.WorldSpace;
            canvas.worldCamera = GetXRCamera();
            canvas.planeDistance = 2.0f;
            
            var scaler = timeUpCanvasGO.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ConstantPixelSize;
            scaler.scaleFactor = 0.025f;
            timeUpCanvasGO.AddComponent<GraphicRaycaster>();

            // Create black background panel
            timeUpPanel = new GameObject("TimeUpPanel");
            timeUpPanel.transform.SetParent(timeUpCanvasGO.transform, false);

            var img = timeUpPanel.AddComponent<Image>();
            img.color = Color.black;
            img.raycastTarget = false;

            var rt = timeUpPanel.GetComponent<RectTransform>();
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.offsetMin = Vector2.zero;
            rt.offsetMax = Vector2.zero;
            rt.sizeDelta = new Vector2(1920f, 1080f);

            // Create "TIMES UP!" text
            var textGO = new GameObject("TimeUpLabel");
            textGO.transform.SetParent(timeUpPanel.transform, false);
            timeUpLabel = textGO.AddComponent<TextMeshProUGUI>();
            var timeUpImg = textGO.GetComponent<Image>();
            if (timeUpImg != null) Destroy(timeUpImg);
            timeUpLabel.color = new Color(1f, 1f, 1f, 1f);
            timeUpLabel.raycastTarget = false;
            timeUpLabel.fontSize = 60;
            timeUpLabel.alignment = TextAlignmentOptions.Center;
            timeUpLabel.textWrappingMode = TextWrappingModes.NoWrap;
            timeUpLabel.text = "Time is up!\n<size=25%>Please take off the headset for the next person :)</size>";

            var tr = textGO.GetComponent<RectTransform>();
            tr.anchorMin = Vector2.zero;
            tr.anchorMax = Vector2.one;
            tr.offsetMin = Vector2.zero;
            tr.offsetMax = Vector2.zero;
            tr.localScale = Vector3.one;

            // Position canvas in front of camera and parent to XROrigin if available
            var xrOrigin = FindAnyObjectByType<XROrigin>();
            if (xrOrigin != null)
            {
                timeUpCanvasGO.transform.SetParent(xrOrigin.transform);
                timeUpCanvasGO.transform.localPosition = new Vector3(0f, 0.6f, 2.0f);
                timeUpCanvasGO.transform.localRotation = Quaternion.identity;
            }

            timeUpCanvasGO.transform.localScale = Vector3.one * 0.01f;
            timeUpCanvasGO.SetActive(false);
        }

        private void UpdateTimer()
        {
            if (!timerExpired)
            {
                timerSecondsRemaining -= Time.deltaTime;
                if (timerSecondsRemaining <= 0f)
                {
                    timerSecondsRemaining = 0f;
                    SetTimerExpired(true);
                    Debug.Log("[Overlay] Timer reached zero.");
                }
            }

            UpdateTimerLabel();
        }

        private void UpdateTimerLabel()
        {
            if (timerLabel == null)
                return;

            int totalSeconds = Mathf.CeilToInt(timerSecondsRemaining);
            int minutes = totalSeconds / 60;
            int seconds = totalSeconds % 60;
            timerLabel.text = $"Time left: {minutes:00}:{seconds:00}";
        }

        private void ResetTimer()
        {
            if (!enableTimer)
                return;

            timerSecondsRemaining = TimerDurationSeconds;
            SetTimerExpired(false);
            UpdateTimerLabel();
            currentOverlay = 1;  // Reset overlay mode to 1 to avoid accidental mode changes while buttons are still held
            UpdateStatusText();
            Debug.Log("[Overlay] Timer reset. Overlay set to mode 1.");
        }

        private void ExecuteDelayedResetCallback()
        {
            // Reset overlay layer to 0 and position back to initial state
            currentOverlay = 0;
            UpdateStatusText();
            
            if (overlayCanvasGO != null)
            {
                overlayCanvasGO.transform.localPosition = initialCanvasPosition;
                overlayCanvasGO.transform.localRotation = initialCanvasRotation;
            }
            
            // Reset camera position and view direction
            var camera = GetXRCamera();
            if (camera != null)
            {
                var xrOrigin = FindAnyObjectByType<XROrigin>();
                if (xrOrigin != null)
                {
                    // Set XROrigin position to reset camera position
                    xrOrigin.transform.position = resetCameraPosition;
                    // Set rotation based on view direction
                    xrOrigin.transform.rotation = Quaternion.LookRotation(resetCameraViewDirection);
                }
            }
    
            Debug.Log("[Overlay] Delayed reset complete: layer reset to 1, position reset, camera positioned.");
        }

        private void SetTimerExpired(bool expired)
        {
            timerExpired = expired;

            if (timerPanel != null)
                timerPanel.SetActive(!expired && enableTimer);

            if (panel != null)
                panel.SetActive(!expired);

            if (timeUpCanvasGO != null)
                timeUpCanvasGO.SetActive(expired && enableTimer);

            // Hide all particles when times up
            if (galaxy != null)
            {
                galaxy.renderStars = !expired;
                galaxy.renderSelectedStars = !expired;
                galaxy.renderGas = !expired;
                galaxy.renderDM = !expired;
                galaxy.renderTemperature = !expired;
                galaxy.renderStarAge = !expired;
                galaxy.renderStarMetal = !expired;
                galaxy.renderStarMetalOx = !expired;
                galaxy.renderDMAge = !expired;
            }
        }

        private bool HandleResetChord()
        {
            if (!enableTimer)
            {
                wasResetChordPressed = false;
                resetThumbHoldTimer = 0f;
                return false;
            }

            if (!IsXRActive())
            {
                wasResetChordPressed = false;
                return false;
            }
            // New behavior: require both thumbstick clicks (primary2DAxisClick) held for ResetThumbHoldDuration
            bool leftThumbClick = false;
            bool rightThumbClick = false;

            var leftDevice = InputDevices.GetDeviceAtXRNode(XRNode.LeftHand);
            if (leftDevice.isValid)
                leftDevice.TryGetFeatureValue(CommonUsages.primary2DAxisClick, out leftThumbClick);

            var rightDevice = InputDevices.GetDeviceAtXRNode(XRNode.RightHand);
            if (rightDevice.isValid)
                rightDevice.TryGetFeatureValue(CommonUsages.primary2DAxisClick, out rightThumbClick);

            if (leftThumbClick && rightThumbClick)
            {
                resetThumbHoldTimer += Time.deltaTime;
                if (resetThumbHoldTimer >= ResetThumbHoldDuration)
                {
                    if (!wasResetChordPressed)
                    {
                        ResetTimer();
                        // Perform reset actions immediately (no delay)
                        ExecuteDelayedResetCallback();
                    }

                    wasResetChordPressed = true;
                    return true; // consume input while holding
                }

                // still holding but duration not reached; consume input to avoid other actions
                wasResetChordPressed = false;
                return true;
            }

            // released or not both pressed -> reset timers
            resetThumbHoldTimer = 0f;
            wasResetChordPressed = false;
            return false;
        }

        private static void ReadButtons(XRNode node, out bool primaryPressed, out bool secondaryPressed)
        {
            primaryPressed = false;
            secondaryPressed = false;

            var device = InputDevices.GetDeviceAtXRNode(node);
            if (!device.isValid)
                return;

            device.TryGetFeatureValue(CommonUsages.primaryButton, out primaryPressed);
            device.TryGetFeatureValue(CommonUsages.secondaryButton, out secondaryPressed);
        }

        private void SetColorBarVisible(bool visible)
        {
            colorBarImage.enabled = visible;
            colorBarTitle.enabled = visible;
            colorBarLowLabel.enabled = visible;
            colorBarHighLabel.enabled = visible;
        }

        private void ApplyLegend(string title, string lowLabel, string highLabel, params Color[] stops)
        {
            colorBarTitle.text = title;
            colorBarLowLabel.text = lowLabel;
            colorBarHighLabel.text = highLabel;
            colorBarImage.texture = BuildGradientTexture(stops);
        }

        private Texture2D BuildGradientTexture(params Color[] stops)
        {
            int width = 128;
            var texture = new Texture2D(width, 1, TextureFormat.RGBA32, false);
            texture.wrapMode = TextureWrapMode.Clamp;

            if (stops == null || stops.Length == 0)
            {
                stops = new[] { Color.white, Color.black };
            }

            if (stops.Length == 1)
            {
                stops = new[] { stops[0], stops[0] };
            }

            for (int i = 0; i < width; i++)
            {
                float t = i / (float)(width - 1);
                float scaled = t * (stops.Length - 1);
                int segment = Mathf.FloorToInt(scaled);
                if (segment >= stops.Length - 1)
                    segment = stops.Length - 2;

                float localT = scaled - segment;
                Color c = Color.Lerp(stops[segment], stops[segment + 1], localT);
                texture.SetPixel(i, 0, c);
            }

            texture.Apply();
            return texture;
        }

        private void HandleXRButtons()
        {
            bool primaryPressed = false;
            bool secondaryPressed = false;
            bool overlayTogglePressed = false;

            var device = InputDevices.GetDeviceAtXRNode(overlayPageNode);
            if (device.isValid)
            {
                device.TryGetFeatureValue(CommonUsages.primaryButton, out primaryPressed);
                device.TryGetFeatureValue(CommonUsages.secondaryButton, out secondaryPressed);
            }

            var overlayDevice = InputDevices.GetDeviceAtXRNode(overlayToggleNode);
            if (overlayDevice.isValid)
            {
                overlayDevice.TryGetFeatureValue(CommonUsages.primaryButton, out overlayTogglePressed);
            }

            if (overlayTogglePressed && !wasOverlayTogglePressed)
            {
                if (!alwaysShowOverlay)
                {
                    bool newState = !panel.activeSelf;
                    panel.SetActive(newState);
                    Debug.Log($"[Overlay] Toggled to {(newState ? "visible" : "hidden")}");
                }
                else
                {
                    Debug.Log("[Overlay] Toggle blocked: alwaysShowOverlay is true");
                }
            }

            if (primaryPressed && !wasPrimaryPressed)
            {
                currentOverlay = (currentOverlay + 1) % activeOverlayModes.Length;
                UpdateStatusText();
            }

            if (secondaryPressed && !wasSecondaryPressed)
            {
                currentOverlay = (currentOverlay - 1 + activeOverlayModes.Length) % activeOverlayModes.Length;
                UpdateStatusText();
            }

            wasPrimaryPressed = primaryPressed;
            wasSecondaryPressed = secondaryPressed;
            wasOverlayTogglePressed = overlayTogglePressed;
        }

        private static bool IsXRActive()
        {
            return XRSettings.enabled || XRSettings.isDeviceActive;
        }

        private static Camera GetXRCamera()
        {
            var xrManager = FindAnyObjectByType<XRInteractionManager>();
            if (xrManager != null)
            {
                Transform xrRig = xrManager.transform.parent;
                if (xrRig != null)
                {
                    foreach (Camera cam in xrRig.GetComponentsInChildren<Camera>())
                    {
                        if (cam.stereoTargetEye == StereoTargetEyeMask.None || cam.stereoTargetEye == StereoTargetEyeMask.Both)
                            return cam;
                    }
                }
            }

            return Camera.main != null ? Camera.main : (Camera.allCameras.Length > 0 ? Camera.allCameras[0] : null);
        }

        private static void LogCameraPose(Camera camera)
        {
            // If camera not provided, try to find one
            if (camera == null)
            {
                camera = Camera.main;
            }

            if (camera == null)
            {
                Debug.LogWarning("[Overlay] Could not find camera for pose logging");
                return;
            }

            Debug.Log($"[Overlay] Camera pose position={camera.transform.position.ToString("F3")}, viewDirection={camera.transform.forward.ToString("F3")}");
        }
    }
}

