using UnityEngine;
using UnityEngine.EventSystems;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

namespace TerrainEditor
{
    /// <summary>
    /// RTS-style camera for a <see cref="VoxelWorld"/>. Put it on the camera.
    ///
    /// The camera orbits a focus point on the ground. The focus follows the terrain height, so the view
    /// glides over hills, and it is kept inside the world bounds.
    ///
    /// Mouse: middle drag rotates (left/right turns, up/down tilts), Shift + middle drag or right drag pans
    /// (right drag always, except during a brush stroke or right after cancelling one), scroll zooms toward the
    /// cursor, and moving the cursor near a screen edge pans when Edge Scroll is on, faster the closer it gets.
    /// Keys: WASD / arrows pan, Q / E rotate, Shift pans faster. Zoom is on the scroll wheel only (R is the
    /// placers' rotate key).
    /// </summary>
    [DisallowMultipleComponent]
    [RequireComponent(typeof(Camera))]
    public class VoxelRTSCamera : MonoBehaviour
    {
        [Tooltip("World to fly over. If empty, the first VoxelWorld in the scene is used.")]
        [SerializeField] private VoxelWorld world;

        [Tooltip("Brush whose state decides if right drag pans. If empty, the first one in the scene is used.")]
        [SerializeField] private VoxelTerrainBrush brush;

        [Header("Pan")]
        [Tooltip("Keyboard / edge pan speed at a zoom distance of 10 units (scales with zoom).")]
        [SerializeField, Min(0f)] private float panSpeed = 12f;
        [SerializeField, Min(1f)] private float fastPanMultiplier = 2.5f;
        [SerializeField] private bool edgeScroll = true;
        [Tooltip("Width of the screen border that triggers edge scrolling, as a fraction of the screen height " +
                 "(so it scales with resolution). Speed ramps from 0 at the inner border to full at the screen edge.")]
        [SerializeField, Range(0.01f, 0.25f)] private float edgeZone = 0.035f;
        [Tooltip("How the edge speed ramps up. 1 = linear, higher = slow near the inner border, fast only right at the edge.")]
        [SerializeField, Range(1f, 4f)] private float edgeRamp = 1.5f;
        [Tooltip("Let the focus point go this far past the edge of the world.")]
        [SerializeField, Min(0f)] private float boundsPadding = 4f;

        [Header("Rotate")]
        [Tooltip("Degrees per pixel of mouse drag.")]
        [SerializeField, Min(0f)] private float mouseRotateSpeed = 0.25f;
        [Tooltip("Degrees per second for Q / E.")]
        [SerializeField, Min(0f)] private float keyRotateSpeed = 90f;
        [SerializeField, Range(5f, 89f)] private float minPitch = 20f;
        [SerializeField, Range(5f, 89f)] private float maxPitch = 85f;

        [Header("Zoom")]
        [SerializeField, Min(0.1f)] private float minDistance = 4f;
        [SerializeField, Min(0.1f)] private float maxDistance = 120f;
        [Tooltip("Fraction of the distance changed per scroll notch.")]
        [SerializeField, Range(0.01f, 0.5f)] private float zoomStep = 0.15f;
        [Tooltip("Keep the point under the cursor in place while zooming.")]
        [SerializeField] private bool zoomToCursor = true;

        [Header("Terrain")]
        [Tooltip("Minimum height of the camera above the terrain below it.")]
        [SerializeField, Min(0f)] private float minClearance = 1.5f;

        [Header("Smoothing")]
        [Tooltip("Higher = snappier. 0 = no smoothing.")]
        [SerializeField, Min(0f)] private float smoothing = 12f;

        // Targets set by input; the current values ease toward them.
        private Vector3 targetFocus, focus;
        private float targetYaw, yaw;
        private float targetPitch = 55f, pitch;
        private float targetDistance = 40f, distance;

