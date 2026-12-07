using System.Collections.Generic;
using UnityEngine;
using UnityEngine.XR.ARFoundation;
using UnityEngine.XR.ARSubsystems;
using TMPro;

/// <summary>
/// Listens for touch events and performs an AR raycast from the screen touch point.
/// AR raycasts will only hit detected trackables like feature points and planes.
///
/// If a raycast hits a trackable, the <see cref="pointPrefab"/> is instantiated
/// and moved to the hit position. Then, the <see cref="linePrefab"/> is instantiated,
/// scaled and placed between the last two points added on screen. The <see cref="textPrefab"/>
/// is also instantiated above the <see cref="linePrefab"/> to show the distance between the
/// last two points. The total distance is displayed on a canvas.
/// </summary>
[RequireComponent(typeof(ARRaycastManager))]
public class MeasureDistances : MonoBehaviour
{
    /// <summary>
    /// The object instantiated as a result of a successful raycast intersection with a plane.
    /// </summary>
    public GameObject spawnedObject { get; private set; }

    /// <summary>
    /// The first-person camera being used to render the passthrough camera image (i.e. AR
    /// background).
    /// </summary>
    public Camera FirstPersonCamera;

    /// <summary>
    /// A prefab to place when a raycast from a user touch hits a plane.
    /// </summary>
    public GameObject pointPrefab;

    /// <summary>
    /// A prefab to place to unite two adiacent points.
    /// </summary>
    public GameObject linePrefab;

    /// <summary>
    /// A prefab to place to display the distance between two adiacent points.
    /// </summary>
    public TMP_Text textPrefab;

    /// <summary>
    /// The canvas needed to display text on screen.
    /// </summary>
    public Canvas parent;

    /// <summary>
    /// A list of all added points on screen.
    /// </summary>
    public List<GameObject> points = new List<GameObject>();

    /// <summary>
    /// A list of distances of adiacent points on screen.
    /// </summary>
    public List<TMP_Text> distances = new List<TMP_Text>();

    /// <summary>
    /// The total distance of all points on screen.
    /// </summary>
    public TMP_Text totalDistance;
    float distanceSum = 0;

    /// <summary>
    /// A list of all lines on screen; lines[i] unites points[i] and points[i + 1].
    /// </summary>
    public List<GameObject> lines = new List<GameObject>();

    /// <summary>
    /// The point (cube) currently selected and dragged by the user, or null.
    /// </summary>
    GameObject m_SelectedPoint;

    /// <summary>
    /// The plane the selected point is dragged along: it passes through the point
    /// and is parallel to the AR plane the point was placed on.
    /// </summary>
    Plane m_DragPlane;

    /// <summary>
    /// Offset between the point's position and the spot on the drag plane under the finger
    /// when the drag started, so the cube does not jump to the finger.
    /// </summary>
    Vector3 m_DragOffset;

    void Awake()
    {
        m_RaycastManager = GetComponent<ARRaycastManager>();
    }

    void Update()
    {
        /* The distance between two points needs to always be placed near the two points.
         * If we move the phone screen the text will also move (the text is fixed on canvas
         * and the canvas always follows the phone screen),
         * so we need to update the position on screen for each distance displayed.
         */
        for (int i = 0; i < distances.Count; i++)
        {
            /* TODO 2.3 Update text position - SOLVE THIS AFTER TESTING 2.1 - 2.2 AND NOTICE THE DIFFERENCES */
            var center = (points[i].transform.position + points[i + 1].transform.position) * 0.5f;
            distances[i].transform.position = Camera.main.WorldToScreenPoint(center);
        }

        if (Input.touchCount < 1)
            return;

        Touch touch = Input.GetTouch(0);
        switch (touch.phase)
        {
            case TouchPhase.Began:
                /* First try to select an existing cube; only place a new point if no cube was touched */
                if (!TrySelectPoint(touch.position))
                    PlacePoint(touch.position);
                break;

            case TouchPhase.Moved:
            case TouchPhase.Stationary:
                if (m_SelectedPoint != null)
                    DragSelectedPoint(touch.position);
                break;

            case TouchPhase.Ended:
            case TouchPhase.Canceled:
                if (m_SelectedPoint != null)
                    ReleaseSelectedPoint();
                break;
        }
    }

    /// <summary>
    /// Performs a normal (physics) raycast from the touch position. If it hits one of the
    /// placed points, that point becomes the selected one.
    /// </summary>
    bool TrySelectPoint(Vector2 touchPosition)
    {
        Ray ray = FirstPersonCamera.ScreenPointToRay(touchPosition);
        if (!Physics.Raycast(ray, out RaycastHit hit))
            return false;

        /* The collider lives on a child of the prefab, so look for the point that owns it */
        int index = points.FindIndex(p => hit.transform.IsChildOf(p.transform));
        if (index < 0)
            return false;

        m_SelectedPoint = points[index];

        /* The drag plane passes through the cube and is parallel to the AR plane it sits on */
        m_DragPlane = new Plane(m_SelectedPoint.transform.up, m_SelectedPoint.transform.position);
        m_DragOffset = m_DragPlane.Raycast(ray, out float enter)
            ? m_SelectedPoint.transform.position - ray.GetPoint(enter)
            : Vector3.zero;

        /* Anchored lines get their pose overwritten by AR Foundation, so un-anchor the lines
         * attached to the selected point while it is being moved.
         */
        foreach (var line in LinesOfPoint(index))
        {
            var anchor = line.GetComponent<ARAnchor>();
            if (anchor != null)
                Destroy(anchor);
        }

        return true;
    }

