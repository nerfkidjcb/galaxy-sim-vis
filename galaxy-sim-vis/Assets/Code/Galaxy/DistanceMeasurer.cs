// this works with kbm, not yet with vr controllers, left it half way for other features.
using UnityEngine;
using UnityEngine.UI;

public class DistanceMeasurer : MonoBehaviour
{
    // Galaxy data is in comoving kpc (kiloparsecs), so 1 unit = 1000 parsecs
    private const float UNITS_PER_PARSEC = 1/1000f; // I think this is what we have, todo check with Martin

    [Header("Settings")]
    public bool enableMeasure = true;

    [Header("UI")]
    public Text distanceDisplay;
    public Canvas canvas;

    [Header("Visualization")]
    public Color lineColor = Color.cyan;
    public float lineWidth = 0.1f;
    public bool showGizmo = true;

    private Vector3 pointA = Vector3.zero;
    private Vector3 pointB = Vector3.zero;
    private bool hasPointA = false;
    private bool hasPointB = false;
    private LineRenderer lineRenderer;

    void Start()
    {
        if (distanceDisplay == null && canvas != null)
        {
            Debug.LogWarning("[DistanceMeasurer] No distance display assigned. Create a Text element and assign it.");
        }

        // Create a line renderer for visualization
        GameObject lineObj = new GameObject("MeasurementLine");
        lineObj.transform.SetParent(transform);
        lineRenderer = lineObj.AddComponent<LineRenderer>();
        lineRenderer.material = new Material(Shader.Find("Sprites/Default"));
        lineRenderer.startColor = lineColor;
        lineRenderer.endColor = lineColor;
        lineRenderer.startWidth = lineWidth;
        lineRenderer.endWidth = lineWidth;
        lineRenderer.enabled = false;
    }

    void Update()
    {
        if (!enableMeasure)
            return;

        if (Input.GetMouseButtonDown(0))
        {
            HandleClick();
        }

        // Right-click to reset
        if (Input.GetMouseButtonDown(1))
        {
            Reset();
        }

        // Update line visualisation if both points are set
        if (hasPointA && hasPointB && lineRenderer != null)
        {
            lineRenderer.enabled = true;
            lineRenderer.SetPosition(0, pointA);
            lineRenderer.SetPosition(1, pointB);
        }
    }

    void HandleClick()
    {
        Ray ray = Camera.main.ScreenPointToRay(Input.mousePosition);

        if (!hasPointA)
        {
            pointA = ray.origin + ray.direction * 100f; // Default distance if no hit
            hasPointA = true;
            Debug.Log($"[DistanceMeasurer] Point A set at {pointA}");
            UpdateDisplay("Point A set. Click to set Point B.");
        }
        else if (!hasPointB)
        {
            pointB = ray.origin + ray.direction * 100f;
            hasPointB = true;
            float distanceUnits = Vector3.Distance(pointA, pointB);
            float distanceParsecs = distanceUnits / UNITS_PER_PARSEC;
            Debug.Log($"[DistanceMeasurer] Point B set. Distance: {distanceParsecs:F3} parsecs ({distanceUnits:F1} units)");
            UpdateDisplay($"Distance: {distanceParsecs:F3} pc\n({distanceUnits:F1} units)");
        }
    }

    void UpdateDisplay(string text)
    {
        if (distanceDisplay != null)
        {
            distanceDisplay.text = text;
        }
    }

    void Reset()
    {
        hasPointA = false;
        hasPointB = false;
        if (lineRenderer != null)
            lineRenderer.enabled = false;
        UpdateDisplay("Ready to measure. Left-click for Point A.");
        Debug.Log("[DistanceMeasurer] Measurement reset.");
    }

    void OnDrawGizmos()
    {
        if (!showGizmo)
            return;

        if (hasPointA)
        {
            Gizmos.color = Color.green;
            Gizmos.DrawSphere(pointA, 0.5f);
        }

        if (hasPointB)
        {
            Gizmos.color = Color.red;
            Gizmos.DrawSphere(pointB, 0.5f);
            Gizmos.color = lineColor;
            Gizmos.DrawLine(pointA, pointB);
        }
    }
}
