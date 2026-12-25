using System.Collections.Generic;
using TacticsGame.Core;
using Unity.Cinemachine;
using UnityEngine;
using EventType = TacticsGame.Core.EventType;

namespace TacticsGame.Presentation
{
    /// <summary>
    /// An execution (ExecutionSystem) as the player watches it. As it is set off time slows down and the camera looks past the unit that
    /// opens it at the enemy, both in the picture, until that unit's part starts and the clock picks up again. As each unit's part starts the camera cuts to a low angle up close on
    /// it and the enemy, and stays with them, side on; the clock keeps its pace. From the FINISHER's part to the end, Focused View
    /// darkens the world around everyone still alive. Afterwards the view goes back to the player's. The camera's part is for live play
    /// only (InteractionCamera films replays).
    /// </summary>
    public class ExecutionCamera : MonoBehaviour, IBattleBound
    {
        /// <summary>Wired by the composition root (BattleScene).</summary>
        public void Bind(BattleServices s)
        {
            Director = s.Director;
            rig = s.CameraRig;
            focus = s.Focus;
            hud = s.Hud;
        }

        public PlaybackDirector Director;

        [Header("The shot")]
        [Tooltip("The camera's closest and farthest distance: as near as the two units let it.")]
        public float NearDistance = 3.8f;
        public float FarDistance = 9.5f;
        [Tooltip("Metres it stands back for each metre between the two units.")]
        public float DistancePerMetre = 0.6f;
        [Tooltip("The shot's middle is between the two units, but at most this far from the enemy (one still rushing in enters the picture).")]
        public float MaxOffEnemy = 4f;
        [Tooltip("The shot's pitch (degrees down): low.")]
        public float Pitch = 15f;
        [Tooltip("Degrees off the line between the two units the camera stands, tried in order, both sides, until nothing is in the way.")]
        public float[] YawOffsets = { 65f, 95f, 40f, 125f, 150f };
        [Tooltip("How quickly the shot follows them (per second).")]
        public float FollowRate = 9f;
        [Tooltip("What can block the view from the camera to the units.")]
        public LayerMask Blockers = ~0;
        [Tooltip("Real seconds one of the two may stay hidden behind something before the camera cuts to a clear angle.")]
        [Min(0f)] public float HiddenSeconds = 0.25f;
        [Tooltip("Real seconds the camera takes to go back to the player's view.")]
        [Min(0.01f)] public float ReturnSeconds = 0.6f;

        [Header("The opening: the moment it is set off")]
        [Tooltip("The clock's speed, as a share of normal. It lasts ExecutionRules.OpeningSeconds of battle time: 0.12s at 0.12 is a second.")]
        [Range(0.02f, 1f)] public float OpeningSpeed = 0.12f;
        [Tooltip("Real seconds the clock takes to pick up again after.")]
        [Min(0.01f)] public float OpeningEaseSeconds = 0.15f;
        [Tooltip("The longest lens (vertical field of view, degrees). It is as long as lets both units fit, so that an enemy far off is still large.")]
        [Range(5f, 60f)] public float OpeningLens = 16f;
        [Tooltip("The camera tries every mix of these three and takes the one, with nothing in the way, that shows the enemy largest: metres behind the unit that opens it...")]
        public float[] OpeningBacks = { 6f, 11f, 18f };
        [Tooltip("...metres to the side of the line between the two (both sides)...")]
        public float[] OpeningAsides = { 1.5f, 3f, 5f, 8f };
        [Tooltip("...and degrees down.")]
        public float[] OpeningPitches = { 4f, 8f, 14f, 24f, 38f };
        [Tooltip("How far it zooms in while it lasts, as a share of the lens.")]
        [Range(0f, 0.5f)] public float OpeningZoom = 0.1f;

        [Header("The FINISHER's darkness")]
        [Tooltip("Real seconds the world takes to darken, and to light up again after.")]
        [Min(0.01f)] public float DarkenSeconds = 0.2f;

        private TacticsCamera rig;
        private FocusedView focus;
        private BattleHUD hud;
        private PlaybackDirector listening;

        private string actorId, enemyId;   // the part playing (null: none)
        private Vector3? landing;          // where the unit's rush into position ends: the shot is set up for that
        private bool alone;                // the unit does something of its own first (NEUROSIS): only it is in the shot
        private bool cut;                  // the shot starts fresh this frame
        private float yaw, hiddenFor;
        private bool moved;                // it has cut to a clear angle in this part already
        private bool opening;              // it was just set off: slowed, both of them in the shot
        private float slow, opened;        // 0..1: how slowed; the real time it opened at
        private CinemachineCamera lens;    // the camera whose lens the opening changed (null: none), and what it was
        private float usualLens, openingLens;
        private TacticsCamera.Pose pose;
        private bool shooting, dark;
        private float darkness;
        private readonly List<UnitView> living = new List<UnitView>();

        private void OnDisable() { Listen(null); }

        private void Listen(PlaybackDirector d)
        {
            if (listening != null) { listening.OnEventDispatched -= OnEvent; listening.OnPlaybackReset -= Stop; }
            listening = d;
            if (listening != null) { listening.OnEventDispatched += OnEvent; listening.OnPlaybackReset += Stop; }
            Stop();
        }

