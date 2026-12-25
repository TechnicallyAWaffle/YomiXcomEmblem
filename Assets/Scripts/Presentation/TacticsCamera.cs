using UnityEngine;

namespace TacticsGame.Presentation
{
    /// <summary>
    /// Orbit-style tactics camera around a focus point on the ground.
    ///   WASD / arrows: pan    Middle-drag: pan    Right-drag: rotate (and tilt)    Scroll: zoom    Q / E: rotate
    ///   (GameInput.Camera: rebindable; a gamepad pans with the left stick, turns with the shoulders or right stick, zooms with it)
    /// FocusOn glides to a point and restores the starting rotation (used when a unit is ready for orders). Everything is
    /// eased except key and stick pans: input moves a target view and the camera SmoothDamps toward it (a key pan moves
    /// both, so it answers at once); the glide follows FocusCurve.
    /// Runs on unscaled time, so it keeps working while the world is frozen waiting for orders.
    /// Starts from wherever it is placed in the scene. Lives on the TacticalCam CinemachineCamera; the brain on the
    /// main camera blends between it and InteractionCamera's cinematic shots.
    /// </summary>
    public class TacticsCamera : MonoBehaviour
    {
        public float PanSpeed = 14f;            // m/s at the reference distance; scales with zoom
        public float DragPanSensitivity = 1.5f;
        public float ZoomStep = 0.12f;          // fraction of distance per scroll notch
        [Tooltip("Gamepad zoom: notches a second with the right stick all the way.")] public float ZoomStickRate = 6f;
        public float MinDistance = 6f;
        public float MaxDistance = 50f;
        public float RotateSpeed = 90f;         // degrees/s
        [Tooltip("Degrees per pixel of right-drag.")]
        public float DragRotateSensitivity = 0.25f;
        public float MinPitch = 20f;
        public float MaxPitch = 85f;
        [Tooltip("Seconds FocusOn takes to glide to its target.")]
        public float FocusTime = 0.45f;
        [Tooltip("Easing of the FocusOn glide (0..1 over FocusTime).")]
        public AnimationCurve FocusCurve = AnimationCurve.EaseInOut(0f, 0f, 1f, 1f);
        [Tooltip("Seconds the view takes to catch up with drag pans, zooms and turns (SmoothDamp easing; WASD / stick pans aren't eased). 0 = immediate.")]
        public float SmoothTime = 0.12f;
        [Tooltip("Ground area the focus point is kept inside (XZ).")]
        public Vector2 BoundsMin = new Vector2(-20f, -25f);
        public Vector2 BoundsMax = new Vector2(20f, 25f);
        [Tooltip("Turned off while a cinematic shot (InteractionCamera) has the view.")]
        public bool InputEnabled = true;

        /// <summary>True once the current (or last) right-button press moved far enough to count as a rotate drag,
        /// so UI can tell a right-click (go back) from a right-drag (rotate).</summary>
        public bool RightDragged { get; private set; }
        /// <summary>How much the player has moved the view by hand so far (the tutorial watches these): metres panned, degrees
        /// rotated, scroll notches zoomed. Gliding to a unit (FocusOn) does not count.</summary>
        public float PannedByInput { get; private set; }
        public float RotatedByInput { get; private set; }
        public float ZoomedByInput { get; private set; }

        private const float ReferenceDistance = 20f;
        private const float ClickSlop = 6f;     // pixels a right-press may wander and still be a click

        private Vector3 focus;
        private float distance;
        private float yaw;
        private float pitch;
        private float homeYaw, homePitch;
        private Vector3 lastMouse;
        private Vector3 rightPressAt;

        // What is on screen: eases toward focus/distance/yaw/pitch above, which input and FocusOn set directly.
        private Vector3 shownFocus, focusVelocity;
        private float shownDistance, shownYaw, shownPitch, distanceVelocity, yawVelocity, pitchVelocity;

        // FocusOn glide ('glideLocked': the player's camera input waits until it has arrived and settled)
        private bool gliding, glideLocked;
        private float glideT;
        private Vector3 glideFromFocus, glideToFocus;
        private float glideFromYaw, glideToYaw, glideFromPitch, glideToPitch;
        private bool glideZooms;   // the glide sets the zoom too (GlideTo); else it stays the player's
        private float glideFromDistance, glideToDistance;