        /// <summary>The point on the ground the camera orbits (used by the sound listener).</summary>
        public Vector3 Focus => focus;
        /// <summary>Current distance from the focus to the camera.</summary>
        public float Distance => distance;
        /// <summary>Current yaw in degrees.</summary>
        public float Yaw => yaw;
        public float MinDistance => minDistance;
        public float MaxDistance => maxDistance;

        private Bounds worldBounds;
        private bool hasBounds;
        private Vector2 lastPointer;
        private Camera cam;

        private void Awake()
        {
            cam = GetComponent<Camera>();
            if (world == null) world = FindAnyObjectByType<VoxelWorld>();
            if (brush == null) brush = FindAnyObjectByType<VoxelTerrainBrush>();
        }

        private void Start()
        {
            // Start from where the camera is looking in the scene.
            Vector3 euler = transform.eulerAngles;
            targetYaw = euler.y;
            targetPitch = Mathf.Clamp(NormalizeAngle(euler.x), minPitch, maxPitch);

            UpdateBounds();
            Ray ray = new Ray(transform.position, transform.forward);
            if (RaycastWorld(ray, out Vector3 point))
                targetFocus = point;
            else if (hasBounds)
                targetFocus = worldBounds.center;
            else
                targetFocus = transform.position + transform.forward * targetDistance;

            targetDistance = Mathf.Clamp(Vector3.Distance(transform.position, targetFocus), minDistance, maxDistance);
            targetFocus.y = GroundHeight(targetFocus, targetFocus.y);

            focus = targetFocus;
            yaw = targetYaw;
            pitch = targetPitch;
            distance = targetDistance;
            ApplyTransform();
        }

        private void LateUpdate()
        {
            if (!hasBounds) UpdateBounds(); // a world generated at Start may only have meshes now

            ReadInput(out Vector2 pointer, out Vector2 move, out float rotateKeys,
                      out float scroll, out bool middleHeld, out bool rightHeld, out bool fast);

            // Scrolling over UI (e.g. the toolbar) shouldn't zoom the map.
            if (EventSystem.current != null && EventSystem.current.IsPointerOverGameObject()) scroll = 0f;

            Vector2 pointerDelta = pointer - lastPointer;
            lastPointer = pointer;
            float dt = Time.unscaledDeltaTime;
            float panScale = Mathf.Max(targetDistance, minDistance) / 10f;

            // Yaw-only axes, so panning stays level whatever the tilt.
            Quaternion yawRot = Quaternion.Euler(0f, targetYaw, 0f);
            Vector3 right = yawRot * Vector3.right;
            Vector3 forward = yawRot * Vector3.forward;

            bool brushOn = brush != null && brush.isActiveAndEnabled && brush.BrushActive;
            bool brushBusy = brushOn && (brush.StrokeActive || brush.SuppressRightDrag);
            bool dragPan = (middleHeld && fast) || (rightHeld && !brushBusy);
            bool dragRotate = middleHeld && !fast;

            // Keyboard and edge pan.
            Vector2 pan = move;
            if (edgeScroll && !middleHeld && !rightHeld && !(brushOn && (brush.StrokeActive || brush.Selecting)) && PointerInsideScreen(pointer))
            {
                float zone = Mathf.Max(1f, edgeZone * Screen.height);
                pan.x += EdgeStrength(Screen.width - pointer.x, zone) - EdgeStrength(pointer.x, zone);
                pan.y += EdgeStrength(Screen.height - pointer.y, zone) - EdgeStrength(pointer.y, zone);
            }
            pan = Vector2.ClampMagnitude(pan, 1f);
            float speed = panSpeed * panScale * (fast ? fastPanMultiplier : 1f);
            targetFocus += (right * pan.x + forward * pan.y) * (speed * dt);

            // Drag pan: the ground follows the mouse.
            if (dragPan)
            {
                float unitsPerPixel = 2f * targetDistance * Mathf.Tan(cam.fieldOfView * 0.5f * Mathf.Deg2Rad) / Screen.height;
                targetFocus -= (right * pointerDelta.x + forward * pointerDelta.y) * unitsPerPixel;
            }

            // Rotate.
            if (dragRotate)
            {
                targetYaw += pointerDelta.x * mouseRotateSpeed;
                targetPitch -= pointerDelta.y * mouseRotateSpeed;
            }
            targetYaw += rotateKeys * keyRotateSpeed * dt;
            targetPitch = Mathf.Clamp(targetPitch, minPitch, maxPitch);

            // Zoom: scroll notches.
            float zoomAmount = scroll;
            if (Mathf.Abs(zoomAmount) > 0.0001f)
            {
                float newDistance = Mathf.Clamp(targetDistance * Mathf.Pow(1f - zoomStep, zoomAmount), minDistance, maxDistance);
                if (zoomToCursor && Mathf.Abs(scroll) > 0f && PointerInsideScreen(pointer) &&
                    RaycastWorld(cam.ScreenPointToRay(pointer), out Vector3 hitPoint))
                {
                    // Move the focus toward the cursor by the same fraction the distance shrinks.
                    float t = 1f - newDistance / targetDistance;
                    Vector3 shift = (hitPoint - targetFocus) * t;
                    shift.y = 0f;
                    targetFocus += shift;
                }
                targetDistance = newDistance;
            }

            ClampFocus();
            // While a brush stroke runs the terrain changes under the cursor: keep the camera height still,
            // or raising the ground would lift the camera and feed back into the stroke.
            holdHeight = brushOn && brush.StrokeActive;
            if (!holdHeight) targetFocus.y = GroundHeight(targetFocus, targetFocus.y);

            // Ease toward the targets.
            float k = smoothing > 0f ? 1f - Mathf.Exp(-smoothing * dt) : 1f;
            focus = Vector3.Lerp(focus, targetFocus, k);
            yaw = Mathf.LerpAngle(yaw, targetYaw, k);
            pitch = Mathf.Lerp(pitch, targetPitch, k);
            distance = Mathf.Lerp(distance, targetDistance, k);

            ApplyTransform();
        }