        private void Stop()
        {
            End();
            darkness = slow = 0f;
            if (Director != null) Director.SetMomentScale(this, 1f);
            if (focus != null) focus.Release(this);
        }

        // The part is over: the light comes back by itself (Update).
        private void End()
        {
            actorId = enemyId = null;
            dark = false;
            EndOpening();
            if (shooting && rig != null) rig.EndShot(this, ReturnSeconds);
            shooting = false;
        }

        private void EndOpening()
        {
            opening = false;
            if (lens != null) lens.Lens.FieldOfView = usualLens;
            lens = null;
        }

        private void OnEvent(TimelineEvent e)
        {
            if (listening.InBranch) return;
            if (e.Type == EventType.ExecutionEnded || e.Type == EventType.BattleEnd) End();
            if (e.Type == EventType.TranscendedFlight && cut && e.ActorId == actorId) { var way = ((MoveInfo)e.Payload).Path; landing = way[way.Count - 1]; }
            if (actorId != null && e.ActorId == actorId && (e.Type == EventType.ActionStarted || e.Type == EventType.ActionResolved)) { alone = e.Type == EventType.ActionStarted; cut = true; }
            if (e.Type == EventType.ExecutionStarted && !listening.IsReplay)
            {
                actorId = e.ActorId; enemyId = e.TargetId;
                landing = null;
                alone = false;
                opening = cut = true;
                opened = Time.unscaledTime;
                slow = 1f;
                listening.SetMomentScale(this, OpeningSpeed);
            }
            if (e.Type != EventType.ExecutionTurn) return;
            EndOpening();
            landing = null;
            alone = moved = false;
            actorId = e.ActorId; enemyId = e.TargetId;
            cut = true;
            dark = ((ExecutionTurnInfo)e.Payload).Role == ExecutionRole.Finisher;
        }

        private void LateUpdate()
        {
            var d = Director;
            if (d != listening) Listen(d);
            if (d == null || d.InBranch) return;
            if (actorId != null && !d.IsReplay && rig != null) Film(d.FindView(actorId), d.FindView(alone ? actorId : enemyId));
            Darken(d);
            if (slow <= 0f || opening) return;
            slow = Mathf.MoveTowards(slow, 0f, Time.unscaledDeltaTime / OpeningEaseSeconds);
            d.SetMomentScale(this, Mathf.Lerp(1f, OpeningSpeed, slow));
        }

        // From behind the unit that opens it, past it at the enemy, through as long a lens as both fit in: large in the picture however
        // far apart they are.
        private void FilmOpening(Vector3 a, Vector3 b)
        {
            if (lens == null)
            {
                lens = rig.GetComponent<CinemachineCamera>();
                if (lens == null) return;
                usualLens = lens.Lens.FieldOfView;
            }
            if (cut)
            {
                Vector3 line = b - a;
                line.y = 0f;
                float along = line.sqrMagnitude > 0.01f ? Quaternion.LookRotation(line).eulerAngles.y : rig.ShownYaw, best = -1f;
                foreach (float back in OpeningBacks) foreach (float pitch in OpeningPitches) foreach (float aside in OpeningAsides)
                    for (int side = -1; side <= 1; side += 2)
                    {
                        // Behind it, to the side, and as high up as looks 'pitch' down at the middle of the two.
                        float height = Mathf.Tan(pitch * Mathf.Deg2Rad) * (back + line.magnitude * 0.5f);
                        Vector3 eye = a + Quaternion.Euler(0f, along, 0f) * new Vector3(aside * side, 0f, -back) + Vector3.up * height;
                        Quaternion look = Quaternion.LookRotation((a - eye).normalized + (b - eye).normalized);
                        float needs = Mathf.Max(OpeningLens, LensFor(a, eye, look), LensFor(b, eye, look));
                        float shows = 1f / (Vector3.Distance(eye, b) * Mathf.Tan(needs * 0.5f * Mathf.Deg2Rad));   // how large the enemy is in the picture
                        if (needs > 75f) shows *= 0.01f;
                        if (Blocked(a, eye) || Blocked(b, eye)) shows *= 0.001f;   // only if there is nothing better
                        else if (Blocked(a + Vector3.down * 0.8f, eye) || Blocked(b + Vector3.down * 0.8f, eye)) shows *= 0.6f;   // their legs are behind something
                        if (shows <= best) continue;
                        best = shows;
                        openingLens = Mathf.Min(needs, 75f);
                        float distance = Vector3.Distance(eye, (a + b) * 0.5f);
                        Vector3 turned = look.eulerAngles;
                        pose = new TacticsCamera.Pose { Focus = eye + look * Vector3.forward * distance, Distance = distance, Yaw = turned.y, Pitch = Mathf.DeltaAngle(0f, turned.x) };
                    }
                cut = false;
            }
            lens.Lens.FieldOfView = openingLens * (1f - OpeningZoom * Mathf.Clamp01(Time.unscaledTime - opened));
            shooting = true;
            rig.Shot(this, pose, 0.01f, true);
        }