    /// <summary>
    /// Raycasts on the drag plane and moves the selected point to the spot under the finger,
    /// then recomputes the lines and distances attached to it.
    /// </summary>
    void DragSelectedPoint(Vector2 touchPosition)
    {
        Ray ray = FirstPersonCamera.ScreenPointToRay(touchPosition);
        if (!m_DragPlane.Raycast(ray, out float enter))
            return;

        m_SelectedPoint.transform.position = ray.GetPoint(enter) + m_DragOffset;

        int index = points.IndexOf(m_SelectedPoint);
        if (index > 0)
            UpdateSegment(index - 1);
        if (index < lines.Count)
            UpdateSegment(index);
        UpdateTotalDistance();
    }

    /// <summary>
    /// Deselects the point and anchors its lines again at their new pose.
    /// </summary>
    void ReleaseSelectedPoint()
    {
        int index = points.IndexOf(m_SelectedPoint);
        foreach (var line in LinesOfPoint(index))
        {
            if (line.GetComponent<ARAnchor>() == null)
                line.AddComponent<ARAnchor>();
        }
        m_SelectedPoint = null;
    }

    /// <summary>
    /// The lines that touch points[index]: lines[index - 1] and lines[index], if they exist.
    /// </summary>
    IEnumerable<GameObject> LinesOfPoint(int index)
    {
        if (index > 0)
            yield return lines[index - 1];
        if (index >= 0 && index < lines.Count)
            yield return lines[index];
    }

    /// <summary>
    /// Performs an AR raycast from the touch position and, if it hits a plane, places a new
    /// point there and unites it with the previous one.
    /// </summary>
    void PlacePoint(Vector2 touchPosition)
    {
        if (m_RaycastManager.Raycast(touchPosition, s_Hits, TrackableType.PlaneWithinPolygon))
        {
            /* Raycast hits are sorted by distance, so the first one
             * will be the closest hit.
             */
            var hitPose = s_Hits[0].pose;
            spawnedObject = Instantiate(pointPrefab, hitPose.position, hitPose.rotation);

            /* Add a point to the list of points */
            points.Add(spawnedObject);

            /* If there is more than one point on screen, we can compute the distance */
            if (points.Count > 1)
            {
                /* Draw a line between the last two added points */
                /* TODO 1.1 Instantiate linePrefab */
                GameObject line = Instantiate(linePrefab);

                /* The line uses the same prefab as the points: disable its colliders so the
                 * selection raycast only ever hits the cubes.
                 */
                foreach (var col in line.GetComponentsInChildren<Collider>())
                    col.enabled = false;

                lines.Add(line);

                /* Show on each line the distance */
                /* Instantiate textPrefab */
                TMP_Text partialDistance = Instantiate(textPrefab);
                /* Set the canvas as parent so that the text is displayed on screen */
                partialDistance.transform.SetParent(parent.transform);
                /* TODO 2.2 Add the distance to our distances list */
                distances.Add(partialDistance);

                /* TODO 1.2 - 1.4, 2.1 Place, orient and scale the line and compute its distance */
                UpdateSegment(lines.Count - 1);

                /* TODO 1.5 Add an anchor to the line - SOLVE THIS AFTER TESTING 1.1 - 1.4 AND NOTICE THE DIFFERENCES */
                line.AddComponent<ARAnchor>();

                /* TODO 3 Update the total distance */
                UpdateTotalDistance();
            }
        }
    }

    /// <summary>
    /// Places, orients and scales lines[i] between points[i] and points[i + 1],
    /// and updates the text showing their distance.
    /// </summary>
    void UpdateSegment(int i)
    {
        Vector3 a = points[i].transform.position;
        Vector3 b = points[i + 1].transform.position;
        GameObject line = lines[i];

        /* TODO 1.2 Set the position at half the distance between the two points */
        line.transform.position = (a + b) / 2.0f;
        /* TODO 1.3 Set rotation: use LookAt function to make the line oriented between the two points */
        line.transform.LookAt(b, points[i + 1].transform.up);
        /* TODO 2.1 Compute the distance between the two points */
        float distance = Vector3.Distance(a, b);
        /* TODO 1.4 Set scale: two fixed numbers on ox and oy axis, the distance between the two points on oz axis */
        line.transform.localScale = new Vector3(0.5f, 0.5f, 20.0f * distance); /* !0.5 can be changed to whatever value we want
                                                                    * !In order to correctly, set the oz axis pay attention
                                                                    * to the structure of the used prefab
                                                                    */

        distances[i].text = distance.ToString();
        distances[i].transform.position = Camera.main.WorldToScreenPoint(line.transform.position);
    }

    /// <summary>
    /// Recomputes the total distance from scratch, so it stays correct after a point is moved.
    /// </summary>
    void UpdateTotalDistance()
    {
        distanceSum = 0;
        for (int i = 0; i < lines.Count; i++)
            distanceSum += Vector3.Distance(points[i].transform.position, points[i + 1].transform.position);
        totalDistance.text = $"Total distance: {distanceSum}\n";
    }

    static List<ARRaycastHit> s_Hits = new List<ARRaycastHit>();

    ARRaycastManager m_RaycastManager;
}