        private bool holdHeight; // a brush stroke is running: don't follow the ground

        private void ApplyTransform()
        {
            Quaternion rot = Quaternion.Euler(pitch, yaw, 0f);
            Vector3 pos = focus - rot * Vector3.forward * distance;

            // Don't dip into a hill between the focus and the camera.
            float ground = holdHeight ? float.NegativeInfinity : GroundHeight(pos, float.NegativeInfinity);
            if (!float.IsNegativeInfinity(ground) && pos.y < ground + minClearance)
                pos.y = ground + minClearance;

            transform.SetPositionAndRotation(pos, rot);
            if (pos.y > focus.y + distance * Mathf.Sin(pitch * Mathf.Deg2Rad) + 0.01f)
                transform.LookAt(focus); // lifted over a hill: keep looking at the focus
        }

        #region World queries

        private void UpdateBounds()
        {
            hasBounds = false;
            if (world == null) return;
            foreach (VoxelTerrain block in world.Blocks)
            {
                if (block == null || !block.isActiveAndEnabled) continue;
                var r = block.GetComponent<MeshRenderer>();
                if (r == null) continue;
                if (!hasBounds) { worldBounds = r.bounds; hasBounds = true; }
                else worldBounds.Encapsulate(r.bounds);
            }
        }

        private void ClampFocus()
        {
            if (!hasBounds) return;
            Vector3 min = worldBounds.min - Vector3.one * boundsPadding;
            Vector3 max = worldBounds.max + Vector3.one * boundsPadding;
            targetFocus.x = Mathf.Clamp(targetFocus.x, min.x, max.x);
            targetFocus.z = Mathf.Clamp(targetFocus.z, min.z, max.z);
        }

        private bool RaycastWorld(Ray ray, out Vector3 point)
        {
            point = default;
            if (world == null || !world.Raycast(ray, out VoxelHit hit, out _)) return false;
            point = hit.point;
            return true;
        }