        // How wide the lens has to be at 'eye' for all of the unit whose chest is at 'p' to be in the picture, with some room around it.
        private float LensFor(Vector3 p, Vector3 eye, Quaternion look)
        {
            Vector3 local = Quaternion.Inverse(look) * (p - eye);
            float up = (Mathf.Abs(local.y) + 1.5f) / Mathf.Max(0.1f, local.z), side = (Mathf.Abs(local.x) + 1f) / Mathf.Max(0.1f, local.z) / Mathf.Max(0.1f, (float)Screen.width / Mathf.Max(1, Screen.height));
            return Mathf.Atan(Mathf.Max(up, side)) * 2f * Mathf.Rad2Deg;
        }

        private void Film(UnitView actor, UnitView enemy)
        {
            if (actor == null || enemy == null) return;
            Vector3 a = actor.transform.position + Vector3.up * 1.1f, b = enemy.transform.position + Vector3.up * 1.1f;
            if (opening) { FilmOpening(a, b); return; }
            if (cut && landing.HasValue) a = landing.Value + Vector3.up * 1.1f;
            Vector3 middle = b + Vector3.ClampMagnitude((a - b) * 0.5f, MaxOffEnemy);
            float distance = Mathf.Clamp(NearDistance + Vector3.Distance(a, b) * DistancePerMetre, NearDistance, FarDistance);
            if (!cut && !alone)
            {
                Vector3 eye = CameraAt(pose.Focus, pose.Yaw, pose.Distance);
                bool near = Vector3.Distance(a, middle) <= MaxOffEnemy + 1f;   // one still on its way in may pass behind things
                hiddenFor = Blocked(b, eye) || (near && Blocked(a, eye)) ? hiddenFor + Time.unscaledDeltaTime : 0f;
                if (hiddenFor > HiddenSeconds && !moved) cut = moved = true;   // once a turn: it doesn't jump about
            }
            if (cut)
            {
                hiddenFor = 0f;
                yaw = ClearYaw(a, b, middle, distance);
                pose = new TacticsCamera.Pose { Focus = middle, Distance = distance, Yaw = yaw, Pitch = Pitch };
                cut = false;
            }
            float k = 1f - Mathf.Exp(-FollowRate * Time.unscaledDeltaTime);
            pose.Focus = Vector3.Lerp(pose.Focus, middle, k);
            pose.Distance = Mathf.Lerp(pose.Distance, distance, k);
            // In front of whatever is behind it.
            RaycastHit wall;
            if (Physics.Linecast(pose.Focus, CameraAt(pose.Focus, yaw, pose.Distance), out wall, Blockers, QueryTriggerInteraction.Ignore) && wall.collider.GetComponentInParent<UnitView>() == null)
                pose.Distance = Mathf.Max(1.5f, wall.distance - 0.3f);
            shooting = true;
            rig.Shot(this, pose, 0.01f, true);
        }

        private Vector3 CameraAt(Vector3 middle, float y, float distance) { return middle - Quaternion.Euler(Pitch, y, 0f) * Vector3.forward * distance; }

        // Is there something other than a unit between them?
        private bool Blocked(Vector3 from, Vector3 to)
        {
            RaycastHit hit;
            return Physics.Linecast(to, from, out hit, Blockers, QueryTriggerInteraction.Ignore) && hit.collider.GetComponentInParent<UnitView>() == null;
        }

        // The first angle with nothing between the camera and the two of them.
        private float ClearYaw(Vector3 a, Vector3 b, Vector3 middle, float distance)
        {
            Vector3 line = b - a; line.y = 0f;
            if (alone) return rig.ShownYaw;
            float along = line.sqrMagnitude > 0.01f ? Quaternion.LookRotation(line).eulerAngles.y : rig.ShownYaw;
            // The side the player's view is on comes first: they keep their bearings.
            float side = Mathf.DeltaAngle(along, rig.ShownYaw) >= 0f ? 1f : -1f;
            foreach (float offset in YawOffsets)
                for (int s = 0; s < 2; s++)
                {
                    float y = along + offset * (s == 0 ? side : -side);
                    Vector3 back = CameraAt(middle, y, distance);
                    if (!Blocked(middle, back) && !Blocked(b, back) && (Vector3.Distance(a, middle) > MaxOffEnemy + 1f || !Blocked(a, back))) return y;
                }
            return along + YawOffsets[0] * side;
        }

        private void Darken(PlaybackDirector d)
        {
            if (!dark && darkness <= 0f) return;
            darkness = Mathf.MoveTowards(darkness, dark ? 1f : 0f, Time.unscaledDeltaTime / DarkenSeconds);
            if (focus == null) return;
            if (darkness <= 0f) { focus.Release(this); return; }
            if (dark)
            {
                living.Clear();
                foreach (var view in d.Views)
                {
                    var r = hud != null && view != null ? hud.Model.Get(view.UnitId) : null;
                    if (view != null && (view.UnitId == enemyId || r == null || !r.Dead)) living.Add(view);   // the enemy stays lit as it falls
                }
            }
            focus.Show(this, living, darkness);
        }
    }
}