        /// <summary>Where the camera looks from: the point it is centred on, how far off, and its turn and tilt.</summary>
        public struct Pose { public Vector3 Focus; public float Distance, Yaw, Pitch; }

        /// <summary>Is it still on its way to a point it was sent to (FocusOn)?</summary>
        public bool Gliding { get { return gliding; } }

        /// <summary>The view the camera is in, or on its way to.</summary>
        public Pose Target
        {
            get
            {
                return gliding
                    ? new Pose { Focus = glideToFocus, Distance = glideZooms ? glideToDistance : distance, Yaw = glideToYaw, Pitch = glideToPitch }
                    : new Pose { Focus = focus, Distance = distance, Yaw = yaw, Pitch = pitch };
            }
        }

        // ------------------------------------------------------------------ shots laid over the player's view

        private object shotOwner;            // whose shot is laid over the view (null: none, or one easing out)
        private Pose shotPose;               // where it wants the camera this frame
        private float shotWeight;            // 0 = the player's view, 1 = the shot's
        private float shotBlendIn = 0.4f, shotBlendOut = 0.5f;
        private bool shotCancelled;          // the player touched the camera: the shot gives way

        /// <summary>
        /// Lay 'owner''s shot over the player's view: the camera blends to 'pose' over 'blendSeconds' (real time) and goes
        /// wherever the owner keeps setting it (call every frame to move it). The player's own view carries on underneath
        /// (FocusOn still moves it), and the camera blends back to it on EndShot. Pitch and distance aren't held to the
        /// player's limits. Camera input while a shot holds gives it up (ShotHeld turns false), unless 'locked': then the controls wait.
        /// </summary>
        public void Shot(object owner, Pose pose, float blendSeconds = 0.4f, bool locked = false)
        {
            if (owner == null) return;
            if (shotOwner != owner) { shotCancelled = false; shotBlendIn = Mathf.Max(0.01f, blendSeconds); }
            if (locked) shotCancelled = false;   // a locked shot isn't given up
            shotOwner = owner;
            shotPose = pose;
            shotLocked = locked;
        }
        private bool shotLocked;

        /// <summary>'owner''s shot is over: the camera blends back to the player's view over 'blendSeconds'.</summary>
        public void EndShot(object owner, float blendSeconds = 0.5f)
        {
            if (owner == null || shotOwner != owner) return;
            shotOwner = null;
            shotBlendOut = Mathf.Max(0.01f, blendSeconds);
        }

        /// <summary>Is 'owner''s shot still on (not ended, and not given up to the player's camera input)?</summary>
        public bool ShotHeld(object owner) { return owner != null && shotOwner == owner && !shotCancelled; }

        /// <summary>The player's view's facing (degrees about the vertical), under any shot: a shot can keep to it.</summary>
        public float ShownYaw { get { return shownYaw; } }
        /// <summary>The view the player's camera shows (under any shot).</summary>
        public Pose Shown { get { return new Pose { Focus = shownFocus, Distance = shownDistance, Yaw = shownYaw, Pitch = shownPitch }; } }

        /// <summary>Glide to 'pose', zoom and all. The player's camera controls are ignored until it is there.</summary>
        public void GlideTo(Pose pose)
        {
            StartGlide(pose.Focus, pose.Yaw, pose.Pitch, true);
            glideZooms = true;
            glideFromDistance = distance;
            glideToDistance = pose.Distance;
        }

        private void StartGlide(Vector3 toFocus, float toYaw, float toPitch, bool locked)
        {
            gliding = true;
            glideLocked = locked;
            glideZooms = false;
            glideT = 0f;
            glideFromFocus = focus;
            glideToFocus = toFocus;
            glideFromYaw = yaw;
            glideToYaw = toYaw;
            glideFromPitch = pitch;
            glideToPitch = toPitch;
        }