        /// <summary>Terrain surface height at the XZ of <paramref name="p"/>, or <paramref name="fallback"/>.</summary>
        private float GroundHeight(Vector3 p, float fallback)
        {
            if (world == null) return fallback;
            float top = (hasBounds ? worldBounds.max.y : world.MaxHeight * world.VoxelSize) + 10f;
            if (RaycastWorld(new Ray(new Vector3(p.x, top, p.z), Vector3.down), out Vector3 hit))
                return hit.y;
            return fallback;
        }

        #endregion

        #region Input

        /// <summary>0 at the inner border of the edge zone, rising to 1 at the screen edge.</summary>
        private float EdgeStrength(float distanceToEdge, float zone)
        {
            if (distanceToEdge >= zone) return 0f;
            float t = 1f - Mathf.Clamp01(distanceToEdge / zone);
            return Mathf.Pow(t, edgeRamp);
        }

        private static bool PointerInsideScreen(Vector2 p) =>
            Application.isFocused && p.x >= 0f && p.y >= 0f && p.x <= Screen.width && p.y <= Screen.height;

        private static void ReadInput(out Vector2 pointer, out Vector2 move, out float rotate,
                                      out float scroll, out bool middle, out bool right, out bool fast)
        {
            pointer = move = default;
            rotate = scroll = 0f;
            middle = right = fast = false;
#if ENABLE_INPUT_SYSTEM
            Keyboard kb = Keyboard.current;
            if (kb != null && !RTSTools.TypingInUI) // typing in a UI field: the keys are text
            {
                if (kb.aKey.isPressed || kb.leftArrowKey.isPressed) move.x -= 1f;
                if (kb.dKey.isPressed || kb.rightArrowKey.isPressed) move.x += 1f;
                if (kb.sKey.isPressed || kb.downArrowKey.isPressed) move.y -= 1f;
                if (kb.wKey.isPressed || kb.upArrowKey.isPressed) move.y += 1f;
                if (kb.qKey.isPressed) rotate -= 1f;
                if (kb.eKey.isPressed) rotate += 1f;
                fast = kb.leftShiftKey.isPressed || kb.rightShiftKey.isPressed;
            }
            Mouse mouse = Mouse.current;
            if (mouse != null)
            {
                pointer = mouse.position.ReadValue();
                // One notch is 120 on Windows; normalise to roughly 1 per notch.
                float raw = mouse.scroll.ReadValue().y;
                scroll = Mathf.Abs(raw) >= 10f ? raw / 120f : raw;
                middle = mouse.middleButton.isPressed;
                right = mouse.rightButton.isPressed;
            }
#else
            move = new Vector2(
                (Input.GetKey(KeyCode.D) || Input.GetKey(KeyCode.RightArrow) ? 1f : 0f) -
                (Input.GetKey(KeyCode.A) || Input.GetKey(KeyCode.LeftArrow) ? 1f : 0f),
                (Input.GetKey(KeyCode.W) || Input.GetKey(KeyCode.UpArrow) ? 1f : 0f) -
                (Input.GetKey(KeyCode.S) || Input.GetKey(KeyCode.DownArrow) ? 1f : 0f));
            rotate = (Input.GetKey(KeyCode.E) ? 1f : 0f) - (Input.GetKey(KeyCode.Q) ? 1f : 0f);
            fast = Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift);
            pointer = Input.mousePosition;
            scroll = Input.mouseScrollDelta.y;
            middle = Input.GetMouseButton(2);
            right = Input.GetMouseButton(1);
#endif
        }

        private static float NormalizeAngle(float a) => a > 180f ? a - 360f : a;

        #endregion

        private void OnValidate()
        {
            if (maxPitch < minPitch) maxPitch = minPitch;
            if (maxDistance < minDistance) maxDistance = minDistance;
        }
    }
}
