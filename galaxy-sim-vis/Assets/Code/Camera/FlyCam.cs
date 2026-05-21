using UnityEngine;
using UnityEngine.XR;

public class FlyCam : MonoBehaviour
{
    [Header("Movement")]
    public float moveSpeed;
    public float mediumSprintMultiplier = 1000000f;   // Shift: 10000x
    public float bigSprintMultiplier = 100000000f;  // Q: 100,000,000x (1000x faster)

    [Header("Render Distance")]
    public float farClipPlane = 1000000f;

    [Header("Mouse Look")]
    public float lookSensitivity = 2f;
    public float clampAngle = 85f;

    [Header("Position Limits")]
    public bool enablePositionLimit = false;
    public Vector3 positionLimitCenter = new Vector3(2491.826f, 807.833f, 754.296f);
    public float positionLimitRadius = 5000f;

    [Header("XR Controls")]
    public bool enableXRControls = true;
    public float turnSpeedDegrees = 60f;
    public float verticalMoveSpeed = 2f;
    public XRNode moveNode = XRNode.LeftHand;
    public XRNode turnNode = XRNode.RightHand;

    float rotX; // rotation around the x-axis
    float rotY; // rotation around the y-axis

    void Start()
    {
        if (!IsXRActive())
        {
            // Lock cursor to screen center
            Cursor.lockState = CursorLockMode.Locked;
            Cursor.visible = false;
        }

        // Set far clipping plane to render distant galaxy data
        if (Camera.main != null)
            Camera.main.farClipPlane = farClipPlane;

        Vector3 rot = transform.localRotation.eulerAngles;
        rotY = rot.y;
        rotX = rot.x;
    }

    void Update()
    {
        if (IsXRActive() && enableXRControls)
        {
            HandleXRMovement();
        }
        else
        {
            HandleDesktopMovement();
        }
    }

    void HandleDesktopMovement()
    {
        // ----- Reset camera position -----
        if (Input.GetKeyDown(KeyCode.R) && Input.GetKey(KeyCode.LeftControl))
        {
            // Reset to Overlay's saved position/view
            transform.position = new Vector3(2491.826f, 807.833f, 754.296f);
            transform.rotation = Quaternion.LookRotation(new Vector3(0.444f, 0.018f, 0.896f));
            rotX = transform.localRotation.eulerAngles.x;
            rotY = transform.localRotation.eulerAngles.y;
            Debug.Log("[FlyCam] Camera reset to saved overlay position/view");
        }

        // ----- Mouse look -----
        float mouseX = Input.GetAxis("Mouse X");
        float mouseY = Input.GetAxis("Mouse Y");

        rotY += mouseX * lookSensitivity;
        rotX -= mouseY * lookSensitivity;
        rotX = Mathf.Clamp(rotX, -clampAngle, clampAngle);

        transform.rotation = Quaternion.Euler(rotX, rotY, 0f);

        // ----- Movement -----
        float moveSpeedThisFrame = moveSpeed * Time.deltaTime;
        if (Input.GetKey(KeyCode.Q))
            moveSpeedThisFrame *= bigSprintMultiplier;
        else if (Input.GetKey(KeyCode.LeftShift))
            moveSpeedThisFrame *= mediumSprintMultiplier;

        Vector3 move = new Vector3(
            Input.GetAxis("Horizontal"),  // A/D or Left/Right
            0,
            Input.GetAxis("Vertical")     // W/S or Up/Down
        );

        transform.Translate(move * moveSpeedThisFrame);
        
        // Apply position limit
        ClampCameraPosition();
    }

    void HandleXRMovement()
    {
        var moveDevice = InputDevices.GetDeviceAtXRNode(moveNode);
        var turnDevice = InputDevices.GetDeviceAtXRNode(turnNode);

        Vector2 moveAxis = Vector2.zero;
        if (moveDevice.isValid)
            moveDevice.TryGetFeatureValue(CommonUsages.primary2DAxis, out moveAxis);

        Vector2 turnAxis = Vector2.zero;
        if (turnDevice.isValid)
            turnDevice.TryGetFeatureValue(CommonUsages.primary2DAxis, out turnAxis);

        bool mediumSprint = false;
        bool bigSprint = false;
        bool resetCamera = false;
        if (moveDevice.isValid)
        {
            moveDevice.TryGetFeatureValue(CommonUsages.triggerButton, out mediumSprint);
            moveDevice.TryGetFeatureValue(CommonUsages.gripButton, out bigSprint);
            moveDevice.TryGetFeatureValue(CommonUsages.secondaryButton, out resetCamera);
        }

        // ----- Reset camera position -----
        if (resetCamera)
        {
            // Reset to Overlay's saved position/view
            transform.position = new Vector3(2491.826f, 807.833f, 754.296f);
            transform.rotation = Quaternion.LookRotation(new Vector3(0.444f, 0.018f, 0.896f));
            rotX = transform.localRotation.eulerAngles.x;
            rotY = transform.localRotation.eulerAngles.y;
            Debug.Log("[FlyCam] Camera reset to saved overlay position/view");
        }

        float moveSpeedThisFrame = moveSpeed * Time.deltaTime;
        if (bigSprint)
            moveSpeedThisFrame *= bigSprintMultiplier;
        else if (mediumSprint)
            moveSpeedThisFrame *= mediumSprintMultiplier;

        var cam = Camera.main;
        Vector3 forward = transform.forward;
        Vector3 right = transform.right;

        if (cam != null)
        {
            forward = cam.transform.forward.normalized;
            right = cam.transform.right.normalized;
        }

        Vector3 move = (right * moveAxis.x + forward * moveAxis.y) * moveSpeedThisFrame;
        transform.position += move;
        
        // Apply position limit
        ClampCameraPosition();

        // Right stick: look left/right (yaw) and up/down (pitch)
        if (Mathf.Abs(turnAxis.x) > 0.1f)
        {
            transform.Rotate(0, turnAxis.x * turnSpeedDegrees * Time.deltaTime, 0, Space.World);
        }

        if (Mathf.Abs(turnAxis.y) > 0.1f)
        {
            transform.Rotate(-turnAxis.y * turnSpeedDegrees * Time.deltaTime, 0, 0, Space.Self);
        }
    }

    static bool IsXRActive()
    {
        return XRSettings.enabled || XRSettings.isDeviceActive;
    }

    void ClampCameraPosition()
    {
        if (!enablePositionLimit)
        {   
            // if this isnt working, check the samplescene.unity file if overwriting this
            return;
        }

        // Clamp position to stay within a sphere
        Vector3 relativePos = transform.position - positionLimitCenter;
        float distance = relativePos.magnitude;
        float tempFix = 5000f;
        if (distance > positionLimitRadius + tempFix)
        {
            // Move position back to sphere surface
            Vector3 direction = relativePos.normalized;
            transform.position = positionLimitCenter + direction * (positionLimitRadius + tempFix);
        }
    }
}