        private void Start()
        {
            Vector3 euler = transform.rotation.eulerAngles;
            pitch = homePitch = euler.x;
            yaw = homeYaw = euler.y;
            Vector3 fwd = transform.forward;
            // Focus where the view ray meets the ground plane (y = 0); fall back to a point ahead if looking level.
            float t = fwd.y < -0.01f ? -transform.position.y / fwd.y : ReferenceDistance;
            focus = transform.position + fwd * t;
            focus.y = 0f;
            distance = Mathf.Clamp(t, MinDistance, MaxDistance);
            lastMouse = GameInput.PointerPosition;
            Apply(true);
        }

        /// <summary>Glide to center 'point', keeping the current rotation and zoom (resetRotation: back to the starting
        /// rotation too). Any camera input cancels it, unless 'locked': then the player's camera controls are ignored until
        /// the point is centred on screen (a unit ready for orders: PlayerOrdersUI).</summary>
        public void FocusOn(Vector3 point, bool resetRotation = false, bool locked = false)
        {
            // The point's height counts: a unit on raised ground is centred, not the ground below it.
            StartGlide(new Vector3(Mathf.Clamp(point.x, BoundsMin.x, BoundsMax.x), point.y, Mathf.Clamp(point.z, BoundsMin.y, BoundsMax.y)),
                resetRotation ? yaw + Mathf.DeltaAngle(yaw, homeYaw) : yaw,   // the short way round
                resetRotation ? homePitch : pitch, locked);
        }

        private void LateUpdate()
        {
            // The glide runs even while a cinematic has the view, so the camera is in place when it hands back.
            if (gliding)
            {
                glideT = Mathf.Min(1f, glideT + Time.unscaledDeltaTime / Mathf.Max(0.01f, FocusTime));
                float s = FocusCurve != null && FocusCurve.length > 0 ? FocusCurve.Evaluate(glideT) : Mathf.SmoothStep(0f, 1f, glideT);
                focus = Vector3.Lerp(glideFromFocus, glideToFocus, s);
                yaw = Mathf.Lerp(glideFromYaw, glideToYaw, s);
                pitch = Mathf.Lerp(glideFromPitch, glideToPitch, s);
                if (glideZooms) distance = Mathf.Lerp(glideFromDistance, glideToDistance, s);
                if (glideT >= 1f) gliding = false;
            }
            // A locked glide holds the controls until the view has settled on its point (the smoothing has caught up too).
            if (glideLocked && !gliding && (shownFocus - focus).magnitude < 0.05f && Mathf.Abs(Mathf.DeltaAngle(shownYaw, yaw)) < 0.5f) glideLocked = false;
            bool held = glideLocked;
            bool shotOn = shotOwner != null && !shotCancelled;
            shotWeight = Mathf.MoveTowards(shotWeight, shotOn ? 1f : 0f, Time.unscaledDeltaTime / (shotOn ? shotBlendIn : shotBlendOut));
            if (shotOn && shotLocked) held = true;   // a locked shot (the clock stopped for it) keeps the controls

            if (!InputEnabled || held) { lastMouse = GameInput.PointerPosition; Apply(); return; }
            float dt = Time.unscaledDeltaTime;
            Quaternion flat = Quaternion.Euler(0f, yaw, 0f);
            Vector3 forward = flat * Vector3.forward;
            Vector3 right = flat * Vector3.right;
            float zoomScale = distance / ReferenceDistance;
            bool input = false;

            var controls = GameInput.Camera;
            Vector2 keys = controls.Pan.ReadValue<Vector2>();   // keys or a stick
            if (keys.sqrMagnitude > 1f) keys.Normalize();
            if (keys.sqrMagnitude > 0f) input = true;
            // Key and stick pans aren't eased: the shown view moves with the target, so the view answers at once. (What is
            // still easing, a drag or a zoom, carries on.)
            Vector3 beforeKeys = focus;
            focus += (right * keys.x + forward * keys.y) * PanSpeed * zoomScale * dt;
            focus.x = Mathf.Clamp(focus.x, BoundsMin.x, BoundsMax.x);
            focus.z = Mathf.Clamp(focus.z, BoundsMin.y, BoundsMax.y);
            shownFocus += focus - beforeKeys;
            PannedByInput += keys.magnitude * PanSpeed * zoomScale * dt;

            Vector3 mouse = GameInput.PointerPosition;
            Vector3 delta = mouse - lastMouse;
            if (controls.DragPan.IsPressed())
            {
                float metersPerPixel = DragPanSensitivity * distance / Mathf.Max(1f, Screen.height);
                focus -= (right * delta.x + forward * delta.y) * metersPerPixel;
                PannedByInput += ((Vector2)delta).magnitude * metersPerPixel;
                input = true;
            }

            if (controls.DragRotate.WasPressedThisFrame()) { rightPressAt = mouse; RightDragged = false; }
            if (controls.DragRotate.IsPressed())
            {
                if (!RightDragged && (mouse - rightPressAt).magnitude > ClickSlop) RightDragged = true;
                if (RightDragged)
                {
                    yaw += delta.x * DragRotateSensitivity;
                    RotatedByInput += (Mathf.Abs(delta.x) + Mathf.Abs(delta.y)) * DragRotateSensitivity;
                    pitch = Mathf.Clamp(pitch - delta.y * DragRotateSensitivity, MinPitch, MaxPitch);
                    input = true;
                }
            }
            lastMouse = mouse;

            float scroll = controls.Zoom.ReadValue<float>() + controls.ZoomStick.ReadValue<float>() * ZoomStickRate * dt;   // notches
            if (Mathf.Abs(scroll) > 0.01f) { distance = Mathf.Clamp(distance * (1f - scroll * ZoomStep), MinDistance, MaxDistance); ZoomedByInput += Mathf.Abs(scroll); }

            float turn = controls.Rotate.ReadValue<float>();   // Q / E, shoulders or the right stick
            if (Mathf.Abs(turn) > 0.01f) { yaw += RotateSpeed * turn * dt; RotatedByInput += RotateSpeed * Mathf.Abs(turn) * dt; input = true; }
            if (input) gliding = false;   // the player took over
            if ((input || Mathf.Abs(scroll) > 0.01f) && shotOn) shotCancelled = true;   // and a shot gives way to them

            focus.x = Mathf.Clamp(focus.x, BoundsMin.x, BoundsMax.x);
            focus.z = Mathf.Clamp(focus.z, BoundsMin.y, BoundsMax.y);
            Apply();
        }

