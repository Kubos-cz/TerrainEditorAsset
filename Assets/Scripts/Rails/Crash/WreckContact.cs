using UnityEngine;

namespace TerrainEditor
{
    /// <summary>
    /// On a vehicle taking part in a crash's physics (docs/TrainCollisions.md section 6.3). On a simulated one, a hit
    /// against a vehicle of a running train derails that vehicle too (a side strike).
    /// </summary>
    [AddComponentMenu("")]
    [ExecuteAlways] // the self-test steps physics in Edit mode, where contact messages go only to these
    public class WreckContact : MonoBehaviour
    {
        internal WreckSimulator Simulator;
        internal RollingStock Vehicle;
        /// <summary>True on a vehicle thrown off the rails; false on one that only stands in the way.</summary>
        internal bool Simulated;
        /// <summary>Set by a contact with a kinematic body in the last step (the fling guard reads and clears it).</summary>
        internal bool TouchedKinematic;

        /// <summary>On a vehicle held on the rails by a guide: something the run doesn't know of touched it in the last step.</summary>
        internal bool Obstructed;
        /// <summary>The simulator's clock when a thrown one last touched anything (ground, bridge, a vehicle).</summary>
        internal float LastTouch = -1f;
        /// <summary>The vehicles it touched, and when last (the simulator's clock): what it may rest on.</summary>
        internal readonly System.Collections.Generic.Dictionary<RollingStock, float> Touching =
            new System.Collections.Generic.Dictionary<RollingStock, float>();

        private void Touch(Collision collision)
        {
            if (!Simulated || Simulator == null) return;
            LastTouch = Simulator.Clock;
            RollingStock other = collision.collider.GetComponentInParent<RollingStock>();
            if (other != null && other != Vehicle) Touching[other] = Simulator.Clock;
        }

        private bool Pushes(Collision collision) =>
            collision.rigidbody != null && (collision.rigidbody.isKinematic || (Simulator != null && Simulator.IsGuided(collision.rigidbody)));

        private void OnCollisionStay(Collision collision)
        {
            Touch(collision);
            if (Simulated && Pushes(collision)) TouchedKinematic = true;
            if (!Simulated && Simulator != null && Simulator.IsGuided(Vehicle) && Foreign(collision)) Obstructed = true;
        }

        /// <summary>A vehicle that isn't moved by the run along with this one: thrown, kinematic, or an earlier wreck's shape.</summary>
        private bool Foreign(Collision collision)
        {
            RollingStock other = collision.collider.GetComponentInParent<RollingStock>();
            if (other == null || other == Vehicle) return false;
            return collision.rigidbody == null || !Simulator.IsGuided(collision.rigidbody);
        }

        private void OnCollisionEnter(Collision collision)
        {
            Touch(collision);
            if (!Simulated && Simulator != null && Simulator.IsGuided(Vehicle) && Foreign(collision)) Obstructed = true;
            if (!Simulated || Simulator == null) return;
            if (Pushes(collision)) TouchedKinematic = true;
            if (Simulated && Vehicle != null && Vehicle.Train != null && collision.contactCount > 0 &&
                collision.relativeVelocity.magnitude > 1.5f && !collision.collider.TryGetComponent(out RollingStock _))
            {
                ContactPoint hit = collision.GetContact(0);
                Vehicle.Train.GroundHit(Vehicle, hit.point, hit.normal, collision.relativeVelocity.magnitude);
                CrashAudio.OnGroundHit(Vehicle, hit.point, collision.relativeVelocity.magnitude);
            }
            if (Simulated && Vehicle != null && collision.contactCount > 0 && collision.relativeVelocity.magnitude > 1.5f)
            {
                RollingStock struck = collision.collider.GetComponentInParent<RollingStock>();
                if (struck != null && struck != Vehicle)
                    CrashAudio.OnVehicleHit(Vehicle, collision.GetContact(0).point, collision.relativeVelocity.magnitude);
            }
            if (collision.relativeVelocity.magnitude > 1f && collision.contactCount > 0 &&
                TryGetComponent(out VehicleDamage damage))
            {
                ContactPoint contact = collision.GetContact(0);
                float speed = collision.relativeVelocity.magnitude;
                damage.CrumpleAt(transform.InverseTransformPoint(contact.point), transform.InverseTransformDirection(contact.normal),
                                 Mathf.Clamp(Mathf.RoundToInt(1.5f * speed), 1, 4), 2, speed);
            }
            if (collision.relativeVelocity.magnitude <= CrashConstants.BumpSpeed) return;
            if (!collision.collider.TryGetComponent(out RollingStock other) || other == Vehicle) return;
            Simulator.ReportStrike(Vehicle, other, collision.relativeVelocity);
        }
    }
}