        /// <summary>Ease the shown view toward the target view (or jump straight there) and place the camera.</summary>
        private void Apply(bool snap = false)
        {
            float dt = Time.unscaledDeltaTime;
            if (snap || SmoothTime <= 0f)
            {
                shownFocus = focus; shownDistance = distance; shownYaw = yaw; shownPitch = pitch;
                focusVelocity = Vector3.zero; distanceVelocity = yawVelocity = pitchVelocity = 0f;
            }
            else
            {
                shownFocus = Vector3.SmoothDamp(shownFocus, focus, ref focusVelocity, SmoothTime, Mathf.Infinity, dt);
                shownDistance = Mathf.SmoothDamp(shownDistance, distance, ref distanceVelocity, SmoothTime, Mathf.Infinity, dt);
                shownYaw = Mathf.SmoothDamp(shownYaw, yaw, ref yawVelocity, SmoothTime, Mathf.Infinity, dt);
                shownPitch = Mathf.SmoothDamp(shownPitch, pitch, ref pitchVelocity, SmoothTime, Mathf.Infinity, dt);
            }
            Vector3 f = shownFocus; float dist = shownDistance, y = shownYaw, p = shownPitch;
            if (shotWeight > 0f)   // a shot laid over the view (Shot)
            {
                float w = Mathf.SmoothStep(0f, 1f, shotWeight);
                f = Vector3.Lerp(f, shotPose.Focus, w);
                dist = Mathf.Lerp(dist, shotPose.Distance, w);
                y = Mathf.LerpAngle(y, shotPose.Yaw, w);
                p = Mathf.LerpAngle(p, shotPose.Pitch, w);
            }
            transform.rotation = Quaternion.Euler(p, y, 0f);
            transform.position = f - transform.forward * dist;
        }
    }
}
